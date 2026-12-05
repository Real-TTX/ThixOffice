namespace ThixData.Access;

/// <summary>A column to write: its name, type and properties; <see cref="Source"/> keeps what the file had (sort order, complex id, flags).</summary>
public sealed record AccessColumnDefinition(string Name, AccessType Type)
{
    /// <summary>A text's length in characters (Kurzer Text: 1–255); a Binary's in bytes.</summary>
    public int Length { get; init; } = 255;

    public int Precision { get; init; } = 18;

    public int Scale { get; init; }

    /// <summary>AutoWert (Long: counting; Guid: Replikations-ID).</summary>
    public bool IsAutoNumber { get; init; }

    public bool IsHyperlink { get; init; }

    /// <summary>The column's properties (Description, Caption, Format, DefaultValue, Required …) written into MSysObjects.LvProp.</summary>
    public AccessPropertyMap? Properties { get; init; }

    /// <summary>The column the file had (its definition is kept where the type stays).</summary>
    public AccessColumn? Source { get; init; }
}

/// <summary>An index to write (the primary key is one with <see cref="IsPrimaryKey"/>).</summary>
public sealed record AccessIndexDefinition(string Name, IReadOnlyList<(string Column, bool Descending)> Columns, bool IsPrimaryKey = false, bool IsUnique = false, bool IgnoreNulls = false);

/// <summary>A table to write: columns in order, indexes, its own properties, the last AutoWert handed out.</summary>
public sealed record AccessTableDefinition(string Name, IReadOnlyList<AccessColumnDefinition> Columns, IReadOnlyList<AccessIndexDefinition> Indexes)
{
    /// <summary>The table's own properties (Description …); null keeps those of the file.</summary>
    public AccessPropertyMap? Properties { get; init; }

    /// <summary>The last AutoWert handed out (the next row gets one more); null: the highest value of the rows.</summary>
    public int? LastAutoNumber { get; init; }

    /// <summary>The table of the file this one replaces (null: a new table); found by its definition page, so a renamed table keeps its identity.</summary>
    public AccessTable? Source { get; init; }
}
