using System.Buffers.Binary;

namespace ThixData.Access;

/// <summary>A table of an Access file: its columns (in Access's display order), indexes, rows and properties.</summary>
public sealed class AccessTable
{
    internal AccessTable(AccessDatabase database, string name, int objectId, int flags, TableDefinition definition, AccessPropertyMap properties, IReadOnlyList<AccessPropertyMap> columnProperties)
    {
        Database = database;
        Name = name;
        ObjectId = objectId;
        ObjectFlags = flags;
        Definition = definition;
        Properties = properties;
        Columns = definition.Columns.OrderBy(c => c.DisplayIndex).ToList();
        foreach (var column in Columns)
        {
            column.Properties = columnProperties.FirstOrDefault(map => string.Equals(map.Name, column.Name, StringComparison.OrdinalIgnoreCase)) ?? new AccessPropertyMap(column.Name, 1);
        }

        Indexes = definition.LogicalIndexes.OrderBy(i => i.Number).Select(index =>
        {
            var real = definition.RealIndexes.FirstOrDefault(r => r.Number == index.RealIndex);
            var columns = real?.Columns.Select(c => (definition.Columns.FirstOrDefault(col => col.Number == c.Column)?.Name ?? "?", c.Descending)).ToList() ?? [];
            return new AccessIndex(index.Name, columns, index.IsPrimary, real?.IsUnique ?? false, real?.IgnoreNulls ?? false, real?.IsRequired ?? false, index.IsForeignKeyReference)
            {
                RealIndex = index.RealIndex,
            };
        }).ToList();
    }

    internal AccessDatabase Database { get; }

    internal TableDefinition Definition { get; }

    public string Name { get; }

    /// <summary>The table's id in MSysObjects (the page of its definition).</summary>
    public int ObjectId { get; }

    /// <summary>MSysObjects.Flags (hidden tables have 8).</summary>
    public int ObjectFlags { get; }

    public bool IsHidden => (ObjectFlags & 0x08) != 0;

    public IReadOnlyList<AccessColumn> Columns { get; }

    public IReadOnlyList<AccessIndex> Indexes { get; }

    /// <summary>The table's own properties (Description …).</summary>
    public AccessPropertyMap Properties { get; }

    public string? Description => Properties.Text("Description");

    /// <summary>How many rows the definition counts.</summary>
    public int RowCount => Definition.RowCount;

    /// <summary>The last AutoWert Access handed out (the next row gets one more).</summary>
    public int LastAutoNumber => Definition.LastAutoNumber;

    public AccessIndex? PrimaryKey => Indexes.FirstOrDefault(i => i.IsPrimaryKey);

    public AccessColumn? Column(string name) => Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The rows in the file's order, each as the values of <see cref="Columns"/>.</summary>
    public IEnumerable<object?[]> ReadRows() => Database.ReadRows(Definition, Columns);

    public override string ToString() => Name;
}

/// <summary>
/// An Access database read from its bytes (Jet 4 .mdb, ACE .accdb): the user tables, the relationships, the saved queries as SQL and the other
/// objects (forms, reports, macros, modules, linked tables). Reading is all in memory; <see cref="AccessEditor"/> writes changes.
/// <code>
/// var database = AccessDatabase.Open(bytes);
/// foreach (var table in database.Tables) foreach (var row in table.ReadRows()) …
/// </code>
/// </summary>
public sealed class AccessDatabase
{
    /// <summary>The page of MSysObjects' definition.</summary>
    internal const int CatalogPage = 2;

    internal const int TableObject = 1;
    internal const int QueryObject = 5;
    internal const int LinkedAccessTable = 6;
    internal const int LinkedOdbcTable = 4;
    internal const short FormObject = -32768;
    internal const short ReportObject = -32764;
    internal const short MacroObject = -32766;
    internal const short ModuleObject = -32761;
    internal const int SystemFlags = unchecked((int)0x80000002);

    private AccessDatabase(AccessFile file)
    {
        File = file;
        Catalog = TableDefinition.Read(file, CatalogPage);
        CatalogRows = ReadRows(Catalog, Catalog.Columns.ToList()).Select(values => Catalog.Columns.Select((c, i) => (c.Name, values[i])).ToDictionary(p => p.Name, p => p.Item2, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    internal AccessFile File { get; }

    internal TableDefinition Catalog { get; }

    /// <summary>The rows of MSysObjects by column name.</summary>
    internal List<Dictionary<string, object?>> CatalogRows { get; }

    public AccessFormat Format => File.Format;

    /// <summary>The text sort order (1033: Allgemein).</summary>
    public int SortOrder => File.SortOrder;

    public IReadOnlyList<AccessTable> Tables { get; private set; } = [];

    public IReadOnlyList<AccessRelationship> Relationships { get; private set; } = [];

    public IReadOnlyList<AccessQuery> Queries { get; private set; } = [];

    public IReadOnlyList<AccessObject> Objects { get; private set; } = [];

    /// <summary>The database's own properties (MSysObjects row "MSysDb").</summary>
    public AccessPropertyMap Properties { get; private set; } = new(string.Empty, 0);

    /// <summary>Opens the bytes of an Access file. A database with a password needs it (a wrong or missing one throws).</summary>
    public static AccessDatabase Open(byte[] bytes, string? password = null)
    {
        var file = new AccessFile(bytes);
        if (file.IsJet3)
        {
            throw new InvalidDataException(T("Access-97-Datenbanken (Jet 3) öffnet ThixData noch nicht. Speichern Sie sie in Access als Access-2000-Datenbank oder neuer.", "ThixData doesn’t open Access 97 databases (Jet 3) yet. Save them in Access as an Access 2000 database or newer."));
        }

        if (file.PageType(CatalogPage) != 0x02)
        {
            throw new InvalidDataException(T("Diese Access-Datenbank ist mit einem Kennwort verschlüsselt. Verschlüsselte .accdb-Dateien öffnet ThixData noch nicht – entfernen Sie das Kennwort in Access (Datei › Informationen › Datenbank entschlüsseln).", "This Access database is encrypted with a password. ThixData doesn’t open encrypted .accdb files yet – remove the password in Access (File › Info › Decrypt Database)."));
        }

        if (file.Password() is { } stored && !file.IsAce && !string.Equals(stored, password, StringComparison.Ordinal))
        {
            throw password is null ? new AccessPasswordException(missing: true) : new AccessPasswordException(missing: false);
        }

        var database = new AccessDatabase(file);
        database.Load();
        return database;
    }

    private static int Int(object? value) => value switch
    {
        int i => i,
        short s => s,
        byte b => b,
        long l => (int)l,
        _ => 0,
    };

    private void Load()
    {
        var jet3 = File.IsJet3;
        var tables = new List<AccessTable>();
        var queries = new List<(int Id, string Name, bool Hidden)>();
        var objects = new List<AccessObject>();
        foreach (var row in CatalogRows)
        {
            var name = row.GetValueOrDefault("Name") as string ?? string.Empty;
            var type = Int(row.GetValueOrDefault("Type"));
            var flags = Int(row.GetValueOrDefault("Flags"));
            var id = Int(row.GetValueOrDefault("Id"));
            switch (type)
            {
                case TableObject when name.Equals("MSysDb", StringComparison.OrdinalIgnoreCase):
                    break;
                case TableObject when (flags & SystemFlags) != 0 || name.StartsWith("MSys", StringComparison.OrdinalIgnoreCase) || IsComplexValueTable(name):
                    break;
                case TableObject:
                    var maps = AccessProperties.Read(row.GetValueOrDefault("LvProp") as byte[], jet3);
                    var definition = TableDefinition.Read(File, id & 0x00FFFFFF);
                    var own = maps.FirstOrDefault(m => m.BlockType == 0) ?? new AccessPropertyMap(string.Empty, 0);
                    tables.Add(new AccessTable(this, name, id, flags, definition, own, maps.Where(m => m.BlockType == 1).ToList()));
                    break;
                case QueryObject:
                    queries.Add((id, name, (flags & 0x08) != 0 || name.StartsWith('~')));
                    break;
                case LinkedAccessTable or LinkedOdbcTable:
                    objects.Add(new AccessObject(name, AccessObjectKind.LinkedTable));
                    break;
                case FormObject:
                    objects.Add(new AccessObject(name, AccessObjectKind.Form));
                    break;
                case ReportObject:
                    objects.Add(new AccessObject(name, AccessObjectKind.Report));
                    break;
                case MacroObject:
                    objects.Add(new AccessObject(name, AccessObjectKind.Macro));
                    break;
                case ModuleObject:
                    objects.Add(new AccessObject(name, AccessObjectKind.Module));
                    break;
            }
        }

        if (CatalogRows.FirstOrDefault(r => string.Equals(r.GetValueOrDefault("Name") as string, "MSysDb", StringComparison.OrdinalIgnoreCase)) is { } db)
        {
            Properties = AccessProperties.Read(db.GetValueOrDefault("LvProp") as byte[], jet3).FirstOrDefault(m => m.BlockType == 0) ?? Properties;
        }

        Tables = tables.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Objects = objects.OrderBy(o => o.Kind).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Relationships = ReadRelationships();
        Queries = AccessQueries.Read(this, queries);
    }

    /// <summary>The hidden tables of attachments and multi-valued fields: f_&lt;32 hex digits&gt;_&lt;column&gt;.</summary>
    internal static bool IsComplexValueTable(string name) =>
        name.Length > 35 && name.StartsWith("f_", StringComparison.Ordinal) && name[34] == '_' && name[2..34].All(Uri.IsHexDigit);

    /// <summary>A system table by name (MSysRelationships, MSysQueries …), or null.</summary>
    internal (TableDefinition Definition, List<Dictionary<string, object?>> Rows)? SystemTable(string name)
    {
        var row = CatalogRows.FirstOrDefault(r => Int(r.GetValueOrDefault("Type")) == TableObject && string.Equals(r.GetValueOrDefault("Name") as string, name, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return null;
        }

        var definition = TableDefinition.Read(File, Int(row.GetValueOrDefault("Id")) & 0x00FFFFFF);
        var columns = definition.Columns.ToList();
        var rows = ReadRows(definition, columns).Select(values => columns.Select((c, i) => (c.Name, values[i])).ToDictionary(p => p.Name, p => p.Item2, StringComparer.OrdinalIgnoreCase)).ToList();
        return (definition, rows);
    }

    private List<AccessRelationship> ReadRelationships()
    {
        if (SystemTable("MSysRelationships") is not { } relationships)
        {
            return [];
        }

        var result = new List<AccessRelationship>();
        foreach (var group in relationships.Rows.GroupBy(r => r.GetValueOrDefault("szRelationship") as string ?? string.Empty))
        {
            var rows = group.OrderBy(r => Int(r.GetValueOrDefault("icolumn"))).ToList();
            var flags = Int(rows[0].GetValueOrDefault("grbit"));
            result.Add(new AccessRelationship(
                group.Key,
                rows[0].GetValueOrDefault("szReferencedObject") as string ?? string.Empty,
                rows.Select(r => r.GetValueOrDefault("szReferencedColumn") as string ?? string.Empty).ToList(),
                rows[0].GetValueOrDefault("szObject") as string ?? string.Empty,
                rows.Select(r => r.GetValueOrDefault("szColumn") as string ?? string.Empty).ToList(),
                EnforceIntegrity: (flags & 0x02) == 0,
                CascadeUpdates: (flags & 0x100) != 0,
                CascadeDeletes: (flags & 0x1000) != 0,
                IsOneToOne: (flags & 0x01) != 0,
                JoinType: (flags & 0x01000000) != 0 ? 2 : (flags & 0x02000000) != 0 ? 3 : 1));
        }

        return result.Where(r => Tables.Any(t => string.Equals(t.Name, r.PrimaryTable, StringComparison.OrdinalIgnoreCase)) && Tables.Any(t => string.Equals(t.Name, r.ForeignTable, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>The data pages of a table (its usage map, only pages that are data pages of this table), ascending.</summary>
    internal List<int> DataPages(TableDefinition definition)
    {
        var pages = UsageMap.Pages(File, definition.UsedPages);
        var result = new List<int>();
        foreach (var page in pages)
        {
            var bytes = File.Page(page);
            if (bytes[0] == 0x01 && BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]) == definition.Page)
            {
                result.Add(page);
            }
        }

        result.Sort();
        return result;
    }

    /// <summary>The rows of a table in the file's order (rows that moved to another page are read there, once).</summary>
    internal IEnumerable<object?[]> ReadRows(TableDefinition definition, IReadOnlyList<AccessColumn> columns)
    {
        var pages = DataPages(definition);
        var moved = new HashSet<uint>();
        foreach (var page in pages)
        {
            var count = File.RowCount(page);
            for (var row = 0; row < count; row++)
            {
                var (start, end, flags) = File.RowBounds(page, row);
                if ((flags & AccessFile.DeletedRowFlag) == 0 && (flags & AccessFile.OverflowRowFlag) != 0 && end - start == 4)
                {
                    moved.Add(BinaryPrimitives.ReadUInt32LittleEndian(File.Page(page)[start..]));
                }
            }
        }

        foreach (var page in pages)
        {
            var count = File.RowCount(page);
            for (var row = 0; row < count; row++)
            {
                if (File.IsDeleted(page, row) || moved.Contains(AccessFile.MakePointer(page, row)))
                {
                    continue;
                }

                var bytes = File.Row(page, row);
                if (bytes.Length == 0)
                {
                    continue;
                }

                yield return RowCodec.Decode(File, bytes, columns);
            }
        }
    }
}

/// <summary>The database has a password (Jet 4 "Datenbankkennwort"): <see cref="IsMissing"/> when none was given, else a wrong one.</summary>
public sealed class AccessPasswordException(bool missing)
    : Exception(missing ? T("Die Access-Datenbank ist durch ein Kennwort geschützt.", "The Access database is protected by a password.") : T("Das Kennwort der Access-Datenbank ist falsch.", "The password of the Access database is wrong."))
{
    public bool IsMissing { get; } = missing;
}
