using ThixData.Core.Model;

namespace ThixData.Core.Editing;

/// <summary>A row of a table: SQLite's rowid (the row's identity in the working copy) and the values of the fields in the table's order.</summary>
public sealed record DataRow(long RowId, object?[] Values);

/// <summary>A sort key of the datasheet (Aufsteigend / Absteigend).</summary>
public sealed record SortKey(string Field, bool Descending = false);

/// <summary>How a filter compares (Start › Sortieren und Filtern: Auswahl, Textfilter, Zahlenfilter).</summary>
public enum FilterOperator
{
    Equals,
    NotEquals,
    Contains,
    NotContains,
    StartsWith,
    EndsWith,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    IsNull,
    IsNotNull,

    /// <summary>One of <see cref="RowFilter.Values"/> (the check boxes of the column's filter menu).</summary>
    In,
}

/// <summary>One condition of the datasheet's filter on a field (CLR values).</summary>
public sealed record RowFilter(string Field, FilterOperator Operator, object? Value = null)
{
    /// <summary>The values of <see cref="FilterOperator.In"/> (null = the empty cells).</summary>
    public IReadOnlyList<object?> Values { get; init; } = [];
}

/// <summary>What the datasheet shows of a table: the order and the filters (all must hold).</summary>
public sealed record RowQuery
{
    public static RowQuery All { get; } = new();

    public IReadOnlyList<SortKey> Sort { get; init; } = [];

    public IReadOnlyList<RowFilter> Filters { get; init; } = [];

    /// <summary>False while the filter is switched off (Filter ein/aus keeps it).</summary>
    public bool FilterActive { get; init; } = true;

    public bool IsFiltered => FilterActive && Filters.Count > 0;
}

/// <summary>What changed in the session: rows of a table, or the schema (tables, fields, queries, relationships).</summary>
public sealed record DataChange(DataChangeKind Kind, string? Table = null);

public enum DataChangeKind
{
    Rows,
    Schema,
}
