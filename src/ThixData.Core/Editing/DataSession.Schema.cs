using System.Globalization;
using Microsoft.Data.Sqlite;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Models;

namespace ThixData.Core.Editing;

/// <summary>The design of the database: tables, fields, relationships and queries, each change one undoable step.</summary>
public sealed partial class DataSession
{
    /// <summary>Access's longest name of a table, field or query.</summary>
    public const int MaxNameLength = 64;

    /// <summary>
    /// Checks a name of a table, field or query by Access's rules (1–64 characters, none of . ! ` [ ], no leading space, no control characters);
    /// a <see cref="BusinessException"/> at <paramref name="field"/>.
    /// </summary>
    public static void CheckName(string? name, string what, string field = "Name")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new BusinessException(T($"Geben Sie einen Namen für {what} ein.", $"Enter a name for {what}."), field);
        }

        if (name.Length > MaxNameLength)
        {
            throw new BusinessException(T($"Der Name ist zu lang: höchstens {MaxNameLength} Zeichen.", $"The name is too long: at most {MaxNameLength} characters."), field);
        }

        if (name.StartsWith(' '))
        {
            throw new BusinessException(T("Ein Name darf nicht mit einem Leerzeichen beginnen.", "A name can’t begin with a space."), field);
        }

        if (name.IndexOfAny(['.', '!', '`', '[', ']']) >= 0 || name.Any(char.IsControl))
        {
            throw new BusinessException(T("Ein Name darf keine Punkte (.), Ausrufezeichen (!), Akzente (`) und eckigen Klammern ([ ]) enthalten.", "A name can’t contain periods (.), exclamation points (!), accent graves (`) or brackets ([ ])."), field);
        }
    }

    /// <summary>Checks that no table or query (other than <paramref name="except"/>) is called <paramref name="name"/>.</summary>
    private void CheckFreeName(string name, string? except = null)
    {
        if (except is not null && string.Equals(name, except, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (Schema.HasObjectNamed(name) || name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessException(T($"Es gibt bereits ein Objekt namens „{name}“. Wählen Sie einen anderen Namen.", $"There is already an object named “{name}”. Choose another name."), "Name");
        }
    }

    /// <summary>A name for a new object: "Tabelle1", "Tabelle2" … that no table or query has.</summary>
    public string FreeName(string stem)
    {
        for (var number = 1; ; number++)
        {
            var name = stem + number.ToString(CultureInfo.InvariantCulture);
            if (!Schema.HasObjectNamed(name))
            {
                return name;
            }
        }
    }

    private void CheckTable(TableSchema table)
    {
        CheckName(table.Name, T("die Tabelle", "the table"));
        if (table.Fields.Count == 0)
        {
            throw new BusinessException(T("Eine Tabelle braucht mindestens ein Feld.", "A table needs at least one field."));
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in table.Fields)
        {
            CheckName(field.Name, T("das Feld", "the field"), field.Name);
            if (!names.Add(field.Name))
            {
                throw new BusinessException(T($"Der Feldname „{field.Name}“ kommt zweimal vor.", $"The field name “{field.Name}” appears twice."), field.Name);
            }

            if (field.Type == FieldType.ShortText && field.Size is < 1 or > 255)
            {
                throw new BusinessException(T($"Die Feldgröße von „{field.Name}“ muss zwischen 1 und 255 liegen.", $"The field size of “{field.Name}” must be between 1 and 255."), field.Name);
            }

            if (field.Type == FieldType.Decimal && (field.Precision is < 1 or > 28 || field.Scale < 0 || field.Scale > field.Precision))
            {
                throw new BusinessException(T($"Genauigkeit (1–28) und Dezimalstellen (bis zur Genauigkeit) von „{field.Name}“ passen nicht.", $"The precision (1–28) and decimal places (up to the precision) of “{field.Name}” don’t match."), field.Name);
            }
        }

        if (table.Fields.Count(field => field.IsAutoNumber) > 1)
        {
            throw new BusinessException(T("Eine Tabelle kann nur ein AutoWert-Feld haben.", "A table can have only one AutoNumber field."));
        }

        foreach (var index in table.Indexes)
        {
            foreach (var column in index.Columns)
            {
                if (table.Field(column.Field) is null)
                {
                    throw new BusinessException(T($"Der Index „{index.Name}“ nennt das Feld „{column.Field}“, das es nicht gibt.", $"The index “{index.Name}” names the field “{column.Field}”, which doesn’t exist."));
                }
            }

            if (index.IsPrimary && index.Columns.Any(column => table.Field(column.Field) is { Type: FieldType.LongText or FieldType.OleObject or FieldType.Attachment or FieldType.Hyperlink }))
            {
                throw new BusinessException(T("Felder vom Typ Langer Text, Link, OLE-Objekt oder Anlage können nicht Teil des Primärschlüssels sein.", "Fields of the type Long Text, Hyperlink, OLE Object or Attachment can’t be part of the primary key."));
            }
        }
    }

    // ---------------------------------------------------------------- tables

    /// <summary>Creates a table (Erstellen › Tabelle, Tabellenentwurf) with no rows.</summary>
    public void CreateTable(TableSchema table)
    {
        CheckTable(table);
        CheckFreeName(table.Name);
        var after = Schema with { Tables = [.. Schema.Tables, table] };
        RunSnapshotted(T("Tabelle erstellen", "Create Table"), [], () => BuildTable(table, after.Relationships), after, changedTables: [table.Name]);
    }

    /// <summary>Creates a table with rows (Externe Daten › Importieren) as ONE step; <paramref name="rows"/> are CLR values in the order of its fields.</summary>
    public void ImportTable(TableSchema table, IReadOnlyList<object?[]> rows)
    {
        CheckTable(table);
        CheckFreeName(table.Name);
        var after = Schema with { Tables = [.. Schema.Tables, table] };
        RunSnapshotted(T("Importieren", "Import"), [], () =>
        {
            BuildTable(table, after.Relationships);
            var columns = table.Fields.Where(f => f.Expression is null).ToList();
            var sql = $"INSERT INTO main.{SqliteSchema.Quote(table.Name)} ({string.Join(", ", columns.Select(f => SqliteSchema.Quote(f.Name)))}) VALUES ({string.Join(", ", columns.Select((_, i) => "$" + (i + 1).ToString(CultureInfo.InvariantCulture)))})";
            using var command = Store.Command(sql, new object?[columns.Count]);
            command.Prepare();
            foreach (var row in rows)
            {
                for (var index = 0; index < columns.Count; index++)
                {
                    command.Parameters[index].Value = Stored(columns[index], row[table.Fields.ToList().IndexOf(columns[index])]) ?? DBNull.Value;
                }

                Translate(() => command.ExecuteNonQuery());
            }
        }, after, changedTables: [table.Name]);
    }

    /// <summary>
    /// Changes the design of a table: <paramref name="table"/> is the new design, <paramref name="sources"/> names for each new field the old field its
    /// values come from (a field missing there is new and empty). Values convert to the new types (what does not fit becomes empty – ask first with
    /// <see cref="CountLostValues"/>). A field a relationship needs cannot go.
    /// </summary>
    public void ChangeTable(string name, TableSchema table, IReadOnlyDictionary<string, string> sources)
    {
        var old = TableOf(name);
        RefuseReadOnly(old);
        CheckTable(table);
        CheckFreeName(table.Name, except: name);
        foreach (var relationship in Schema.Relationships)
        {
            IEnumerable<string> Needed() =>
                string.Equals(relationship.PrimaryTable, name, StringComparison.OrdinalIgnoreCase) ? relationship.PrimaryFields
                : string.Equals(relationship.ForeignTable, name, StringComparison.OrdinalIgnoreCase) ? relationship.ForeignFields : [];
            foreach (var needed in Needed())
            {
                if (!sources.Values.Contains(needed, StringComparer.OrdinalIgnoreCase))
                {
                    throw new BusinessException(T($"Das Feld „{needed}“ kann nicht gelöscht werden: Es gehört zur Beziehung zwischen „{relationship.PrimaryTable}“ und „{relationship.ForeignTable}“. " +
                                                  "Löschen Sie zuerst die Beziehung.",
                                                  $"The field “{needed}” can’t be deleted: it is part of the relationship between “{relationship.PrimaryTable}” and “{relationship.ForeignTable}”. Delete the relationship first."), needed);
                }
            }
        }

        var relationships = Schema.Relationships.Select(relationship => Renamed(relationship, name, table.Name, sources)).ToList();
        var tables = Schema.Tables.Select(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) ? table : t).ToList();
        var after = Schema with { Tables = tables, Relationships = relationships };
        RunSnapshotted(T("Tabellenentwurf ändern", "Change Table Design"), [name], () =>
        {
            var rows = Store.Rows($"SELECT rowid, {ColumnList(old)} FROM main.{SqliteSchema.Quote(old.Name)}");
            Store.Execute($"DROP TABLE main.{SqliteSchema.Quote(old.Name)}");
            BuildTable(table, relationships);
            InsertConverted(old, table, sources, rows);
        }, after, changedTables: [table.Name], changesRelationships: !ReferenceEquals(relationships, Schema.Relationships) && relationships.Count > 0);
    }

    /// <summary>How many values of the table would become empty by <see cref="ChangeTable"/> (they do not fit the new type or size).</summary>
    public int CountLostValues(string name, TableSchema table, IReadOnlyDictionary<string, string> sources)
    {
        var old = TableOf(name);
        var lost = 0;
        foreach (var row in Store.Rows($"SELECT rowid, {ColumnList(old)} FROM main.{SqliteSchema.Quote(old.Name)}"))
        {
            foreach (var field in table.Fields)
            {
                if (!sources.TryGetValue(field.Name, out var sourceName) || old.IndexOf(sourceName) is var at && at < 0)
                {
                    continue;
                }

                var value = FieldValues.FromStorage(old.Fields[at], row[at + 1]);
                if (value is not null && ConvertValue(value, old.Fields[at], field, out _) is null)
                {
                    lost++;
                }
            }
        }

        return lost;
    }

    /// <summary>Renames a table (relationships follow; queries keep their SQL, like Access without Objektnamen-Autokorrektur).</summary>
    public void RenameTable(string name, string newName)
    {
        var table = TableOf(name);
        CheckName(newName, T("die Tabelle", "the table"));
        if (string.Equals(name, newName, StringComparison.Ordinal))
        {
            return;
        }

        CheckFreeName(newName, except: name);
        var after = Schema with
        {
            Tables = Schema.Tables.Select(t => ReferenceEquals(t, table) ? t with { Name = newName } : t).ToList(),
            Relationships = Schema.Relationships.Select(r => Renamed(r, name, newName, null)).ToList(),
        };
        if (_changedTables.Remove(name))
        {
            _changedTables.Add(newName);
        }

        var step = new SchemaStep(T("Tabelle umbenennen", "Rename Table"), Schema, after, (session, _, to) =>
        {
            var (oldName, target) = ReferenceEquals(to, after) ? (table.Name, newName) : (newName, table.Name);
            session.Store.Execute("PRAGMA legacy_alter_table = ON");
            try
            {
                session.Store.Execute($"ALTER TABLE main.{SqliteSchema.Quote(oldName)} RENAME TO {SqliteSchema.Quote(target)}");
            }
            finally
            {
                session.Store.Execute("PRAGMA legacy_alter_table = OFF");
            }

            session.SetSchema(to);
        }, [newName], changesQueries: false, changesRelationships: true);
        step.Redo(this);
        Record(step);
    }

    /// <summary>Deletes a table with its rows and the relationships it takes part in.</summary>
    public void DeleteTable(string name)
    {
        var table = TableOf(name);
        var after = Schema with
        {
            Tables = Schema.Tables.Where(t => !ReferenceEquals(t, table)).ToList(),
            Relationships = Schema.Relationships.Where(r => !Involves(r, name)).ToList(),
        };
        var related = Schema.Relationships.Where(r => Involves(r, name) && r.EnforceIntegrity)
            .SelectMany(r => new[] { r.PrimaryTable, r.ForeignTable })
            .Where(t => !string.Equals(t, name, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        RunSnapshotted(T("Tabelle löschen", "Delete Table"), [name, .. related], () =>
        {
            Store.Execute($"DROP TABLE main.{SqliteSchema.Quote(name)}");
            foreach (var other in related)
            {
                // the foreign keys of the relationships go with them: the related tables are built again without them
                var schema = after.Table(other)!;
                var rows = Store.Rows($"SELECT rowid, {ColumnList(schema)} FROM main.{SqliteSchema.Quote(other)}");
                Store.Execute($"DROP TABLE main.{SqliteSchema.Quote(other)}");
                BuildTable(schema, after.Relationships);
                InsertConverted(schema, schema, schema.Fields.ToDictionary(f => f.Name, f => f.Name), rows);
            }
        }, after, changedTables: related, changesRelationships: related.Count > 0 || Schema.Relationships.Any(r => Involves(r, name)));
        _changedTables.Remove(name);
    }

    /// <summary>
    /// Sets the relationships of the database (Beziehungen). Tables whose foreign keys change are built again; existing rows that break a relationship
    /// with referential integrity are refused in Access's words.
    /// </summary>
    public void SetRelationships(IReadOnlyList<RelationshipSchema> relationships)
    {
        foreach (var relationship in relationships)
        {
            var primary = TableOf(relationship.PrimaryTable);
            var foreign = TableOf(relationship.ForeignTable);
            if (relationship.PrimaryFields.Count == 0 || relationship.PrimaryFields.Count != relationship.ForeignFields.Count)
            {
                throw new BusinessException(T("Eine Beziehung verbindet gleich viele Felder beider Tabellen.", "A relationship joins the same number of fields of both tables."));
            }

            foreach (var field in relationship.PrimaryFields)
            {
                _ = primary.Field(field) ?? throw new BusinessException(T($"Das Feld „{field}“ gibt es in „{primary.Name}“ nicht.", $"The field “{field}” doesn’t exist in “{primary.Name}”."));
            }

            foreach (var field in relationship.ForeignFields)
            {
                _ = foreign.Field(field) ?? throw new BusinessException(T($"Das Feld „{field}“ gibt es in „{foreign.Name}“ nicht.", $"The field “{field}” doesn’t exist in “{foreign.Name}”."));
            }

            if (relationship.EnforceIntegrity && !HasUniqueKey(primary, relationship.PrimaryFields))
            {
                throw new BusinessException(T($"Referentielle Integrität braucht einen Primärschlüssel oder eindeutigen Index auf {string.Join(", ", relationship.PrimaryFields)} in „{primary.Name}“.", $"Referential integrity needs a primary key or unique index on {string.Join(", ", relationship.PrimaryFields)} in “{primary.Name}”."));
            }
        }

        var changed = relationships.Concat(Schema.Relationships)
            .Where(r => !Schema.Relationships.Contains(r) || !relationships.Contains(r))
            .Where(r => r.EnforceIntegrity)
            .Select(r => r.ForeignTable)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var after = Schema with { Relationships = relationships };
        RunSnapshotted(T("Beziehungen ändern", "Change Relationships"), changed, () =>
        {
            foreach (var name in changed)
            {
                var schema = TableOf(name);
                var rows = Store.Rows($"SELECT rowid, {ColumnList(schema)} FROM main.{SqliteSchema.Quote(name)}");
                Store.Execute($"DROP TABLE main.{SqliteSchema.Quote(name)}");
                BuildTable(schema, relationships);
                InsertConverted(schema, schema, schema.Fields.ToDictionary(f => f.Name, f => f.Name), rows);
            }

            var violations = Store.Rows("PRAGMA foreign_key_check");
            if (violations.Count > 0)
            {
                throw new BusinessException(T($"Die referentielle Integrität kann nicht erzwungen werden: Die Tabelle „{violations[0][0]}“ enthält Datensätze ohne passenden Datensatz in „{violations[0][2]}“.", $"Referential integrity can’t be enforced: the table “{violations[0][0]}” contains records without a matching record in “{violations[0][2]}”."));
            }
        }, after, changedTables: changed, changesRelationships: true);
    }

    private static bool HasUniqueKey(TableSchema table, IReadOnlyList<string> fields) =>
        table.Indexes.Any(index => (index.IsPrimary || index.IsUnique) && index.Columns.Count == fields.Count
                                   && index.Columns.All(column => fields.Contains(column.Field, StringComparer.OrdinalIgnoreCase)));

    private static bool Involves(RelationshipSchema relationship, string table) =>
        string.Equals(relationship.PrimaryTable, table, StringComparison.OrdinalIgnoreCase) || string.Equals(relationship.ForeignTable, table, StringComparison.OrdinalIgnoreCase);

    private static RelationshipSchema Renamed(RelationshipSchema relationship, string oldTable, string newTable, IReadOnlyDictionary<string, string>? sources)
    {
        string Field(string field) => sources?.FirstOrDefault(pair => string.Equals(pair.Value, field, StringComparison.OrdinalIgnoreCase)).Key ?? field;
        var result = relationship;
        if (string.Equals(relationship.PrimaryTable, oldTable, StringComparison.OrdinalIgnoreCase))
        {
            result = result with { PrimaryTable = newTable, PrimaryFields = relationship.PrimaryFields.Select(Field).ToList() };
        }

        if (string.Equals(relationship.ForeignTable, oldTable, StringComparison.OrdinalIgnoreCase))
        {
            result = result with { ForeignTable = newTable, ForeignFields = relationship.ForeignFields.Select(Field).ToList() };
        }

        return result;
    }

    /// <summary>Creates a table and its indexes in the working copy (no rows).</summary>
    internal void BuildTable(TableSchema table, IReadOnlyList<RelationshipSchema> relationships)
    {
        try
        {
            Store.Execute(SqliteSchema.CreateTable(table, relationships, IsSqliteFile));
            foreach (var index in SqliteSchema.CreateIndexes(table, IsSqliteFile))
            {
                Store.Execute(index);
            }
        }
        catch (SqliteException exception)
        {
            throw Explain(exception);
        }
    }

    /// <summary>Puts rows of <paramref name="from"/> into <paramref name="to"/> by the field sources, converted, with their rowids.</summary>
    private void InsertConverted(TableSchema from, TableSchema to, IReadOnlyDictionary<string, string> sources, List<object?[]> rows)
    {
        var targets = to.Fields.Where(f => !(f.Expression is not null && IsSqliteFile)).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        var sql = $"INSERT INTO main.{SqliteSchema.Quote(to.Name)} (rowid, {string.Join(", ", targets.Select(f => SqliteSchema.Quote(f.Name)))}) VALUES ($1, "
                  + string.Join(", ", targets.Select((_, i) => "$" + (i + 2).ToString(CultureInfo.InvariantCulture))) + ")";
        using var command = Store.Command(sql, new object?[targets.Count + 1]);
        command.Prepare();
        foreach (var row in rows)
        {
            command.Parameters[0].Value = row[0];
            for (var index = 0; index < targets.Count; index++)
            {
                var field = targets[index];
                object? stored = null;
                if (sources.TryGetValue(field.Name, out var sourceName) && from.IndexOf(sourceName) is var at && at >= 0)
                {
                    var source = from.Fields[at];
                    if (source.Type == field.Type && source.Size <= field.Size || !FieldTypes.IsText(field.Type) && source.Type == field.Type)
                    {
                        stored = row[at + 1];
                    }
                    else
                    {
                        var value = FieldValues.FromStorage(source, row[at + 1]);
                        stored = Stored(field, value is null ? null : ConvertValue(value, source, field, out _));
                    }
                }

                command.Parameters[index + 1].Value = stored ?? DBNull.Value;
            }

            command.ExecuteNonQuery();
        }
    }

    /// <summary>A value of one field type as another (Access's conversions); null when it does not fit (<paramref name="truncated"/> for a shortened text).</summary>
    internal static object? ConvertValue(object value, FieldSchema from, FieldSchema to, out bool truncated)
    {
        truncated = false;
        if (FieldTypes.IsText(to.Type))
        {
            var text = value as string ?? FieldValues.EditText(from, value);
            if (to.Type == FieldType.ShortText && text.Length > to.Size)
            {
                truncated = true;
                return text[..to.Size];
            }

            return text;
        }

        if (to.Type == from.Type)
        {
            return value;
        }

        try
        {
            if (to.Type == FieldType.YesNo && value is bool)
            {
                return value;
            }

            if (value is bool flag)
            {
                value = flag ? "-1" : "0";
            }

            return FieldValues.Parse(to, value as string ?? FieldValues.EditText(from, value));
        }
        catch (BusinessException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- snapshots

    /// <summary>
    /// Runs <paramref name="work"/> on the working copy as ONE step: the tables in <paramref name="tables"/> are copied before; after the work the
    /// schema is <paramref name="after"/> (default: as it was) and the touched tables are copied again for redo. A failing work leaves everything as
    /// it was.
    /// </summary>
    internal void RunSnapshotted(string label, IReadOnlyList<string> tables, Action work, DatabaseSchema? after = null, IReadOnlyList<string>? changedTables = null,
        bool changesRelationships = false, bool changesQueries = false)
    {
        var before = Schema;
        var existing = tables.Where(t => Schema.Table(t) is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var beforeTables = existing.Select(Snapshot).ToList();
        Store.Execute("PRAGMA foreign_keys = OFF");
        try
        {
            Store.InTransaction(_ =>
            {
                work();
                if (after is not null)
                {
                    SetSchema(after);
                }
            });
        }
        catch
        {
            SetSchema(before);
            foreach (var snapshot in beforeTables)
            {
                DropSnapshot(snapshot);
            }

            throw;
        }
        finally
        {
            Store.Execute("PRAGMA foreign_keys = ON");
        }

        var afterNames = (changedTables ?? existing).Concat(existing).Where(t => Schema.Table(t) is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var afterTables = afterNames.Select(Snapshot).ToList();
        var schemaChanged = !ReferenceEquals(before, Schema);
        Record(new SnapshotStep(label, before, Schema, beforeTables, afterTables,
            existing.Where(t => Schema.Table(t) is null).ToList(), schemaChanged, changesRelationships, changesQueries));
    }

    private TableSnapshot Snapshot(string table)
    {
        var copy = $"thix_undo_{++_snapshotNumber}";
        var create = Store.Scalar("SELECT sql FROM main.sqlite_master WHERE type = 'table' AND name = $1 COLLATE NOCASE", table) as string
                     ?? throw new InvalidOperationException($"no table {table}");
        var name = Store.Scalar("SELECT name FROM main.sqlite_master WHERE type = 'table' AND name = $1 COLLATE NOCASE", table) as string ?? table;
        var extras = Store.Rows("SELECT sql FROM main.sqlite_master WHERE tbl_name = $1 COLLATE NOCASE AND type IN ('index', 'trigger') AND sql IS NOT NULL", name)
            .Select(row => (string)row[0]!).ToList();
        var columns = Store.Rows($"SELECT name FROM pragma_table_xinfo({SqliteSchema.Literal(name)}) WHERE hidden = 0").Select(row => (string)row[0]!).ToList();
        long? sequence = null;
        if (Store.Scalar("SELECT 1 FROM main.sqlite_master WHERE name = 'sqlite_sequence'") is not null)
        {
            sequence = Store.Scalar("SELECT seq FROM main.sqlite_sequence WHERE name = $1", name) is { } seq ? Convert.ToInt64(seq, CultureInfo.InvariantCulture) : null;
        }

        var list = string.Join(", ", columns.Select(SqliteSchema.Quote));
        Store.Execute($"CREATE TEMP TABLE {SqliteSchema.Quote(copy)} AS SELECT rowid AS thix_rowid{(columns.Count > 0 ? ", " + list : string.Empty)} FROM main.{SqliteSchema.Quote(name)}");
        return new TableSnapshot(name, copy, create, columns, extras, sequence);
    }

    /// <summary>Puts the database back to <paramref name="schema"/> with the tables of <paramref name="snapshots"/>; <paramref name="drop"/> are tables to remove.</summary>
    internal void Restore(DatabaseSchema schema, IReadOnlyList<TableSnapshot> snapshots, IEnumerable<string> drop)
    {
        Store.Execute("PRAGMA foreign_keys = OFF");
        try
        {
            Store.InTransaction(_ =>
            {
                foreach (var name in drop.Concat(snapshots.Select(s => s.Table)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    Store.Execute($"DROP TABLE IF EXISTS main.{SqliteSchema.Quote(name)}");
                }

                foreach (var snapshot in snapshots)
                {
                    Store.Execute(snapshot.CreateSql);
                    var list = string.Join(", ", snapshot.Columns.Select(SqliteSchema.Quote));
                    Store.Execute($"INSERT INTO main.{SqliteSchema.Quote(snapshot.Table)} (rowid{(list.Length > 0 ? ", " + list : string.Empty)}) " +
                                  $"SELECT thix_rowid{(list.Length > 0 ? ", " + list : string.Empty)} FROM temp.{SqliteSchema.Quote(snapshot.Copy)}");
                    foreach (var extra in snapshot.Extras)
                    {
                        Store.Execute(extra);
                    }

                    if (snapshot.Sequence is { } sequence)
                    {
                        Store.Execute("DELETE FROM main.sqlite_sequence WHERE name = $1", snapshot.Table);
                        Store.Execute("INSERT INTO main.sqlite_sequence (name, seq) VALUES ($1, $2)", snapshot.Table, sequence);
                    }
                }
            });
        }
        finally
        {
            Store.Execute("PRAGMA foreign_keys = ON");
        }

        SetSchema(schema);
    }

    internal void DropSnapshot(TableSnapshot snapshot)
    {
        try
        {
            Store.Execute($"DROP TABLE IF EXISTS temp.{SqliteSchema.Quote(snapshot.Copy)}");
        }
        catch (SqliteException)
        {
            // the working copy is closing
        }
    }

    // ---------------------------------------------------------------- queries

    /// <summary>
    /// Saves a query (new, or in place of <paramref name="oldName"/>): an Access file keeps its Access SQL; a SQLite file gets a view (its SQL must
    /// run).
    /// </summary>
    public void SaveQuery(QuerySchema query, string? oldName = null)
    {
        CheckName(query.Name, T("die Abfrage", "the query"));
        CheckFreeName(query.Name, except: oldName);
        if (string.IsNullOrWhiteSpace(query.Sql))
        {
            throw new BusinessException(T("Die Abfrage hat keine SQL-Anweisung.", "The query has no SQL statement."), "Sql");
        }

        var queries = Schema.Queries.Where(q => oldName is null || !string.Equals(q.Name, oldName, StringComparison.OrdinalIgnoreCase)).ToList();
        var index = oldName is null ? -1 : Schema.Queries.ToList().FindIndex(q => string.Equals(q.Name, oldName, StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && index <= queries.Count)
        {
            queries.Insert(index, query);
        }
        else
        {
            queries.Add(query);
        }

        var after = Schema with { Queries = queries };
        var step = new SchemaStep(oldName is null ? T("Abfrage speichern", "Save Query") : T("Abfrage ändern", "Change Query"), Schema, after, ApplyQueries, [], changesQueries: true);
        step.Redo(this);
        Record(step);
    }

    /// <summary>Deletes a saved query.</summary>
    public void DeleteQuery(string name)
    {
        var after = Schema with { Queries = Schema.Queries.Where(q => !string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase)).ToList() };
        var step = new SchemaStep(T("Abfrage löschen", "Delete Query"), Schema, after, ApplyQueries, [], changesQueries: true);
        step.Redo(this);
        Record(step);
    }

    /// <summary>Renames a saved query.</summary>
    public void RenameQuery(string name, string newName)
    {
        var query = Schema.Query(name) ?? throw new BusinessException(T($"Die Abfrage „{name}“ gibt es nicht.", $"The query “{name}” doesn’t exist."));
        SaveQuery(query with { Name = newName }, name);
    }

    /// <summary>Brings the views of a SQLite file in line with <paramref name="to"/> (an Access file keeps its queries in the schema only).</summary>
    private static void ApplyQueries(DataSession session, DatabaseSchema from, DatabaseSchema to)
    {
        if (session.IsSqliteFile)
        {
            foreach (var query in from.Queries.Where(q => !to.Queries.Contains(q)))
            {
                session.Store.Execute($"DROP VIEW IF EXISTS main.{SqliteSchema.Quote(query.Name)}");
            }

            foreach (var query in to.Queries.Where(q => !from.Queries.Contains(q)))
            {
                try
                {
                    session.Store.Execute($"CREATE VIEW main.{SqliteSchema.Quote(query.Name)} AS {query.Sql.Trim().TrimEnd(';')}");
                }
                catch (SqliteException exception)
                {
                    // put the views back as they were before the error goes up
                    foreach (var added in to.Queries.Where(q => !from.Queries.Contains(q)))
                    {
                        session.Store.Execute($"DROP VIEW IF EXISTS main.{SqliteSchema.Quote(added.Name)}");
                    }

                    foreach (var removed in from.Queries.Where(q => !to.Queries.Contains(q)))
                    {
                        session.Store.Execute($"CREATE VIEW main.{SqliteSchema.Quote(removed.Name)} AS {removed.Sql.Trim().TrimEnd(';')}");
                    }

                    throw new BusinessException(T("Die Abfrage enthält einen Fehler: ", "The query contains an error: ") + exception.Message.Replace("SQLite Error 1: ", string.Empty, StringComparison.Ordinal), "Sql");
                }
            }
        }

        session.SetSchema(to);
    }
}
