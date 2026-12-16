using System.Globalization;
using Microsoft.Data.Sqlite;
using ThixData.Access;
using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixData.Core.Sql;
using ThixData.Core.Store;
using ThixOffice.Core.Formats.OfficeCrypto;

namespace ThixData.Core.Formats;

/// <summary>
/// Access files (.accdb, .mdb) in and out of the working copy, through ThixData.Access: reading maps Access's columns, indexes, relationships and
/// queries onto ThixData's schema (the Access objects stay attached as <c>Source</c>), the rows go into the working copy; writing rewrites only the
/// tables that changed in the file they came from (or in an empty Access file).
/// </summary>
public static partial class AccessFiles
{
    /// <summary>True for the first bytes of a Jet or ACE database ("Standard Jet DB" / "Standard ACE DB" at offset 4).</summary>
    public static bool IsAccess(ReadOnlySpan<byte> header) => AccessFile.IsAccess(header);

    /// <summary>Reads an Access file into a new working copy; the notes name what the file has that ThixData lists but does not open.</summary>
    public static (DataSession Session, string? Notes) Read(byte[] file, string? password = null)
    {
        AccessDatabase database;
        try
        {
            database = AccessDatabase.Open(file, password);
        }
        catch (AccessPasswordException exception)
        {
            throw exception.IsMissing ? new PasswordRequiredException(T("die Access-Datenbank", "the Access database")) : new WrongPasswordException();
        }

        var format = database.Format switch
        {
            AccessFormat.Jet3 => DatabaseFormat.Mdb97,
            AccessFormat.Jet4 => DatabaseFormat.Mdb,
            _ => DatabaseFormat.Accdb,
        };
        var tables = database.Tables.Select(ToSchema).ToList();
        var schema = new DatabaseSchema(format, tables)
        {
            Relationships = database.Relationships.Select(r => new RelationshipSchema(r.Name, r.PrimaryTable, r.PrimaryColumns, r.ForeignTable, r.ForeignColumns,
                r.EnforceIntegrity, r.CascadeUpdates, r.CascadeDeletes, r.JoinType switch { 2 => RelationshipJoin.LeftOuter, 3 => RelationshipJoin.RightOuter, _ => RelationshipJoin.Inner })
            {
                IsOneToMany = !r.IsOneToOne,
            }).ToList(),
            Queries = database.Queries.Where(q => !q.IsHidden).Select(q => new QuerySchema(q.Name, q.Sql, KindOf(q.Type)) { Source = q }).ToList(),
            Objects = database.Objects.Select(o => new DatabaseObject(o.Name, o.Kind switch
            {
                AccessObjectKind.Form => DatabaseObjectKind.Form,
                AccessObjectKind.Report => DatabaseObjectKind.Report,
                AccessObjectKind.Macro => DatabaseObjectKind.Macro,
                AccessObjectKind.Module => DatabaseObjectKind.Module,
                _ => DatabaseObjectKind.LinkedTable,
            })).ToList(),
        };

        var store = DataStore.CreateEmpty();
        try
        {
            var session = new DataSession(store, schema);
            store.Execute("PRAGMA foreign_keys = OFF");
            store.InTransaction(_ =>
            {
                foreach (var (table, source) in tables.Zip(database.Tables))
                {
                    session.BuildTable(table, schema.Relationships);
                    Load(session, table, source);
                    session.SeedAutoNumber(table.Name, source.LastAutoNumber + 1);
                }
            });
            store.Execute("PRAGMA foreign_keys = ON");
            session.MarkSaved();
            return (session, DataDocument.NotesOf(schema));
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    private static QueryKind KindOf(AccessQueryType type) => type switch
    {
        AccessQueryType.MakeTable => QueryKind.MakeTable,
        AccessQueryType.Append => QueryKind.Append,
        AccessQueryType.Update => QueryKind.Update,
        AccessQueryType.Delete => QueryKind.Delete,
        AccessQueryType.Crosstab => QueryKind.Crosstab,
        AccessQueryType.DataDefinition => QueryKind.DataDefinition,
        AccessQueryType.PassThrough => QueryKind.PassThrough,
        AccessQueryType.Union => QueryKind.Union,
        _ => QueryKind.Select,
    };

    /// <summary>ThixData's schema of an Access table (the table, its columns and indexes stay attached as Source).</summary>
    public static TableSchema ToSchema(AccessTable table)
    {
        var fields = table.Columns.Select(ToField).ToList();
        var indexes = table.Indexes
            .Where(index => index.Columns.All(c => table.Column(c.Column) is not null))
            .Select(index => new IndexSchema(index.Name, index.Columns.Select(c => new IndexColumn(c.Column, c.Descending)).ToList(), index.IsUnique || index.IsPrimaryKey, index.IsPrimaryKey, index.IgnoreNulls)
            {
                Source = index,
                IsForeignKey = index.IsForeignKey,
            }).ToList();
        return new TableSchema(table.Name, fields) { Indexes = indexes, Description = table.Description, Source = table };
    }

    private static FieldSchema ToField(AccessColumn column)
    {
        var type = column.Type switch
        {
            AccessType.Boolean => FieldType.YesNo,
            AccessType.Byte => FieldType.Byte,
            AccessType.Integer => FieldType.Integer,
            AccessType.Long => FieldType.Long,
            AccessType.BigInt => FieldType.BigInt,
            AccessType.Money => FieldType.Currency,
            AccessType.Single => FieldType.Single,
            AccessType.Double => FieldType.Double,
            AccessType.DateTime => FieldType.DateTime,
            AccessType.Text => FieldType.ShortText,
            AccessType.Memo => column.IsHyperlink ? FieldType.Hyperlink : FieldType.LongText,
            AccessType.Ole => FieldType.OleObject,
            AccessType.Guid => FieldType.ReplicationId,
            AccessType.Numeric => FieldType.Decimal,
            AccessType.Complex => FieldType.Attachment,
            _ => FieldType.Binary,
        };
        return new FieldSchema(column.Name, type)
        {
            Size = column.Type == AccessType.Text ? Math.Clamp(column.TextLength, 1, 255) : 255,
            Precision = column.Type == AccessType.Numeric ? Math.Clamp((int)column.Precision, 1, 28) : 18,
            Scale = column.Type == AccessType.Numeric ? Math.Clamp((int)column.Scale, 0, 28) : 0,
            IsAutoNumber = column.IsAutoNumber,
            Required = column.IsRequired,
            AllowZeroLength = column.AllowZeroLength,
            DefaultValue = column.DefaultValue,
            Description = column.Description,
            Caption = column.Caption,
            Format = column.Format,
            InputMask = column.InputMask,
            ValidationRule = column.ValidationRule,
            ValidationText = column.ValidationText,
            DecimalPlaces = column.DecimalPlaces,
            Expression = column.IsCalculated ? column.Expression ?? "?" : null,
            Source = column,
        };
    }

    /// <summary>A value of the Access reader as a value of the field (the working copy's CLR conventions).</summary>
    private static object? ToValue(FieldSchema field, object? value) => value switch
    {
        AccessComplexValue complex => (long)complex.Id,
        float single => (double)(decimal)single,
        _ => value,
    };

    private static void Load(DataSession session, TableSchema table, AccessTable source)
    {
        var fields = table.Fields;
        var sql = $"INSERT INTO main.{SqliteSchema.Quote(table.Name)} ({DataSession.ColumnList(table)}) VALUES ({string.Join(", ", fields.Select((_, i) => "$" + (i + 1).ToString(CultureInfo.InvariantCulture)))})";
        using var command = session.Store.Command(sql, new object?[fields.Count]);
        command.Prepare();
        foreach (var row in source.ReadRows())
        {
            for (var index = 0; index < fields.Count; index++)
            {
                command.Parameters[index].Value = session.Stored(fields[index], ToValue(fields[index], row[index])) ?? DBNull.Value;
            }

            command.ExecuteNonQuery();
        }
    }

    /// <summary>The working copy of an Access database as a SQLite file: dates as ISO text, the queries SQLite can run as views.</summary>
    public static void WriteSqlite(DataSession session, Stream stream)
    {
        session.Store.WriteSqlite(stream, writeAheadLog: false, prepare: connection =>
        {
            foreach (var table in session.Schema.Tables)
            {
                foreach (var field in table.Fields.Where(f => f.Type == FieldType.DateTime))
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = $"UPDATE {SqliteSchema.Quote(table.Name)} SET {SqliteSchema.Quote(field.Name)} = " +
                                          $"strftime('%Y-%m-%d %H:%M:%S', {SqliteSchema.Quote(field.Name)} + 2415018.5) WHERE typeof({SqliteSchema.Quote(field.Name)}) IN ('real', 'integer')";
                    command.ExecuteNonQuery();
                }
            }

            foreach (var query in session.Schema.Queries.Where(q => q.Kind is QueryKind.Select or QueryKind.Union))
            {
                if (SqliteView(query) is not { } select)
                {
                    continue;
                }

                try
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = $"CREATE VIEW {SqliteSchema.Quote(query.Name)} AS {select}";
                    command.ExecuteNonQuery();
                }
                catch (SqliteException)
                {
                    // a query that needs something SQLite lacks stays out (SqliteLosses names it)
                }
            }
        });
    }

    /// <summary>The SELECT of a saved Access query as plain SQLite (no Access functions), or null when it needs them.</summary>
    internal static string? SqliteView(QuerySchema query)
    {
        try
        {
            var statement = AccessSql.Translate(query.Sql);
            var sql = statement.Sql.Replace(" COLLATE THIX", " COLLATE NOCASE", StringComparison.Ordinal);
            return statement.Kind is QueryKind.Select or QueryKind.Union && !sql.Contains("access_", StringComparison.Ordinal) && !sql.Contains("thix_", StringComparison.Ordinal) ? sql : null;
        }
        catch (AccessSqlException)
        {
            return null;
        }
    }

    /// <summary>What an Access database loses as a SQLite file (forms and the like, queries SQLite cannot run), in German, or empty.</summary>
    public static IReadOnlyList<string> SqliteLosses(DatabaseSchema schema)
    {
        var losses = new List<string>();
        var queries = schema.Queries.Where(q => !(q.Kind is QueryKind.Select or QueryKind.Union) || SqliteView(q) is null).Select(q => q.Name).ToList();
        if (queries.Count > 0)
        {
            losses.Add(T($"{queries.Count} Abfragen (Aktionsabfragen oder mit Access-Funktionen): {string.Join(", ", queries.Take(5))}{(queries.Count > 5 ? " …" : string.Empty)}", $"{queries.Count} queries (action queries or with Access functions): {string.Join(", ", queries.Take(5))}{(queries.Count > 5 ? " …" : string.Empty)}"));
        }

        if (schema.Objects.Count > 0)
        {
            losses.Add(T($"{schema.Objects.Count} Formulare, Berichte, Makros oder Module", $"{schema.Objects.Count} forms, reports, macros or modules"));
        }

        if (schema.Tables.SelectMany(t => t.Fields).Any(f => f.Caption is not null || f.Description is not null || f.Format is not null || f.ValidationRule is not null))
        {
            losses.Add(T("Feldeigenschaften wie Beschriftung, Beschreibung, Format und Gültigkeitsregeln", "Field properties such as caption, description, format and validation rules"));
        }

        return losses;
    }

    /// <summary>
    /// After a save into an Access file: the sources of the schema become the tables, columns, indexes and queries of the file just written (the next
    /// save rewrites only what changes after this one).
    /// </summary>
    public static void Refresh(DataSession session, byte[] file, DatabaseFormat format, string? password = null)
    {
        var database = AccessDatabase.Open(file, password);
        var tables = session.Schema.Tables.Select(table =>
        {
            if (database.Tables.FirstOrDefault(t => string.Equals(t.Name, table.Name, StringComparison.OrdinalIgnoreCase)) is not { } written)
            {
                return table;
            }

            return table with
            {
                Source = written,
                Fields = table.Fields.Select(f => f with { Source = written.Column(f.Name) }).ToList(),
                Indexes = table.Indexes.Select(i => i with { Source = written.Indexes.FirstOrDefault(x => string.Equals(x.Name, i.Name, StringComparison.OrdinalIgnoreCase)) }).ToList(),
            };
        }).ToList();
        var queries = session.Schema.Queries.Select(query =>
            database.Queries.FirstOrDefault(q => !q.IsHidden && string.Equals(q.Name, query.Name, StringComparison.OrdinalIgnoreCase)) is { } written
                ? query with { Source = written }
                : query).ToList();
        session.ReplaceSchema(session.Schema with { Format = format, Tables = tables, Queries = queries });
    }
}
