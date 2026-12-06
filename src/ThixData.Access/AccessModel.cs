namespace ThixData.Access;

/// <summary>The column types of Jet and ACE (the byte of the column definition).</summary>
public enum AccessType : byte
{
    Boolean = 0x01,
    Byte = 0x02,
    Integer = 0x03,
    Long = 0x04,
    Money = 0x05,
    Single = 0x06,
    Double = 0x07,
    DateTime = 0x08,
    Binary = 0x09,
    Text = 0x0A,
    Ole = 0x0B,
    Memo = 0x0C,
    Guid = 0x0F,
    Numeric = 0x10,
    Complex = 0x12,
    BigInt = 0x13,
    ExtendedDateTime = 0x14,
}

/// <summary>The value of a complex column (Anlage, mehrwertiges Feld): the id its rows in the hidden table share.</summary>
public sealed record AccessComplexValue(int Id);

/// <summary>A column of an Access table with its definition and its properties (LvProp).</summary>
public sealed class AccessColumn
{
    internal AccessColumn(string name, byte[] definition)
    {
        Name = name;
        Definition = definition;
    }

    public string Name { get; internal set; }

    /// <summary>The 25 bytes of the column definition as read (Jet 4/ACE layout).</summary>
    internal byte[] Definition { get; }

    public byte RawType => Definition[0];

    public AccessType Type => (AccessType)Definition[0];

    /// <summary>True for a type ThixData knows.</summary>
    public bool IsKnownType => Enum.IsDefined(Type);

    /// <summary>The column number (the bit of the null mask; deleted columns keep their numbers).</summary>
    public int Number => BitConverter.ToUInt16(Definition, 5);

    /// <summary>The index of a variable column in the row's offset table.</summary>
    public int VariableIndex => BitConverter.ToUInt16(Definition, 7);

    /// <summary>The order Access shows the columns in.</summary>
    public int DisplayIndex => BitConverter.ToUInt16(Definition, 9);

    public byte Precision => Definition[11];

    public byte Scale => Definition[12];

    /// <summary>The sort order of a text column (1033 = Allgemein).</summary>
    public int SortOrder => BitConverter.ToUInt16(Definition, 11);

    /// <summary>The id of a complex column's definition (MSysComplexColumns).</summary>
    public int ComplexId => BitConverter.ToInt32(Definition, 11);

    public byte Flags => Definition[15];

    public byte ExtendedFlags => Definition[16];

    /// <summary>Where a fixed column's bytes start in the row (after the column count).</summary>
    public int FixedOffset => BitConverter.ToUInt16(Definition, 21);

    /// <summary>The length of a fixed column, the maximal length (bytes) of a text.</summary>
    public int Length => BitConverter.ToUInt16(Definition, 23);

    public bool IsFixed => (Flags & 0x01) != 0;

    public bool IsAutoNumber => (Flags & 0x04) != 0 || IsGuidAutoNumber;

    public bool IsGuidAutoNumber => (Flags & 0x40) != 0;

    public bool IsHyperlink => (Flags & 0x80) != 0;

    public bool IsCompressedUnicode => (ExtendedFlags & 0x01) != 0;

    public bool IsCalculated => (ExtendedFlags & 0xC0) != 0;

    /// <summary>The length of a text in characters (Feldgröße).</summary>
    public int TextLength => Type == AccessType.Text ? Length / 2 : Length;

    /// <summary>The properties of the column (Description, Caption, Format, DefaultValue, ValidationRule …).</summary>
    public AccessPropertyMap Properties { get; internal set; } = new(string.Empty, 1);

    public string? Description => Properties.Text("Description");

    public string? Caption => Properties.Text("Caption");

    public string? Format => Properties.Text("Format");

    public string? DefaultValue => Properties.Text("DefaultValue");

    public string? ValidationRule => Properties.Text("ValidationRule");

    public string? ValidationText => Properties.Text("ValidationText");

    public string? InputMask => Properties.Text("InputMask");

    /// <summary>Dezimalstellenanzeige (null: Automatisch).</summary>
    public int? DecimalPlaces => Properties.Number("DecimalPlaces") is { } places and < 255 ? (int)places : null;

    /// <summary>Eingabe erforderlich.</summary>
    public bool IsRequired => Properties.Bool("Required") ?? false;

    /// <summary>Leere Zeichenfolge (default: yes).</summary>
    public bool AllowZeroLength => Properties.Bool("AllowZeroLength") ?? true;

    /// <summary>The expression of a calculated column.</summary>
    public string? Expression => Properties.Text("Expression");

    public override string ToString() => $"{Name} ({Type})";
}

/// <summary>An index of an Access table (a logical index on a physical one).</summary>
public sealed class AccessIndex
{
    internal AccessIndex(string name, IReadOnlyList<(string Column, bool Descending)> columns, bool isPrimary, bool isUnique, bool ignoreNulls, bool isRequired, bool isForeignKey)
    {
        Name = name;
        Columns = columns;
        IsPrimaryKey = isPrimary;
        IsUnique = isUnique;
        IgnoreNulls = ignoreNulls;
        IsRequired = isRequired;
        IsForeignKey = isForeignKey;
    }

    public string Name { get; }

    public IReadOnlyList<(string Column, bool Descending)> Columns { get; }

    public bool IsPrimaryKey { get; }

    public bool IsUnique { get; }

    public bool IgnoreNulls { get; }

    public bool IsRequired { get; }

    /// <summary>True for the index Access keeps for a relationship (the foreign side).</summary>
    public bool IsForeignKey { get; }

    /// <summary>The physical index it is (several logical indexes may share one).</summary>
    internal int RealIndex { get; init; }

    public override string ToString() => $"{Name} ({string.Join(", ", Columns.Select(c => c.Column + (c.Descending ? " DESC" : string.Empty)))})";
}

/// <summary>A relationship of MSysRelationships.</summary>
public sealed record AccessRelationship(
    string Name,
    string PrimaryTable,
    IReadOnlyList<string> PrimaryColumns,
    string ForeignTable,
    IReadOnlyList<string> ForeignColumns,
    bool EnforceIntegrity,
    bool CascadeUpdates,
    bool CascadeDeletes,
    bool IsOneToOne,
    int JoinType);

/// <summary>What a saved query does (MSysQueries' type).</summary>
public enum AccessQueryType
{
    Select = 1,
    MakeTable = 2,
    Append = 3,
    Update = 4,
    Delete = 5,
    Crosstab = 6,
    DataDefinition = 7,
    PassThrough = 8,
    Union = 9,
    Unknown = 0,
}

/// <summary>A saved query: its name, type and SQL as Access's SQL view shows it.</summary>
public sealed record AccessQuery(string Name, AccessQueryType Type, string Sql, bool IsHidden)
{
    /// <summary>Its id in MSysObjects (and MSysQueries).</summary>
    public int ObjectId { get; init; }
}

/// <summary>
/// A saved query to write into an Access file (<see cref="AccessEditor.SetQueries"/>): its name and Access SQL; <see cref="SourceName"/> is the name
/// the file has for it (a renamed query keeps its object), null for a new one.
/// </summary>
public sealed record AccessQueryDefinition(string Name, string Sql)
{
    public string? SourceName { get; init; }
}

/// <summary>What else the file has: forms, reports, macros, modules, linked tables (listed, kept).</summary>
public enum AccessObjectKind
{
    Form,
    Report,
    Macro,
    Module,
    LinkedTable,
}

public sealed record AccessObject(string Name, AccessObjectKind Kind);
