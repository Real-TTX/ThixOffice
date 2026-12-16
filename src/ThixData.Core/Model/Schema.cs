namespace ThixData.Core.Model;

/// <summary>
/// A field of a table: its name, type and Access's field properties. <see cref="Source"/> is what the file had (an Access column with its whole
/// property set): a field that keeps its source is written back with what ThixData does not show.
/// </summary>
public sealed record FieldSchema(string Name, FieldType Type)
{
    /// <summary>Feldgröße of a text in characters (Kurzer Text: 1–255).</summary>
    public int Size { get; init; } = 255;

    /// <summary>Genauigkeit of a Dezimal (1–28).</summary>
    public int Precision { get; init; } = 18;

    /// <summary>Dezimalstellen of a Dezimal's value (Skalierung).</summary>
    public int Scale { get; init; }

    /// <summary>AutoWert: the database numbers new rows (a Long counts up, a Replikations-ID is a new GUID).</summary>
    public bool IsAutoNumber { get; init; }

    /// <summary>Eingabe erforderlich.</summary>
    public bool Required { get; init; }

    /// <summary>Leere Zeichenfolge zulassen (texts).</summary>
    public bool AllowZeroLength { get; init; } = true;

    /// <summary>Standardwert as the database's expression (Access: <c>0</c>, <c>"Neu"</c>, <c>Datum()</c>), or null.</summary>
    public string? DefaultValue { get; init; }

    /// <summary>Beschreibung (the status bar shows it while the field has the focus).</summary>
    public string? Description { get; init; }

    /// <summary>Beschriftung: the column's heading in the datasheet instead of the name.</summary>
    public string? Caption { get; init; }

    /// <summary>Format ("Standardzahl", "Euro", "Kurzes Datum" …).</summary>
    public string? Format { get; init; }

    public string? InputMask { get; init; }

    /// <summary>Gültigkeitsregel (an Access expression), or null.</summary>
    public string? ValidationRule { get; init; }

    /// <summary>Gültigkeitsmeldung.</summary>
    public string? ValidationText { get; init; }

    /// <summary>Dezimalstellenanzeige (null: Automatisch).</summary>
    public int? DecimalPlaces { get; init; }

    /// <summary>The expression of a calculated field (Berechnet), or null.</summary>
    public string? Expression { get; init; }

    /// <summary>What the file had for this field (opaque to the app; the Access writer reads it).</summary>
    public object? Source { get; init; }

    /// <summary>The heading of the column: the Beschriftung, else the name.</summary>
    public string Heading => string.IsNullOrWhiteSpace(Caption) ? Name : Caption!;

    /// <summary>True for a field the datasheet does not change (AutoWert, calculated, bytes, attachments).</summary>
    public bool IsReadOnly => IsAutoNumber || Expression is not null || FieldTypes.IsReadOnlyInDatasheet(Type);
}

/// <summary>A field of an index, ascending or descending.</summary>
public sealed record IndexColumn(string Field, bool Descending = false);

/// <summary>An index of a table (the primary key is one with <see cref="IsPrimary"/>).</summary>
public sealed record IndexSchema(string Name, IReadOnlyList<IndexColumn> Columns, bool IsUnique, bool IsPrimary = false, bool IgnoreNulls = false)
{
    /// <summary>What the file had for this index (opaque).</summary>
    public object? Source { get; init; }

    /// <summary>True for an index the file keeps for a relationship (Access makes those itself).</summary>
    public bool IsForeignKey { get; init; }
}

/// <summary>
/// A table: its fields in order, the primary key, the indexes and the description. <see cref="Source"/> is the file's table (Access: its
/// definition page and properties), <see cref="SourceSql"/> the CREATE statement of a SQLite table.
/// </summary>
public sealed record TableSchema(string Name, IReadOnlyList<FieldSchema> Fields)
{
    public IReadOnlyList<IndexSchema> Indexes { get; init; } = [];

    public string? Description { get; init; }

    /// <summary>What the file had for this table (opaque).</summary>
    public object? Source { get; init; }

    /// <summary>The CREATE TABLE of a table of a SQLite file, as the file has it.</summary>
    public string? SourceSql { get; init; }

    /// <summary>True for a table the datasheet cannot change (a SQLite table without rowid, a linked table).</summary>
    public bool IsReadOnly { get; init; }

    /// <summary>The primary key, or null.</summary>
    public IndexSchema? PrimaryKey => Indexes.FirstOrDefault(index => index.IsPrimary);

    /// <summary>The fields of the primary key (empty without one).</summary>
    public IReadOnlyList<string> PrimaryKeyFields => PrimaryKey?.Columns.Select(column => column.Field).ToList() ?? [];

    /// <summary>The field called <paramref name="name"/> (Access compares names without case), or null.</summary>
    public FieldSchema? Field(string name) => Fields.FirstOrDefault(field => string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The index of a field in <see cref="Fields"/>, -1 when it has none.</summary>
    public int IndexOf(string name)
    {
        for (var index = 0; index < Fields.Count; index++)
        {
            if (string.Equals(Fields[index].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Access's "Indiziert" of one field: the single-field index on it.</summary>
    public FieldIndexing IndexingOf(string field)
    {
        var index = Indexes.FirstOrDefault(index => index.Columns.Count == 1 && string.Equals(index.Columns[0].Field, field, StringComparison.OrdinalIgnoreCase)
            && !index.IsForeignKey);
        return index is null ? FieldIndexing.None : index.IsUnique ? FieldIndexing.Unique : FieldIndexing.Duplicates;
    }
}

/// <summary>How a relationship joins in queries (Access's Verknüpfungseigenschaften).</summary>
public enum RelationshipJoin
{
    Inner,
    LeftOuter,
    RightOuter,
}

/// <summary>
/// A relationship between two tables: the primary table's fields (the "1" side) and the related table's (the "n" side), with referential
/// integrity and its cascades.
/// </summary>
public sealed record RelationshipSchema(
    string Name,
    string PrimaryTable,
    IReadOnlyList<string> PrimaryFields,
    string ForeignTable,
    IReadOnlyList<string> ForeignFields,
    bool EnforceIntegrity,
    bool CascadeUpdates = false,
    bool CascadeDeletes = false,
    RelationshipJoin Join = RelationshipJoin.Inner)
{
    /// <summary>True when the "1" side is unique (1:n), false for a relationship without a unique key (unbestimmt).</summary>
    public bool IsOneToMany { get; init; } = true;
}

/// <summary>What a query does.</summary>
public enum QueryKind
{
    Select,
    Crosstab,
    MakeTable,
    Append,
    Update,
    Delete,
    Union,
    PassThrough,
    DataDefinition,
}

/// <summary>A saved query: its SQL in the database's dialect (Access SQL for an Access file, SQLite's for a SQLite view).</summary>
public sealed record QuerySchema(string Name, string Sql, QueryKind Kind = QueryKind.Select)
{
    public string? Description { get; init; }

    /// <summary>What the file had for this query (opaque).</summary>
    public object? Source { get; init; }

    /// <summary>True for a query that changes data (Aktionsabfrage): it runs only on request.</summary>
    public bool IsAction => Kind is QueryKind.MakeTable or QueryKind.Append or QueryKind.Update or QueryKind.Delete or QueryKind.DataDefinition;
}

/// <summary>The other objects of an Access file (listed, kept, not opened here).</summary>
public enum DatabaseObjectKind
{
    Form,
    Report,
    Macro,
    Module,
    LinkedTable,
}

/// <summary>An object of the file ThixData lists but does not open.</summary>
public sealed record DatabaseObject(string Name, DatabaseObjectKind Kind)
{
    /// <summary>The name of the kind (Formular, Bericht …) in the language in force.</summary>
    public string KindName => Kind switch
    {
        DatabaseObjectKind.Form => T("Formular", "Form"),
        DatabaseObjectKind.Report => T("Bericht", "Report"),
        DatabaseObjectKind.Macro => T("Makro", "Macro"),
        DatabaseObjectKind.Module => T("Modul", "Module"),
        _ => T("Verknüpfte Tabelle", "Linked Table"),
    };
}

/// <summary>The file format of a database.</summary>
public enum DatabaseFormat
{
    /// <summary>A SQLite file.</summary>
    Sqlite,

    /// <summary>Access 2007 or later (.accdb).</summary>
    Accdb,

    /// <summary>Access 2000–2003 (.mdb, Jet 4).</summary>
    Mdb,

    /// <summary>Access 97 (.mdb, Jet 3): read, saved as Access 2000.</summary>
    Mdb97,
}

/// <summary>Everything a database has besides its rows.</summary>
public sealed record DatabaseSchema(DatabaseFormat Format, IReadOnlyList<TableSchema> Tables)
{
    public IReadOnlyList<QuerySchema> Queries { get; init; } = [];

    public IReadOnlyList<RelationshipSchema> Relationships { get; init; } = [];

    /// <summary>Forms, reports, macros, modules, linked tables (kept, listed).</summary>
    public IReadOnlyList<DatabaseObject> Objects { get; init; } = [];

    /// <summary>True when queries are Access SQL (an Access file), false for SQLite's own SQL.</summary>
    public bool UsesAccessSql => Format != DatabaseFormat.Sqlite;

    public TableSchema? Table(string name) => Tables.FirstOrDefault(table => string.Equals(table.Name, name, StringComparison.OrdinalIgnoreCase));

    public QuerySchema? Query(string name) => Queries.FirstOrDefault(query => string.Equals(query.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when a table or a query has the name (Access keeps them in one name space).</summary>
    public bool HasObjectNamed(string name) => Table(name) is not null || Query(name) is not null;
}
