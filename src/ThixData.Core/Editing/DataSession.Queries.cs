using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using ThixData.Core.Model;
using ThixData.Core.Sql;
using ThixData.Core.Store;
using ThixOffice.Core.Models;

namespace ThixData.Core.Editing;

/// <summary>A column of a query's result: its name and a field that says how to show its values.</summary>
public sealed record QueryColumn(string Name, FieldSchema Field);

/// <summary>What a query gave: the rows of a selection (CLR values), or how many rows an action query changed.</summary>
public sealed record QueryResult(QueryKind Kind, IReadOnlyList<QueryColumn> Columns, IReadOnlyList<object?[]> Rows, int AffectedRows = 0, bool IsTruncated = false)
{
    public bool IsAction => Kind is QueryKind.Append or QueryKind.Update or QueryKind.Delete or QueryKind.MakeTable or QueryKind.DataDefinition;
}

/// <summary>A query needs the value of a parameter (Access's "Parameterwert eingeben"): ask for it and run again with it.</summary>
public sealed class ParameterRequiredException(string name) : BusinessException(T($"Parameterwert eingeben: {name}", $"Enter Parameter Value: {name}"), name)
{
    public string Name { get; } = name;
}

/// <summary>Queries: running SQL (a saved query or text from the SQL view), Access SQL through <see cref="AccessSql"/>, action queries as one step.</summary>
public sealed partial class DataSession
{
    /// <summary>The most rows a selection shows (the datasheet of a query).</summary>
    public const int MaxResultRows = 200_000;

    /// <summary>Runs a saved query.</summary>
    public QueryResult RunQuery(string name, IReadOnlyDictionary<string, object?>? parameters = null)
    {
        var query = Schema.Query(name) ?? throw new BusinessException(T($"Die Abfrage „{name}“ gibt es nicht.", $"The query “{name}” doesn’t exist."));
        return Run(IsSqliteFile ? $"SELECT * FROM main.{SqliteSchema.Quote(query.Name)}" : query.Sql, parameters, query.Name);
    }

    /// <summary>
    /// Runs SQL in the database's dialect (Access SQL in an Access database, SQLite's in a SQLite file). A parameter without a value is a
    /// <see cref="ParameterRequiredException"/>; an action query is one undoable step.
    /// </summary>
    public QueryResult Run(string sql, IReadOnlyDictionary<string, object?>? parameters = null, string? queryName = null)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            throw new BusinessException(T("Die Abfrage hat keine SQL-Anweisung.", "The query has no SQL statement."), "Sql");
        }

        try
        {
            return IsSqliteFile ? RunSqlite(sql) : RunAccess(sql, parameters ?? new Dictionary<string, object?>(), queryName);
        }
        catch (AccessSqlException exception)
        {
            throw new BusinessException(exception.Message, "Sql");
        }
        catch (SqliteException exception) when (MissingColumn(exception) is { } missing)
        {
            throw new ParameterRequiredException(missing);
        }
        catch (SqliteException exception)
        {
            throw new BusinessException(T("Die Abfrage kann nicht ausgeführt werden: ", "The query can’t be run: ") + Clean(exception.Message), "Sql");
        }
    }

    /// <summary>The parameters a PARAMETERS clause of the query declares (asked for before it runs, in order).</summary>
    public IReadOnlyList<string> DeclaredParameters(string sql) => IsSqliteFile ? [] : AccessSql.DeclaredParameters(sql);

    /// <summary>The name SQLite did not find: <c>no such column: Stadt</c> or <c>no such column: "Stadt" - should this be a string literal …</c>.</summary>
    private static string? MissingColumn(SqliteException exception)
    {
        var match = Regex.Match(exception.Message, "no such column: (?:\"(?<name>[^\"]+)\"|(?<name>[^\\s']+))", RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["name"].Value : null;
    }

    private static string Clean(string message) => Regex.Replace(message, "^SQLite Error \\d+: ", string.Empty).Trim('\'', ' ', '.');

    private QueryResult RunAccess(string sql, IReadOnlyDictionary<string, object?> parameters, string? queryName)
    {
        EnsureQueryViews(except: queryName);
        var statement = AccessSql.Translate(sql, parameters);
        switch (statement.Kind)
        {
            case QueryKind.Select or QueryKind.Union:
                return Select(statement.Kind, statement.Sql);
            case QueryKind.Crosstab:
                return Select(QueryKind.Crosstab, CrosstabSql(statement.Crosstab!));
            case QueryKind.MakeTable:
                return MakeTable(statement.Target!, statement.Sql);
            default:
                return Action(statement);
        }
    }

    private QueryResult RunSqlite(string sql)
    {
        var text = sql.Trim();
        var first = Regex.Match(text, "^\\s*(\\w+)", RegexOptions.CultureInvariant).Groups[1].Value.ToUpperInvariant();
        if (first is "SELECT" or "WITH" or "VALUES" or "PRAGMA" or "EXPLAIN")
        {
            return Select(QueryKind.Select, text);
        }

        var target = Regex.Match(text, "^\\s*(?:INSERT\\s+(?:OR\\s+\\w+\\s+)?INTO|REPLACE\\s+INTO|UPDATE(?:\\s+OR\\s+\\w+)?|DELETE\\s+FROM)\\s+(?:main\\.)?(\"(?:[^\"]|\"\")+\"|\\[[^\\]]+\\]|`[^`]+`|[\\w]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (target.Success && !text.TrimEnd(';').Contains(';', StringComparison.Ordinal))
        {
            var name = target.Groups[1].Value.Trim('"', '[', ']', '`').Replace("\"\"", "\"", StringComparison.Ordinal);
            var kind = first switch { "UPDATE" => QueryKind.Update, "DELETE" => QueryKind.Delete, _ => QueryKind.Append };
            if (Schema.Table(name) is { } table)
            {
                var affected = 0;
                RunSnapshotted(ActionLabel(kind), [table.Name, .. CascadeTargets(table.Name, updates: kind == QueryKind.Update, field: null), .. CascadeTargets(table.Name, false, null)],
                    () => affected = Store.Execute(text));
                return new QueryResult(kind, [], [], affected);
            }
        }

        // anything else (CREATE, DROP, ALTER …) changes the design itself: the schema is read again and undo starts afresh
        var count = Store.Execute(text);
        SetSchema(SqliteSchema.Read(Store));
        ClearUndo();
        Version++;
        foreach (var table in Schema.Tables)
        {
            _changedTables.Add(table.Name);
        }

        QueriesChanged = true;
        Changed?.Invoke(this, new DataChange(DataChangeKind.Schema));
        return new QueryResult(QueryKind.DataDefinition, [], [], count);
    }

    private static string ActionLabel(QueryKind kind) => kind switch
    {
        QueryKind.Update => T("Aktualisierungsabfrage", "Update Query"),
        QueryKind.Delete => T("Löschabfrage", "Delete Query"),
        QueryKind.MakeTable => T("Tabellenerstellungsabfrage", "Make Table Query"),
        _ => T("Anfügeabfrage", "Append Query"),
    };

    private QueryResult Select(QueryKind kind, string sql)
    {
        using var command = Store.Command(sql);
        using var reader = command.ExecuteReader();
        var columns = new List<QueryColumn>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < reader.FieldCount; index++)
        {
            var name = reader.GetName(index);
            var unique = name;
            for (var number = 1; !names.Add(unique); number++)
            {
                unique = name + number.ToString(CultureInfo.InvariantCulture);
            }

            string declared;
            try
            {
                declared = reader.GetDataTypeName(index);
            }
            catch (InvalidOperationException)
            {
                declared = string.Empty;
            }

            columns.Add(new QueryColumn(unique, ResultField(unique, declared)));
        }

        var rows = new List<object?[]>();
        var truncated = false;
        while (reader.Read())
        {
            if (rows.Count >= MaxResultRows)
            {
                truncated = true;
                break;
            }

            var row = new object?[columns.Count];
            for (var index = 0; index < row.Length; index++)
            {
                row[index] = reader.IsDBNull(index) ? null : FieldValues.FromStorage(columns[index].Field, reader.GetValue(index));
            }

            rows.Add(row);
        }

        return new QueryResult(kind, columns, rows, IsTruncated: truncated);
    }

    /// <summary>How a result column shows: by the declared type of the table column behind it; an expression by its values.</summary>
    private static FieldSchema ResultField(string name, string declared) => declared.ToUpperInvariant() switch
    {
        "" or "TEXT" => new FieldSchema(name, FieldType.LongText),
        "INTEGER" => new FieldSchema(name, FieldType.BigInt),
        "REAL" => new FieldSchema(name, FieldType.Double),
        "BLOB" => new FieldSchema(name, FieldType.Binary),
        _ => SqliteSchema.FieldOfDeclaredType(name, declared),
    };

    private QueryResult Action(TranslatedStatement statement)
    {
        var target = statement.Target is null ? null : Schema.Table(statement.Target);
        if (target is null)
        {
            throw new BusinessException(T($"Die Tabelle „{statement.Target}“ gibt es nicht.", $"The table “{statement.Target}” doesn’t exist."), "Sql");
        }

        RefuseReadOnly(target);
        var affected = 0;
        var tables = new List<string> { target.Name };
        tables.AddRange(CascadeTargets(target.Name, updates: true, field: null));
        tables.AddRange(CascadeTargets(target.Name, updates: false, field: null));
        RunSnapshotted(ActionLabel(statement.Kind), tables, () =>
        {
            affected = Store.Execute(statement.Sql);
            if (statement.Kind == QueryKind.Append)
            {
                NumberNewRows(target);
            }
        });
        return new QueryResult(statement.Kind, [], [], affected);
    }

    /// <summary>Rows an append query added without their AutoWert get one (SQLite numbers only a rowid AutoWert by itself).</summary>
    private void NumberNewRows(TableSchema table)
    {
        var auto = table.Fields.FirstOrDefault(field => field.IsAutoNumber);
        if (auto is null || SqliteSchema.AutoNumberIsRowId(table))
        {
            return;
        }

        var column = SqliteSchema.Quote(auto.Name);
        foreach (var row in Store.Rows($"SELECT rowid FROM main.{SqliteSchema.Quote(table.Name)} WHERE {column} IS NULL ORDER BY rowid"))
        {
            var value = auto.Type == FieldType.ReplicationId ? (object)Stored(auto, Guid.NewGuid())! : NextAutoNumber(table, auto);
            Store.Execute($"UPDATE main.{SqliteSchema.Quote(table.Name)} SET {column} = $1 WHERE rowid = $2", value, row[0]);
        }
    }

    /// <summary>SELECT … INTO: a new table with the result's columns (an existing table of that name is replaced, like Access after its question).</summary>
    private QueryResult MakeTable(string target, string selectSql)
    {
        CheckName(target, T("die Tabelle", "the table"));
        var result = Select(QueryKind.Select, selectSql);
        if (result.IsTruncated)
        {
            throw new BusinessException(T($"Die Tabellenerstellungsabfrage liefert mehr als {MaxResultRows:N0} Datensätze.", $"The make-table query returns more than {MaxResultRows:N0} records."), "Sql");
        }

        if (Schema.Query(target) is not null)
        {
            throw new BusinessException(T($"Es gibt bereits eine Abfrage namens „{target}“.", $"There is already a query named “{target}”."), "Sql");
        }

        var fields = result.Columns.Select(column => InferField(column, result.Rows, result.Columns.ToList().IndexOf(column))).ToList();
        var table = new TableSchema(target, fields);
        var existing = Schema.Table(target);
        var after = Schema with { Tables = [.. Schema.Tables.Where(t => !ReferenceEquals(t, existing)), table], Relationships = Schema.Relationships.Where(r => existing is null || !Involves(r, existing.Name)).ToList() };
        RunSnapshotted(T("Tabellenerstellungsabfrage", "Make Table Query"), existing is null ? [] : [existing.Name], () =>
        {
            if (existing is not null)
            {
                Store.Execute($"DROP TABLE main.{SqliteSchema.Quote(existing.Name)}");
            }

            SetSchema(after);
            BuildTable(table, after.Relationships);
            var insert = $"INSERT INTO main.{SqliteSchema.Quote(target)} ({ColumnList(table)}) VALUES ({string.Join(", ", fields.Select((_, i) => "$" + (i + 1)))})";
            foreach (var row in result.Rows)
            {
                Store.Execute(insert, [.. row.Select((value, i) => Stored(fields[i], value))]);
            }
        }, after, changedTables: [target]);
        return new QueryResult(QueryKind.MakeTable, [], [], result.Rows.Count);
    }

    /// <summary>The field of a make-table column: its type if it has one, else what its values are.</summary>
    private static FieldSchema InferField(QueryColumn column, IReadOnlyList<object?[]> rows, int index)
    {
        if (column.Field.Type is not (FieldType.LongText or FieldType.BigInt or FieldType.Double or FieldType.Binary))
        {
            return column.Field;
        }

        var values = rows.Select(row => row[index]).Where(value => value is not null).Take(1000).ToList();
        if (values.Count > 0 && values.All(value => value is long))
        {
            return column.Field with { Type = values.All(value => (long)value! is >= int.MinValue and <= int.MaxValue) ? FieldType.Long : FieldType.BigInt };
        }

        if (values.Count > 0 && values.All(value => value is long or double))
        {
            return column.Field with { Type = FieldType.Double };
        }

        if (values.All(value => value is string))
        {
            var longest = values.Count == 0 ? 0 : values.Max(value => ((string)value!).Length);
            return longest <= 255 ? column.Field with { Type = FieldType.ShortText, Size = 255 } : column.Field with { Type = FieldType.LongText };
        }

        return column.Field with { Type = FieldType.OleObject };
    }

    /// <summary>A crosstab as one SELECT: the pivot's values (fixed by IN, else the distinct values) become columns.</summary>
    private string CrosstabSql(CrosstabPlan plan)
    {
        var values = plan.FixedValues?.ToList();
        if (values is null)
        {
            values = Store.Rows($"SELECT DISTINCT {plan.PivotSql} {plan.FromWhere} ORDER BY 1")
                .Select(row => AccessSql.Literal(row[0]))
                .Take(255)
                .ToList();
        }

        var columns = values.Select(value =>
        {
            var name = value == "NULL" ? "<>" : Store.Scalar("SELECT " + value) is { } shown ? AccessFunctions.TextOf(shown) : "<>";
            var condition = value == "NULL" ? $"({plan.PivotSql}) IS NULL" : $"({plan.PivotSql}) = {value} COLLATE THIX";
            return $"{plan.Aggregate}(CASE WHEN {condition} THEN {plan.ValueSql} END) AS {SqliteSchema.Quote(name)}";
        });
        return $"SELECT {plan.SelectList}{(values.Count > 0 ? ", " + string.Join(", ", columns) : string.Empty)} {plan.FromWhere} GROUP BY {plan.GroupBy}"
               + (plan.Having is null ? string.Empty : " HAVING " + plan.Having) + (plan.OrderBy ?? string.Empty);
    }

    /// <summary>
    /// The saved queries of an Access database as temporary views of the working copy, so queries can use queries (built again after a change of the
    /// design; a query that needs parameters or cannot be translated is left out – it can still run by itself).
    /// </summary>
    private void EnsureQueryViews(string? except)
    {
        if (_queryViewsValid)
        {
            return;
        }

        foreach (var row in Store.Rows("SELECT name FROM temp.sqlite_master WHERE type = 'view'"))
        {
            Store.Execute($"DROP VIEW IF EXISTS temp.{SqliteSchema.Quote((string)row[0]!)}");
        }

        var pending = Schema.Queries.Where(q => q.Kind is QueryKind.Select or QueryKind.Union or QueryKind.Crosstab).ToList();
        var progress = true;
        while (pending.Count > 0 && progress)
        {
            progress = false;
            foreach (var query in pending.ToList())
            {
                try
                {
                    var statement = AccessSql.Translate(query.Sql);
                    var sql = statement.Kind == QueryKind.Crosstab ? CrosstabSql(statement.Crosstab!) : statement.Sql;
                    Store.Execute($"CREATE TEMP VIEW {SqliteSchema.Quote(query.Name)} AS {sql}");
                    pending.Remove(query);
                    progress = true;
                }
                catch (Exception exception) when (exception is AccessSqlException or SqliteException)
                {
                    // waits for a query it uses, or cannot be a view (parameters)
                }
            }
        }

        _ = except;
        _queryViewsValid = true;
    }
}
