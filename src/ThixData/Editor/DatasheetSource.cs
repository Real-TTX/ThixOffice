using ThixData.Core.Editing;
using ThixData.Core.Model;

namespace ThixData.Editor;

/// <summary>
/// What a datasheet shows: the fields (columns) and the rows by position. A table's rows come from the session page by page (by rowid, in the
/// query's order); a query's result is in memory and read-only.
/// </summary>
public abstract class DatasheetSource
{
    public abstract IReadOnlyList<FieldSchema> Fields { get; }

    /// <summary>The rows shown (without the new row).</summary>
    public abstract int Count { get; }

    /// <summary>True when cells can be changed.</summary>
    public virtual bool CanEdit => false;

    /// <summary>True when the datasheet has the new row ("*").</summary>
    public virtual bool CanAdd => false;

    public virtual bool CanDelete => false;

    /// <summary>The table the rows belong to (null for a query's result).</summary>
    public virtual string? TableName => null;

    /// <summary>The values of the row at <paramref name="index"/> (null while it cannot be read: gone).</summary>
    public abstract object?[]? Row(int index);

    /// <summary>The rowid of the row at <paramref name="index"/> (tables only).</summary>
    public virtual long RowId(int index) => index;

    public virtual void SetValue(int index, int column, object? value) => throw new InvalidOperationException("read-only");

    /// <summary>Adds a row with <paramref name="values"/> and returns its position.</summary>
    public virtual int Insert(IReadOnlyDictionary<string, object?> values) => throw new InvalidOperationException("read-only");

    public virtual void Delete(IReadOnlyList<int> indexes) => throw new InvalidOperationException("read-only");

    /// <summary>Reads the rows again (after undo, a filter, another sort); the position of <paramref name="keepRowId"/> is returned (-1: gone).</summary>
    public virtual int Reload(long? keepRowId = null) => -1;

    /// <summary>The order and the filters (tables).</summary>
    public virtual RowQuery Query { get; set; } = RowQuery.All;

    /// <summary>The distinct values of a column (the column's filter menu).</summary>
    public virtual IReadOnlyList<object?> DistinctValues(int column) =>
        Enumerable.Range(0, Count).Select(index => Row(index)?[column]).Distinct().Take(1000).ToList();

    /// <summary>The position of a rowid, or -1.</summary>
    public virtual int IndexOf(long rowId) => -1;
}

/// <summary>The rows of a table of the session, in the query's order (100,000 rows: their rowids in a list, the values read 200 at a time).</summary>
public sealed class TableDatasheetSource(DataSession session, string table) : DatasheetSource
{
    private const int PageSize = 200;
    private readonly Dictionary<long, object?[]> _cache = [];
    private List<long> _ids = [.. session.RowIds(table, RowQuery.All)];
    private TableSchema _schema = session.TableOf(table);
    private RowQuery _query = RowQuery.All;

    public string Table { get; private set; } = table;

    public TableSchema Schema => _schema;

    public override IReadOnlyList<FieldSchema> Fields => _schema.Fields;

    public override int Count => _ids.Count;

    public override bool CanEdit => !_schema.IsReadOnly;

    public override bool CanAdd => !_schema.IsReadOnly;

    public override bool CanDelete => !_schema.IsReadOnly;

    public override string TableName => Table;

    public override RowQuery Query
    {
        get => _query;
        set
        {
            _query = value;
            Reload();
        }
    }

    public override object?[]? Row(int index)
    {
        if (index < 0 || index >= _ids.Count)
        {
            return null;
        }

        var id = _ids[index];
        if (_cache.TryGetValue(id, out var values))
        {
            return values;
        }

        if (_cache.Count > 4000)
        {
            _cache.Clear();
        }

        var start = Math.Max(0, index - PageSize / 4);
        var page = _ids.Skip(start).Take(PageSize).Where(rowId => !_cache.ContainsKey(rowId)).ToList();
        foreach (var row in session.ReadRows(Table, page))
        {
            _cache[row.RowId] = row.Values;
        }

        return _cache.TryGetValue(id, out values) ? values : null;
    }

    public override long RowId(int index) => _ids[index];

    public override int IndexOf(long rowId) => _ids.IndexOf(rowId);

    public override void SetValue(int index, int column, object? value)
    {
        var id = _ids[index];
        session.SetValue(Table, id, _schema.Fields[column].Name, value);
        Refresh(id);
    }

    public override int Insert(IReadOnlyDictionary<string, object?> values)
    {
        var id = session.InsertRow(Table, values);
        _ids.Add(id); // like Access: a new row stays at the end until the rows are read again
        Refresh(id);
        return _ids.Count - 1;
    }

    public override void Delete(IReadOnlyList<int> indexes)
    {
        var ids = indexes.Where(index => index >= 0 && index < _ids.Count).Select(index => _ids[index]).ToList();
        session.DeleteRows(Table, ids);
        var gone = ids.ToHashSet();
        _ids.RemoveAll(gone.Contains);
        foreach (var id in ids)
        {
            _cache.Remove(id);
        }
    }

    public override int Reload(long? keepRowId = null)
    {
        _cache.Clear();
        if (session.Schema.Table(Table) is not { } schema)
        {
            _ids = [];
            return -1;
        }

        _schema = schema;
        var valid = _query with { Sort = _query.Sort.Where(key => schema.Field(key.Field) is not null).ToList(), Filters = _query.Filters.Where(filter => schema.Field(filter.Field) is not null).ToList() };
        _query = valid;
        _ids = [.. session.RowIds(Table, _query)];
        return keepRowId is { } id ? _ids.IndexOf(id) : -1;
    }

    /// <summary>The table was renamed (its tab follows).</summary>
    public void Rename(string newName)
    {
        Table = newName;
        _schema = session.TableOf(newName);
    }

    public override IReadOnlyList<object?> DistinctValues(int column) => session.DistinctValues(Table, _schema.Fields[column].Name);

    private void Refresh(long id)
    {
        _cache.Remove(id);
        if (session.ReadRow(Table, id) is { } row)
        {
            _cache[id] = row.Values;
        }
    }
}

/// <summary>A query's result (in memory, read-only).</summary>
public sealed class ResultDatasheetSource(QueryResult result) : DatasheetSource
{
    private readonly IReadOnlyList<FieldSchema> _fields = result.Columns.Select(column => column.Field).ToList();

    public QueryResult Result => result;

    public override IReadOnlyList<FieldSchema> Fields => _fields;

    public override int Count => result.Rows.Count;

    public override object?[]? Row(int index) => index >= 0 && index < result.Rows.Count ? result.Rows[index] : null;
}
