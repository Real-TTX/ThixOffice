using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using ThixData.Core.Model;
using ThixData.Core.Sql;
using ThixData.Core.Store;
using ThixOffice.Core.Models;

namespace ThixData.Core.Editing;

/// <summary>
/// Everything that reads or changes a database goes through its session: rows of a table by page (sorted and filtered), cell values, new and
/// deleted rows, tables created, changed, renamed and deleted, queries saved and run. Every change is ONE undoable step; the session remembers
/// which tables changed since the last save (the Access writer rewrites only those). The working copy is the session's <see cref="DataStore"/>.
/// </summary>
public sealed partial class DataSession : IDisposable
{
    /// <summary>How many steps undo keeps.</summary>
    public const int UndoLimit = 100;

    private readonly List<SessionStep> _undo = [];
    private readonly List<SessionStep> _redo = [];
    private readonly Dictionary<string, long> _autoNumbers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _changedTables = new(StringComparer.OrdinalIgnoreCase);
    private int _snapshotNumber;
    private bool _queryViewsValid;

    public DataSession(DataStore store, DatabaseSchema schema)
    {
        Store = store;
        Schema = schema;
        SavedSchema = schema;
        DataFunctions.Register(store.Connection, schema.UsesAccessSql);
    }

    /// <summary>The rows, the schema or the undo state changed.</summary>
    public event EventHandler<DataChange>? Changed;

    /// <summary>Undo/redo changed (the quick access, the ribbon).</summary>
    public event EventHandler? StateChanged;

    public DataStore Store { get; }

    /// <summary>The database as it is now.</summary>
    public DatabaseSchema Schema { get; private set; }

    /// <summary>The schema at the last save (or open): the Access writer compares against it.</summary>
    public DatabaseSchema SavedSchema { get; private set; }

    public DatabaseFormat Format => Schema.Format;

    /// <summary>True for a SQLite file: its tables follow SQLite's rules (NOT NULL, defaults and foreign keys of the file).</summary>
    public bool IsSqliteFile => Schema.Format == DatabaseFormat.Sqlite;

    /// <summary>Counts every change (views compare it to know whether to read again).</summary>
    public long Version { get; private set; }

    /// <summary>The tables (current names) whose rows or design changed since the last save.</summary>
    public IReadOnlyCollection<string> ChangedTables => _changedTables;

    /// <summary>True when the relationships changed since the last save.</summary>
    public bool RelationshipsChanged { get; private set; }

    /// <summary>True when queries were added, changed or deleted since the last save.</summary>
    public bool QueriesChanged { get; private set; }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>"Rückgängig: Wert ändern" – the label of the next undo, or null.</summary>
    public string? UndoLabel => _undo.Count > 0 ? _undo[^1].Label : null;

    public string? RedoLabel => _redo.Count > 0 ? _redo[^1].Label : null;

    /// <summary>The next AutoWert of each table (Access's seed; the Access writer stores it).</summary>
    public IReadOnlyDictionary<string, long> AutoNumbers => _autoNumbers;

    /// <summary>The document was saved: what changed so far is in the file now.</summary>
    public void MarkSaved()
    {
        _changedTables.Clear();
        RelationshipsChanged = false;
        QueriesChanged = false;
        SavedSchema = Schema;
    }

    /// <summary>Takes a schema that describes the same database (the sources of a file just saved, another format); not undoable, not a change.</summary>
    internal void ReplaceSchema(DatabaseSchema schema)
    {
        SetSchema(schema);
        SavedSchema = schema;
    }

    /// <summary>Sets the seed of a table's AutoWert (read from an Access file).</summary>
    public void SeedAutoNumber(string table, long next) => _autoNumbers[table] = next;

    public void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        var step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        step.Undo(this);
        _redo.Add(step);
        AfterStep(step);
    }

    public void Redo()
    {
        if (_redo.Count == 0)
        {
            return;
        }

        var step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        step.Redo(this);
        _undo.Add(step);
        AfterStep(step);
    }

    /// <summary>Forgets every step (a change that cannot be undone, like SQL that changed the design of a SQLite file).</summary>
    public void ClearUndo()
    {
        foreach (var step in _undo.Concat(_redo))
        {
            step.Discard(this);
        }

        _undo.Clear();
        _redo.Clear();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Record(SessionStep step)
    {
        _undo.Add(step);
        foreach (var undone in _redo)
        {
            undone.Discard(this);
        }

        _redo.Clear();
        while (_undo.Count > UndoLimit)
        {
            _undo[0].Discard(this);
            _undo.RemoveAt(0);
        }

        AfterStep(step);
    }

    private void AfterStep(SessionStep step)
    {
        Version++;
        foreach (var table in step.Tables)
        {
            _changedTables.Add(table);
        }

        RelationshipsChanged |= step.ChangesRelationships;
        QueriesChanged |= step.ChangesQueries;
        if (step.ChangesSchema)
        {
            _queryViewsValid = false;
        }

        Changed?.Invoke(this, new DataChange(step.ChangesSchema ? DataChangeKind.Schema : DataChangeKind.Rows, step.Tables.FirstOrDefault()));
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetSchema(DatabaseSchema schema)
    {
        Schema = schema;
        _queryViewsValid = false;
    }

    /// <summary>The table called <paramref name="name"/>, or a <see cref="BusinessException"/>.</summary>
    public TableSchema TableOf(string name) =>
        Schema.Table(name) ?? throw new BusinessException(T($"Die Tabelle „{name}“ gibt es nicht.", $"The table “{name}” doesn’t exist."));

    // ---------------------------------------------------------------- rows

    /// <summary>How many rows of <paramref name="table"/> the query shows.</summary>
    public long CountRows(string table, RowQuery query)
    {
        var schema = TableOf(table);
        var (where, parameters) = WhereOf(schema, query);
        return Convert.ToInt64(Store.Scalar($"SELECT count(*) FROM main.{SqliteSchema.Quote(schema.Name)}{where}", parameters), CultureInfo.InvariantCulture);
    }

    /// <summary>The rows <paramref name="offset"/> … of the query (CLR values in the order of the table's fields).</summary>
    public IReadOnlyList<DataRow> ReadRows(string table, RowQuery query, int offset, int count)
    {
        var schema = TableOf(table);
        var (where, parameters) = WhereOf(schema, query);
        var sql = $"SELECT rowid, {ColumnList(schema)} FROM main.{SqliteSchema.Quote(schema.Name)}{where}{OrderOf(schema, query)} LIMIT {count.ToString(CultureInfo.InvariantCulture)} OFFSET {offset.ToString(CultureInfo.InvariantCulture)}";
        return Store.Rows(sql, parameters).Select(row => ToDataRow(schema, row)).ToList();
    }

    /// <summary>The rowids of the query in its order (the datasheet's positions; 100,000 rows take a few milliseconds).</summary>
    public IReadOnlyList<long> RowIds(string table, RowQuery query)
    {
        var schema = TableOf(table);
        var (where, parameters) = WhereOf(schema, query);
        using var command = Store.Command($"SELECT rowid FROM main.{SqliteSchema.Quote(schema.Name)}{where}{OrderOf(schema, query)}", parameters);
        using var reader = command.ExecuteReader();
        var ids = new List<long>();
        while (reader.Read())
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    /// <summary>One row by its rowid, or null when it is gone.</summary>
    public DataRow? ReadRow(string table, long rowId)
    {
        var schema = TableOf(table);
        var rows = Store.Rows($"SELECT rowid, {ColumnList(schema)} FROM main.{SqliteSchema.Quote(schema.Name)} WHERE rowid = $1", rowId);
        return rows.Count == 0 ? null : ToDataRow(schema, rows[0]);
    }

    /// <summary>The rows with these rowids, in the given order (gone rows left out).</summary>
    public IReadOnlyList<DataRow> ReadRows(string table, IReadOnlyList<long> rowIds)
    {
        var schema = TableOf(table);
        var result = new List<DataRow>(rowIds.Count);
        foreach (var chunk in rowIds.Chunk(500))
        {
            var list = string.Join(",", chunk.Select(id => id.ToString(CultureInfo.InvariantCulture)));
            var byId = Store.Rows($"SELECT rowid, {ColumnList(schema)} FROM main.{SqliteSchema.Quote(schema.Name)} WHERE rowid IN ({list})")
                .Select(row => ToDataRow(schema, row)).ToDictionary(row => row.RowId);
            result.AddRange(chunk.Where(byId.ContainsKey).Select(id => byId[id]));
        }

        return result;
    }

    /// <summary>The distinct values of a field (the column's filter menu), at most <paramref name="limit"/>.</summary>
    public IReadOnlyList<object?> DistinctValues(string table, string field, int limit = 1000)
    {
        var schema = TableOf(table);
        var definition = schema.Field(field) ?? throw new BusinessException(T($"Das Feld „{field}“ gibt es nicht.", $"The field “{field}” doesn’t exist."));
        var column = SqliteSchema.Quote(definition.Name);
        var collate = FieldTypes.IsText(definition.Type) ? " COLLATE THIX" : string.Empty;
        return Store.Rows($"SELECT DISTINCT {column} FROM main.{SqliteSchema.Quote(schema.Name)} ORDER BY {column}{collate} LIMIT {limit.ToString(CultureInfo.InvariantCulture)}")
            .Select(row => FieldValues.FromStorage(definition, row[0])).ToList();
    }

    /// <summary>
    /// Sets a cell (a CLR value of the field's type; text from the keyboard goes through <see cref="FieldValues.Parse"/> first). Access's rules are
    /// checked; a value the indexes or relationships refuse is a <see cref="BusinessException"/> in Access's words.
    /// </summary>
    public void SetValue(string table, long rowId, string field, object? value)
    {
        var schema = TableOf(table);
        RefuseReadOnly(schema);
        var definition = schema.Field(field) ?? throw new BusinessException(T($"Das Feld „{field}“ gibt es nicht.", $"The field “{field}” doesn’t exist."));
        if (definition.IsReadOnly)
        {
            throw new BusinessException(definition.IsAutoNumber
                ? T($"Das Feld „{definition.Name}“ ist ein AutoWert und wird von der Datenbank vergeben.", $"The field “{definition.Name}” is an AutoNumber and is assigned by the database.")
                : T($"Das Feld „{definition.Name}“ kann nicht bearbeitet werden.", $"The field “{definition.Name}” can’t be edited."), definition.Name);
        }

        CheckValue(schema, definition, value);
        var stored = Stored(definition, value);
        var old = Store.Scalar($"SELECT {SqliteSchema.Quote(definition.Name)} FROM main.{SqliteSchema.Quote(schema.Name)} WHERE rowid = $1", rowId);
        if (Equals(old, stored))
        {
            return;
        }

        var cascade = CascadeTargets(schema.Name, updates: true, field: definition.Name);
        if (cascade.Count > 0)
        {
            RunSnapshotted(T($"Wert ändern", "Change Value"), [schema.Name, .. cascade], () =>
                Translate(() => Store.Execute($"UPDATE main.{SqliteSchema.Quote(schema.Name)} SET {SqliteSchema.Quote(definition.Name)} = $1 WHERE rowid = $2", stored, rowId)));
            return;
        }

        Translate(() => Store.Execute($"UPDATE main.{SqliteSchema.Quote(schema.Name)} SET {SqliteSchema.Quote(definition.Name)} = $1 WHERE rowid = $2", stored, rowId));
        Record(new CellStep(schema.Name, rowId, definition.Name, old, stored));
    }

    /// <summary>
    /// Adds a row (fields not given get their Standardwert; AutoWert fields are numbered) and returns its rowid. Access's rules (Eingabe erforderlich,
    /// Primärschlüssel, Gültigkeitsregel) are checked first.
    /// </summary>
    public long InsertRow(string table, IReadOnlyDictionary<string, object?> values)
    {
        var schema = TableOf(table);
        RefuseReadOnly(schema);
        var columns = new List<string>();
        var stored = new List<object?>();
        foreach (var field in schema.Fields)
        {
            object? value;
            if (field.IsAutoNumber)
            {
                if (field.Type == FieldType.ReplicationId)
                {
                    value = Guid.NewGuid();
                }
                else if (SqliteSchema.AutoNumberIsRowId(schema) && IsSqliteFile)
                {
                    continue; // SQLite numbers it (AUTOINCREMENT)
                }
                else
                {
                    value = NextAutoNumber(schema, field);
                }
            }
            else if (field.Expression is not null)
            {
                continue;
            }
            else if (values.TryGetValue(field.Name, out var given))
            {
                value = given;
            }
            else if (IsSqliteFile)
            {
                continue; // SQLite's DEFAULT of the file
            }
            else
            {
                value = DefaultValueOf(field);
            }

            CheckValue(schema, field, value);
            columns.Add(SqliteSchema.Quote(field.Name));
            stored.Add(Stored(field, value));
        }

        var sql = columns.Count == 0
            ? $"INSERT INTO main.{SqliteSchema.Quote(schema.Name)} DEFAULT VALUES"
            : $"INSERT INTO main.{SqliteSchema.Quote(schema.Name)} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", columns.Select((_, i) => "$" + (i + 1)))})";
        Translate(() => Store.Execute(sql, [.. stored]));
        var rowId = Convert.ToInt64(Store.Scalar("SELECT last_insert_rowid()"), CultureInfo.InvariantCulture);
        var row = Store.Rows($"SELECT {StoredColumnList(schema)} FROM main.{SqliteSchema.Quote(schema.Name)} WHERE rowid = $1", rowId)[0];
        Record(new RowsStep(T("Neuer Datensatz", "New Record"), schema.Name, StoredColumns(schema), [(rowId, row)], Inserted: true));
        return rowId;
    }

    /// <summary>
    /// Deletes rows (Datensatz löschen). Rows whose relationships delete related rows too (Löschweitergabe) are one step with those tables; rows that
    /// related rows still need (referential integrity without Löschweitergabe) are refused in Access's words.
    /// </summary>
    public void DeleteRows(string table, IReadOnlyCollection<long> rowIds)
    {
        if (rowIds.Count == 0)
        {
            return;
        }

        var schema = TableOf(table);
        RefuseReadOnly(schema);
        var label = rowIds.Count == 1 ? T("Datensatz löschen", "Delete Record") : T($"{rowIds.Count} Datensätze löschen", $"Delete {rowIds.Count} Records");
        var cascade = CascadeTargets(schema.Name, updates: false, field: null);
        if (cascade.Count > 0)
        {
            RunSnapshotted(label, [schema.Name, .. cascade], () => DeleteByIds(schema, rowIds));
            return;
        }

        var columns = StoredColumns(schema);
        var rows = new List<(long, object?[])>();
        foreach (var chunk in rowIds.Chunk(500))
        {
            var list = string.Join(",", chunk.Select(id => id.ToString(CultureInfo.InvariantCulture)));
            foreach (var row in Store.Rows($"SELECT rowid, {StoredColumnList(schema)} FROM main.{SqliteSchema.Quote(schema.Name)} WHERE rowid IN ({list})"))
            {
                rows.Add((Convert.ToInt64(row[0], CultureInfo.InvariantCulture), row[1..]));
            }
        }

        Store.InTransaction(_ => DeleteByIds(schema, rowIds));
        Record(new RowsStep(label, schema.Name, columns, rows, Inserted: false));
    }

    private void DeleteByIds(TableSchema schema, IReadOnlyCollection<long> rowIds)
    {
        foreach (var chunk in rowIds.Chunk(500))
        {
            var list = string.Join(",", chunk.Select(id => id.ToString(CultureInfo.InvariantCulture)));
            Translate(() => Store.Execute($"DELETE FROM main.{SqliteSchema.Quote(schema.Name)} WHERE rowid IN ({list})"));
        }
    }

    /// <summary>The value a new row gets for <paramref name="field"/>: its Standardwert (an Access expression, evaluated now), else null.</summary>
    public object? DefaultValueOf(FieldSchema field)
    {
        if (string.IsNullOrWhiteSpace(field.DefaultValue))
        {
            return field.Type == FieldType.YesNo ? false : null;
        }

        try
        {
            var expression = field.DefaultValue!.TrimStart('=');
            var sql = IsSqliteFile ? expression : AccessSql.TranslateExpression(expression);
            var value = Store.Scalar("SELECT " + sql);
            return value is null ? null : FieldValues.FromStorage(field, ConvertForField(field, value));
        }
        catch (Exception exception) when (exception is SqliteException or AccessSqlException or FormatException or InvalidCastException or OverflowException)
        {
            return null; // a default ThixData cannot work out (a function it lacks) leaves the field empty
        }
    }

    private static object? ConvertForField(FieldSchema field, object value)
    {
        if (field.Type == FieldType.YesNo && value is long number)
        {
            return number != 0 ? 1L : 0L;
        }

        return value;
    }

    private long NextAutoNumber(TableSchema schema, FieldSchema field)
    {
        var max = Store.Scalar($"SELECT max({SqliteSchema.Quote(field.Name)}) FROM main.{SqliteSchema.Quote(schema.Name)}");
        var next = max is null ? 1 : Convert.ToInt64(max, CultureInfo.InvariantCulture) + 1;
        if (_autoNumbers.TryGetValue(schema.Name, out var seed) && seed > next)
        {
            next = seed;
        }

        _autoNumbers[schema.Name] = next + 1;
        return next;
    }

    /// <summary>Checks a value against Access's rules of the field (the copy of an Access table) or the primary key (every table).</summary>
    private void CheckValue(TableSchema schema, FieldSchema field, object? value)
    {
        var isKey = schema.PrimaryKeyFields.Contains(field.Name, StringComparer.OrdinalIgnoreCase);
        if (value is null && isKey && !field.IsAutoNumber)
        {
            throw new BusinessException(T($"Das Feld „{field.Name}“ gehört zum Primärschlüssel und darf nicht leer sein.", $"The field “{field.Name}” is part of the primary key and can’t be empty."), field.Name);
        }

        if (IsSqliteFile)
        {
            return;
        }

        if (value is null && field.Required)
        {
            throw new BusinessException(T($"Sie müssen in das Feld „{field.Name}“ einen Wert eingeben.", $"You must enter a value in the field “{field.Name}”."), field.Name);
        }

        if (value is string { Length: 0 } && !field.AllowZeroLength)
        {
            throw new BusinessException(T($"Das Feld „{field.Name}“ darf keine leere Zeichenfolge enthalten.", $"The field “{field.Name}” can’t contain a zero-length string."), field.Name);
        }

        if (value is string text && field.Type == FieldType.ShortText && text.Length > field.Size)
        {
            throw new BusinessException(T($"Der Text ist zu lang für das Feld „{field.Name}“: höchstens {field.Size} Zeichen.", $"The text is too long for the field “{field.Name}”: at most {field.Size} characters."), field.Name);
        }

        if (value is not null && !string.IsNullOrWhiteSpace(field.ValidationRule) && !SatisfiesRule(field, value))
        {
            throw new BusinessException(string.IsNullOrWhiteSpace(field.ValidationText)
                ? T($"Der Wert verletzt die Gültigkeitsregel des Feldes „{field.Name}“: {field.ValidationRule}", $"The value violates the validation rule of the field “{field.Name}”: {field.ValidationRule}")
                : field.ValidationText!, field.Name);
        }
    }

    /// <summary>An Access Gültigkeitsregel ("&gt;0", "Between 1 And 10", "Like 'A*'") on a value; a rule ThixData cannot read lets the value pass.</summary>
    private bool SatisfiesRule(FieldSchema field, object value)
    {
        try
        {
            var condition = AccessSql.TranslateRule(field.ValidationRule!, "$1");
            var result = Store.Scalar($"SELECT CASE WHEN ({condition}) THEN 1 ELSE 0 END", Stored(field, value));
            return result is not long number || number != 0;
        }
        catch (Exception exception) when (exception is SqliteException or AccessSqlException)
        {
            return true;
        }
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>What the working copy stores for a value (dates of an Access database as day numbers).</summary>
    internal object? Stored(FieldSchema field, object? value) => FieldValues.ToStorage(field, value, oleDates: !IsSqliteFile);

    private static void RefuseReadOnly(TableSchema schema)
    {
        if (schema.IsReadOnly)
        {
            throw new BusinessException(T($"Die Tabelle „{schema.Name}“ kann in ThixData nur gelesen werden.", $"ThixData can only read the table “{schema.Name}”."));
        }
    }

    internal static string ColumnList(TableSchema schema) =>
        schema.Fields.Count == 0 ? "NULL" : string.Join(", ", schema.Fields.Select(field => SqliteSchema.Quote(field.Name)));

    /// <summary>The columns a row step keeps (generated columns cannot be written back).</summary>
    private static IReadOnlyList<string> StoredColumns(TableSchema schema) =>
        schema.Fields.Where(field => !(field.Expression is not null && field.Source is string)).Select(field => field.Name).ToList() is { Count: > 0 } list
            ? list
            : schema.Fields.Select(field => field.Name).ToList();

    private static string StoredColumnList(TableSchema schema) => string.Join(", ", StoredColumns(schema).Select(SqliteSchema.Quote));

    private static DataRow ToDataRow(TableSchema schema, object?[] row)
    {
        var values = new object?[schema.Fields.Count];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = FieldValues.FromStorage(schema.Fields[index], row[index + 1]);
        }

        return new DataRow(Convert.ToInt64(row[0], CultureInfo.InvariantCulture), values);
    }

    private (string Where, object?[] Parameters) WhereOf(TableSchema schema, RowQuery query)
    {
        if (!query.IsFiltered)
        {
            return (string.Empty, []);
        }

        var parts = new List<string>();
        var parameters = new List<object?>();
        string Parameter(object? value)
        {
            parameters.Add(value);
            return "$" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        }

        foreach (var filter in query.Filters)
        {
            var field = schema.Field(filter.Field);
            if (field is null)
            {
                continue;
            }

            var column = SqliteSchema.Quote(field.Name);
            var isText = FieldTypes.IsText(field.Type);
            var collate = isText ? " COLLATE THIX" : string.Empty;
            string StoredParameter(object? value) => Parameter(Stored(field, value));
            parts.Add(filter.Operator switch
            {
                FilterOperator.Equals when filter.Value is null => $"{column} IS NULL",
                FilterOperator.Equals => $"{column} = {StoredParameter(filter.Value)}{collate}",
                FilterOperator.NotEquals when filter.Value is null => $"{column} IS NOT NULL",
                FilterOperator.NotEquals => $"({column} IS NULL OR {column} <> {StoredParameter(filter.Value)}{collate})",
                FilterOperator.Contains => $"thix_contains({column}, {Parameter(Convert.ToString(filter.Value, FieldValues.Culture))})",
                FilterOperator.NotContains => $"NOT ifnull(thix_contains({column}, {Parameter(Convert.ToString(filter.Value, FieldValues.Culture))}), 0)",
                FilterOperator.StartsWith => $"thix_starts({column}, {Parameter(Convert.ToString(filter.Value, FieldValues.Culture))})",
                FilterOperator.EndsWith => $"thix_ends({column}, {Parameter(Convert.ToString(filter.Value, FieldValues.Culture))})",
                FilterOperator.Less => $"{column} < {StoredParameter(filter.Value)}{collate}",
                FilterOperator.LessOrEqual => $"{column} <= {StoredParameter(filter.Value)}{collate}",
                FilterOperator.Greater => $"{column} > {StoredParameter(filter.Value)}{collate}",
                FilterOperator.GreaterOrEqual => $"{column} >= {StoredParameter(filter.Value)}{collate}",
                FilterOperator.IsNull => $"{column} IS NULL",
                FilterOperator.IsNotNull => $"{column} IS NOT NULL",
                FilterOperator.In => InList(column, collate, filter.Values, StoredParameter),
                _ => "1",
            });
        }

        return parts.Count == 0 ? (string.Empty, []) : (" WHERE " + string.Join(" AND ", parts), parameters.ToArray());
    }

    private static string InList(string column, string collate, IReadOnlyList<object?> values, Func<object?, string> parameter)
    {
        var withNull = values.Any(value => value is null);
        var others = values.Where(value => value is not null).Select(parameter).ToList();
        var inList = others.Count == 0 ? "0" : $"{column}{collate} IN ({string.Join(", ", others)})";
        return withNull ? $"({column} IS NULL OR {inList})" : inList;
    }

    private static string OrderOf(TableSchema schema, RowQuery query)
    {
        var keys = query.Sort.Count > 0
            ? query.Sort
            : schema.PrimaryKeyFields.Select(field => new SortKey(field)).ToList();
        var parts = new List<string>();
        foreach (var key in keys)
        {
            var field = schema.Field(key.Field);
            if (field is null)
            {
                continue;
            }

            var collate = FieldTypes.IsText(field.Type) ? " COLLATE THIX" : string.Empty;
            parts.Add(SqliteSchema.Quote(field.Name) + collate + (key.Descending ? " DESC" : string.Empty));
        }

        parts.Add("rowid");
        return " ORDER BY " + string.Join(", ", parts);
    }

    /// <summary>
    /// The tables a change of <paramref name="table"/> reaches through relationships with Aktualisierungs-/Löschweitergabe (transitively), for one
    /// snapshot step.
    /// </summary>
    private List<string> CascadeTargets(string table, bool updates, string? field)
    {
        var result = new List<string>();
        var queue = new Queue<string>([table]);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var relationship in Schema.Relationships)
            {
                if (!relationship.EnforceIntegrity || !string.Equals(relationship.PrimaryTable, current, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (updates ? !relationship.CascadeUpdates : !relationship.CascadeDeletes)
                {
                    continue;
                }

                if (updates && field is not null && current == table && !relationship.PrimaryFields.Contains(field, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!result.Contains(relationship.ForeignTable, StringComparer.OrdinalIgnoreCase)
                    && !string.Equals(relationship.ForeignTable, table, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(relationship.ForeignTable);
                    queue.Enqueue(relationship.ForeignTable);
                }
            }
        }

        return result;
    }

    /// <summary>Runs SQLite work and turns its constraint errors into Access's words.</summary>
    internal void Translate(Action work)
    {
        try
        {
            work();
        }
        catch (SqliteException exception)
        {
            throw Explain(exception);
        }
    }

    /// <summary>A SQLite error in Access's words (a <see cref="BusinessException"/>).</summary>
    public static BusinessException Explain(SqliteException exception)
    {
        var message = exception.Message;
        if (exception.SqliteErrorCode == 19)
        {
            if (message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) || message.Contains("PRIMARY KEY", StringComparison.OrdinalIgnoreCase))
            {
                return new BusinessException(T("Die Änderung wurde nicht übernommen: Der Primärschlüssel oder ein eindeutiger Index enthielte denselben Wert zweimal. " +
                                               "Ändern Sie den Wert, damit er eindeutig ist.",
                                               "The change was not made: the primary key or a unique index would contain the same value twice. Change the value so it is unique."));
            }

            if (message.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase))
            {
                return new BusinessException(T("Der Datensatz kann nicht hinzugefügt, geändert oder gelöscht werden: Eine Beziehung mit referentieller Integrität " +
                                               "verlangt einen passenden Datensatz in der verknüpften Tabelle.",
                                               "The record can’t be added, changed or deleted: a relationship with referential integrity requires a matching record in the related table."));
            }

            if (message.Contains("NOT NULL", StringComparison.OrdinalIgnoreCase))
            {
                var field = message[(message.LastIndexOf('.') + 1)..].Trim();
                return new BusinessException(T($"Sie müssen in das Feld „{field}“ einen Wert eingeben.", $"You must enter a value in the field “{field}”."), field);
            }

            if (message.Contains("CHECK", StringComparison.OrdinalIgnoreCase))
            {
                return new BusinessException(T("Der Wert verletzt eine Gültigkeitsregel der Tabelle.", "The value violates a validation rule of the table."));
            }
        }

        return new BusinessException(T("Die Datenbank hat die Änderung abgelehnt: ", "The database refused the change: ") + message.Replace("SQLite Error " + exception.SqliteErrorCode + ": ", string.Empty, StringComparison.Ordinal));
    }

    public void Dispose()
    {
        ClearUndo();
        Store.Dispose();
    }
}
