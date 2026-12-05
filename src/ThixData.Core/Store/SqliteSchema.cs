using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ThixData.Core.Model;

namespace ThixData.Core.Store;

/// <summary>
/// The schema of the working copy in both directions: <see cref="Read"/> turns the tables, views, indexes and foreign keys of a SQLite file
/// into ThixData's schema (declared types → Access's data types), <see cref="CreateTable"/> writes the CREATE TABLE of a table (and
/// <see cref="CreateIndexes"/> its indexes) – for a SQLite file in SQLite's usual type names, for the copy of an Access file in names that
/// keep the type.
/// </summary>
public static partial class SqliteSchema
{
    /// <summary>A name as SQLite quotes it ("Name ""mit"" Anführungszeichen").</summary>
    public static string Quote(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    /// <summary>The schema of the SQLite database in <paramref name="store"/> (tables, views as queries, indexes, foreign keys as relationships).</summary>
    public static DatabaseSchema Read(DataStore store)
    {
        var tables = new List<TableSchema>();
        var queries = new List<QuerySchema>();
        var relationships = new List<RelationshipSchema>();
        foreach (var row in store.Rows("SELECT name, type, wr FROM pragma_table_list WHERE schema = 'main' ORDER BY name COLLATE NOCASE"))
        {
            var name = (string)row[0]!;
            var type = (string)row[1]!;
            if (name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var sql = store.Scalar("SELECT sql FROM sqlite_master WHERE name = $1 AND type IN ('table', 'view')", name) as string;
            if (type == "view")
            {
                queries.Add(new QuerySchema(name, ViewSelect(sql ?? string.Empty)) { Source = sql });
                continue;
            }

            if (type is not ("table" or "virtual"))
            {
                continue; // shadow tables of full-text indexes and the like belong to their virtual table
            }

            var table = ReadTable(store, name, sql) with { IsReadOnly = type == "virtual" || Convert.ToInt64(row[2], CultureInfo.InvariantCulture) != 0 };
            tables.Add(table);
            relationships.AddRange(ReadForeignKeys(store, name));
        }

        return new DatabaseSchema(DatabaseFormat.Sqlite, tables) { Queries = queries, Relationships = relationships };
    }

    private static TableSchema ReadTable(DataStore store, string name, string? sql)
    {
        var fields = new List<FieldSchema>();
        var primary = new List<(int Order, string Field)>();
        foreach (var column in store.Rows($"SELECT name, type, \"notnull\", dflt_value, pk, hidden FROM pragma_table_xinfo({Literal(name)})"))
        {
            var hidden = Convert.ToInt64(column[5], CultureInfo.InvariantCulture);
            if (hidden == 1)
            {
                continue; // a hidden column of a virtual table
            }

            var fieldName = (string)column[0]!;
            var declared = column[1] as string ?? string.Empty;
            var field = FieldOfDeclaredType(fieldName, declared) with
            {
                Required = Convert.ToInt64(column[2], CultureInfo.InvariantCulture) != 0,
                DefaultValue = column[3] as string,
                Expression = hidden is 2 or 3 ? GeneratedExpression(sql, fieldName) ?? "?" : null,
            };
            var pk = Convert.ToInt64(column[4], CultureInfo.InvariantCulture);
            if (pk > 0)
            {
                primary.Add(((int)pk, fieldName));
            }

            fields.Add(field);
        }

        var indexes = new List<IndexSchema>();
        var pkFields = primary.OrderBy(p => p.Order).Select(p => p.Field).ToList();
        var hasPrimaryIndex = false;
        foreach (var index in store.Rows($"SELECT name, \"unique\", origin, partial FROM pragma_index_list({Literal(name)}) ORDER BY seq DESC"))
        {
            var indexName = (string)index[0]!;
            var origin = index[2] as string;
            var columns = store.Rows($"SELECT name, \"desc\" FROM pragma_index_xinfo({Literal(indexName)}) WHERE key = 1 ORDER BY seqno")
                .Select(c => new IndexColumn(c[0] as string ?? "?", Convert.ToInt64(c[1], CultureInfo.InvariantCulture) != 0))
                .ToList();
            var isPrimary = origin == "pk";
            hasPrimaryIndex |= isPrimary;
            indexes.Add(new IndexSchema(isPrimary ? "PrimaryKey" : indexName, columns, Convert.ToInt64(index[1], CultureInfo.InvariantCulture) != 0, isPrimary)
            {
                Source = origin == "c" ? indexName : null, // made by CREATE INDEX (kept by name); u/pk come from the CREATE TABLE
            });
        }

        if (!hasPrimaryIndex && pkFields.Count > 0)
        {
            // INTEGER PRIMARY KEY is the rowid itself: no index of its own, numbered by SQLite – an AutoWert
            indexes.Insert(0, new IndexSchema("PrimaryKey", pkFields.Select(f => new IndexColumn(f)).ToList(), IsUnique: true, IsPrimary: true));
            if (pkFields.Count == 1)
            {
                var at = fields.FindIndex(f => string.Equals(f.Name, pkFields[0], StringComparison.OrdinalIgnoreCase));
                if (at >= 0 && fields[at].Type is FieldType.BigInt or FieldType.Long)
                {
                    fields[at] = fields[at] with { IsAutoNumber = true };
                }
            }
        }

        return new TableSchema(name, fields) { Indexes = indexes, SourceSql = sql };
    }

    private static IEnumerable<RelationshipSchema> ReadForeignKeys(DataStore store, string table)
    {
        var keys = store.Rows($"SELECT id, \"table\", \"from\", \"to\", on_update, on_delete FROM pragma_foreign_key_list({Literal(table)}) ORDER BY id, seq");
        foreach (var group in keys.GroupBy(row => Convert.ToInt64(row[0], CultureInfo.InvariantCulture)))
        {
            var rows = group.ToList();
            var parent = (string)rows[0][1]!;
            var foreignFields = rows.Select(r => (string)r[2]!).ToList();
            var primaryFields = rows.Select(r => r[3] as string).ToList();
            if (primaryFields.Any(f => f is null))
            {
                // REFERENCES parent without columns: the parent's primary key
                var parentKey = store.Rows($"SELECT name FROM pragma_table_info({Literal(parent)}) WHERE pk > 0 ORDER BY pk").Select(r => (string)r[0]!).ToList();
                primaryFields = parentKey.Count == foreignFields.Count ? parentKey.Cast<string?>().ToList() : foreignFields.Cast<string?>().ToList();
            }

            yield return new RelationshipSchema($"{parent}{table}", parent, primaryFields.Select(f => f!).ToList(), table, foreignFields, EnforceIntegrity: true,
                CascadeUpdates: string.Equals(rows[0][4] as string, "CASCADE", StringComparison.OrdinalIgnoreCase),
                CascadeDeletes: string.Equals(rows[0][5] as string, "CASCADE", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// The field a declared SQLite type stands for: VARCHAR(50) → Kurzer Text 50, TEXT → Langer Text, INTEGER → Großzahl, INT → Long Integer,
    /// SMALLINT → Integer, TINYINT → Byte, REAL/DOUBLE/FLOAT → Double, SINGLE → Single, DECIMAL(p,s) → Dezimal, CURRENCY/MONEY → Währung,
    /// DATE/DATETIME/TIMESTAMP → Datum/Uhrzeit, BOOLEAN → Ja/Nein, GUID/UUID → Replikations-ID, BLOB → OLE-Objekt.
    /// </summary>
    public static FieldSchema FieldOfDeclaredType(string name, string declared)
    {
        var type = declared.Trim().ToUpperInvariant();
        var match = TypeParameters().Match(type);
        var baseType = match.Success ? match.Groups[1].Value.Trim() : type;
        int? first = match.Success && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var a) ? a : null;
        int? second = match.Success && match.Groups[3].Success && int.TryParse(match.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : null;
        switch (baseType)
        {
            case "TINYINT" or "BYTE" or "INT1":
                return new FieldSchema(name, FieldType.Byte);
            case "SMALLINT" or "INT2" or "SHORT":
                return new FieldSchema(name, FieldType.Integer);
            case "INT" or "INT4" or "MEDIUMINT" or "LONG":
                return new FieldSchema(name, FieldType.Long);
            case "INTEGER" or "BIGINT" or "INT8" or "UNSIGNED BIG INT":
                return new FieldSchema(name, FieldType.BigInt);
            case "SINGLE":
                return new FieldSchema(name, FieldType.Single);
            case "REAL" or "DOUBLE" or "DOUBLE PRECISION" or "FLOAT" or "FLOAT8":
                return new FieldSchema(name, FieldType.Double);
            case "DECIMAL" or "NUMERIC" or "NUMBER" when first is not null:
                return new FieldSchema(name, FieldType.Decimal) { Precision = Math.Clamp(first.Value, 1, 28), Scale = Math.Clamp(second ?? 0, 0, Math.Clamp(first.Value, 1, 28)) };
            case "NUMERIC" or "DECIMAL" or "NUMBER":
                return new FieldSchema(name, FieldType.Double);
            case "CURRENCY" or "MONEY":
                return new FieldSchema(name, FieldType.Currency);
            case "DATE" or "DATETIME" or "TIMESTAMP" or "TIME" or "SMALLDATETIME" or "DATETIME2":
                return new FieldSchema(name, FieldType.DateTime);
            case "BOOLEAN" or "BOOL" or "BIT" or "YESNO":
                return new FieldSchema(name, FieldType.YesNo);
            case "GUID" or "UUID" or "UNIQUEIDENTIFIER":
                return new FieldSchema(name, FieldType.ReplicationId);
            case "BLOB" or "BINARY" or "VARBINARY" or "IMAGE":
                return new FieldSchema(name, FieldType.OleObject);
            case "HYPERLINK":
                return new FieldSchema(name, FieldType.Hyperlink);
            case "VARCHAR" or "NVARCHAR" or "CHAR" or "NCHAR" or "CHARACTER" or "VARYING CHARACTER" or "NATIVE CHARACTER" or "TEXT" when first is not null:
                return new FieldSchema(name, FieldType.ShortText) { Size = Math.Clamp(first.Value, 1, 255) };
        }

        // SQLite's affinity rules for everything else
        if (type.Contains("INT", StringComparison.Ordinal))
        {
            return new FieldSchema(name, FieldType.BigInt);
        }

        if (type.Contains("CHAR", StringComparison.Ordinal) || type.Contains("CLOB", StringComparison.Ordinal) || type.Contains("TEXT", StringComparison.Ordinal))
        {
            return new FieldSchema(name, FieldType.LongText);
        }

        if (type.Contains("REAL", StringComparison.Ordinal) || type.Contains("FLOA", StringComparison.Ordinal) || type.Contains("DOUB", StringComparison.Ordinal))
        {
            return new FieldSchema(name, FieldType.Double);
        }

        // no type (or BLOB affinity): any value – shown as text, typed input stays text
        return type.Length == 0 ? new FieldSchema(name, FieldType.LongText) : new FieldSchema(name, FieldType.Binary);
    }

    /// <summary>The type name the working copy declares for a field (read back by <see cref="FieldOfDeclaredType"/> as the same type).</summary>
    public static string DeclaredType(FieldSchema field) => field.Type switch
    {
        FieldType.ShortText => $"VARCHAR({field.Size.ToString(CultureInfo.InvariantCulture)})",
        FieldType.LongText => "TEXT",
        FieldType.Hyperlink => "TEXT",
        FieldType.Byte => "TINYINT",
        FieldType.Integer => "SMALLINT",
        FieldType.Long => field.IsAutoNumber ? "INTEGER" : "INT",
        FieldType.BigInt => "INTEGER",
        FieldType.Single => "SINGLE",
        FieldType.Double => "DOUBLE",
        FieldType.Decimal => $"DECIMAL({field.Precision.ToString(CultureInfo.InvariantCulture)},{field.Scale.ToString(CultureInfo.InvariantCulture)})",
        FieldType.Currency => "CURRENCY",
        FieldType.DateTime => "DATETIME",
        FieldType.YesNo => "BOOLEAN",
        FieldType.ReplicationId => "GUID",
        FieldType.Attachment => "INTEGER",
        _ => "BLOB",
    };

    /// <summary>
    /// True when the table's AutoWert is SQLite's rowid (one AutoWert field that is the whole primary key): SQLite numbers new rows itself.
    /// </summary>
    public static bool AutoNumberIsRowId(TableSchema table) =>
        table.PrimaryKeyFields is [var only] && table.Field(only) is { IsAutoNumber: true, Type: FieldType.Long or FieldType.BigInt };

    /// <summary>
    /// The CREATE TABLE of <paramref name="table"/> under <paramref name="name"/> (default: its own). <paramref name="sqliteFile"/>: the table of a SQLite
    /// file – NOT NULL, defaults and foreign keys are SQLite's; otherwise the copy of an Access table, whose rules the session checks.
    /// </summary>
    public static string CreateTable(TableSchema table, IReadOnlyList<RelationshipSchema> relationships, bool sqliteFile, string? name = null)
    {
        var sql = new StringBuilder();
        sql.Append("CREATE TABLE ").Append(Quote(name ?? table.Name)).Append(" (");
        var rowIdKey = AutoNumberIsRowId(table);
        var first = true;
        foreach (var field in table.Fields)
        {
            if (field.Expression is not null && sqliteFile && field.Expression != "?")
            {
                // a generated column of a SQLite file keeps its expression
                sql.Append(first ? string.Empty : ", ").Append(Quote(field.Name)).Append(' ').Append(DeclaredType(field))
                    .Append(" GENERATED ALWAYS AS (").Append(field.Expression).Append(") VIRTUAL");
                first = false;
                continue;
            }

            sql.Append(first ? string.Empty : ", ").Append(Quote(field.Name)).Append(' ');
            first = false;
            if (rowIdKey && string.Equals(field.Name, table.PrimaryKeyFields[0], StringComparison.OrdinalIgnoreCase))
            {
                sql.Append("INTEGER PRIMARY KEY").Append(sqliteFile ? " AUTOINCREMENT" : string.Empty);
                continue;
            }

            sql.Append(DeclaredType(field));
            if (sqliteFile && field.Required)
            {
                sql.Append(" NOT NULL");
            }

            if (sqliteFile && !string.IsNullOrWhiteSpace(field.DefaultValue))
            {
                sql.Append(" DEFAULT ").Append(SqliteDefault(field.DefaultValue!));
            }
        }

        if (!rowIdKey && table.PrimaryKey is { } primary && primary.Columns.Count > 0)
        {
            sql.Append(", PRIMARY KEY (").Append(string.Join(", ", primary.Columns.Select(c => Quote(c.Field)))).Append(')');
        }

        foreach (var relationship in relationships.Where(r => r.EnforceIntegrity && string.Equals(r.ForeignTable, table.Name, StringComparison.OrdinalIgnoreCase)))
        {
            sql.Append(", FOREIGN KEY (").Append(string.Join(", ", relationship.ForeignFields.Select(Quote))).Append(") REFERENCES ")
                .Append(Quote(relationship.PrimaryTable)).Append(" (").Append(string.Join(", ", relationship.PrimaryFields.Select(Quote))).Append(')');
            if (relationship.CascadeUpdates)
            {
                sql.Append(" ON UPDATE CASCADE");
            }

            if (relationship.CascadeDeletes)
            {
                sql.Append(" ON DELETE CASCADE");
            }
        }

        sql.Append(')');
        return sql.ToString();
    }

    /// <summary>
    /// The CREATE INDEX statements of the table's indexes besides the primary key. SQLite's index names are unique in the whole file: the copy of an
    /// Access table names them after the table (Access's names stay in the schema); a SQLite file keeps its own names.
    /// </summary>
    public static IEnumerable<string> CreateIndexes(TableSchema table, bool sqliteFile)
    {
        var number = 0;
        foreach (var index in table.Indexes)
        {
            number++;
            if (index.IsPrimary || index.Columns.Count == 0 || index.Columns.Any(c => table.Field(c.Field) is null))
            {
                continue;
            }

            var name = sqliteFile ? index.Name : $"{table.Name}·{number}·{index.Name}";
            yield return $"CREATE {(index.IsUnique ? "UNIQUE " : string.Empty)}INDEX {Quote(name)} ON {Quote(table.Name)} ("
                + string.Join(", ", index.Columns.Select(c => Quote(c.Field) + (c.Descending ? " DESC" : string.Empty))) + ")";
        }
    }

    /// <summary>A default of a SQLite file as written in its CREATE TABLE (a bare word or expression gets parentheses).</summary>
    private static string SqliteDefault(string value)
    {
        var text = value.Trim();
        if (text.StartsWith('(') || text.StartsWith('\'') || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            || text.Equals("NULL", StringComparison.OrdinalIgnoreCase) || text.StartsWith("CURRENT_", StringComparison.OrdinalIgnoreCase))
        {
            return text;
        }

        return "(" + text + ")";
    }

    /// <summary>The SELECT of a CREATE VIEW.</summary>
    public static string ViewSelect(string createView)
    {
        var match = ViewBody().Match(createView);
        return match.Success ? match.Groups[1].Value.Trim() : createView;
    }

    private static string? GeneratedExpression(string? sql, string field)
    {
        if (sql is null)
        {
            return null;
        }

        var pattern = new Regex("(?:\"" + Regex.Escape(field.Replace("\"", "\"\"", StringComparison.Ordinal)) + "\"|\\b" + Regex.Escape(field) + "\\b)[^,]*?\\bAS\\s*\\(",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var match = pattern.Match(sql);
        if (!match.Success)
        {
            return null;
        }

        var start = match.Index + match.Length;
        var depth = 1;
        for (var at = start; at < sql.Length; at++)
        {
            depth += sql[at] == '(' ? 1 : sql[at] == ')' ? -1 : 0;
            if (depth == 0)
            {
                return sql[start..at].Trim();
            }
        }

        return null;
    }

    /// <summary>A text as an SQL string literal.</summary>
    public static string Literal(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    [GeneratedRegex(@"^\s*([A-Z ]+?)\s*\(\s*(\d+)\s*(?:,\s*(\d+)\s*)?\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TypeParameters();

    [GeneratedRegex(@"^\s*CREATE\s+(?:TEMP\s+|TEMPORARY\s+)?VIEW\s+(?:IF\s+NOT\s+EXISTS\s+)?(?:""(?:[^""]|"""")*""|\[[^\]]*\]|`[^`]*`|[^\s(]+)\s*(?:\([^)]*\)\s*)?AS\s+(.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex ViewBody();
}
