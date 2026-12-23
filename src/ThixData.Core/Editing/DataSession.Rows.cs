using System.Globalization;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Models;

namespace ThixData.Core.Editing;

/// <summary>A row another editor changed or made: the values by field name (a changed row names only what changed).</summary>
/// <param name="RowId">The row in the working copy, or null for a new one.</param>
public sealed record RowWrite(long? RowId, IReadOnlyDictionary<string, object?> Values);

/// <summary>What another editor did to the rows of a table.</summary>
public sealed record TableRowChanges(string Table, IReadOnlyCollection<long> Deleted, IReadOnlyList<RowWrite> Written);

public sealed partial class DataSession
{
    /// <summary>
    /// Takes the rows another editor worked out (MatOffice's Base in the browser): all tables in one transaction, the values as given – also those of an
    /// AutoWert – and without cascades or default values, which that editor has applied already. Access's rules are checked for every value written, the
    /// keys and the integrity of the relationships at the end; a violation leaves everything as it was. Not undoable: the undo list starts anew.
    /// Returns the rowids of the written rows, per table in the order of <see cref="TableRowChanges.Written"/>.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<long>> ApplyRows(IReadOnlyList<TableRowChanges> changes)
    {
        var result = new List<IReadOnlyList<long>>();
        Store.Execute("PRAGMA foreign_keys = OFF");
        try
        {
            Store.InTransaction(_ =>
            {
                foreach (var change in changes)
                {
                    result.Add(ApplyRows(change));
                }

                if (Store.Rows("PRAGMA main.foreign_key_check") is [var orphan, ..])
                {
                    throw new BusinessException(T($"Die Tabelle „{orphan[0]}“ hat Datensätze ohne den zugehörigen Datensatz in „{orphan[2]}“.",
                        $"The table “{orphan[0]}” has records without the related record in “{orphan[2]}”."));
                }
            });
        }
        finally
        {
            Store.Execute("PRAGMA foreign_keys = ON");
        }

        ClearUndo();
        foreach (var change in changes.Where(c => c.Deleted.Count + c.Written.Count > 0))
        {
            _changedTables.Add(TableOf(change.Table).Name);
        }

        Version++;
        return result;
    }

    private List<long> ApplyRows(TableRowChanges change)
    {
        var schema = TableOf(change.Table);
        RefuseReadOnly(schema);
        var columns = StoredColumns(schema);
        var fields = columns.Select(c => schema.Field(c)!).ToList();
        var table = SqliteSchema.Quote(schema.Name);

        // the changed rows go and come back whole, so that values which swap places never meet
        var rows = new List<object?[]>(change.Written.Count);
        foreach (var write in change.Written)
        {
            object?[]? old = null;
            if (write.RowId is { } id)
            {
                old = Store.Rows($"SELECT {StoredColumnList(schema)} FROM main.{table} WHERE rowid = $1", id) is [var found, ..]
                    ? found
                    : throw new BusinessException(T($"Ein geänderter Datensatz ist in „{schema.Name}“ nicht mehr da.", $"A changed record is no longer in “{schema.Name}”."));
            }

            var row = new object?[columns.Count];
            for (var index = 0; index < row.Length; index++)
            {
                var field = fields[index];
                if (write.Values.TryGetValue(field.Name, out var value))
                {
                    CheckValue(schema, field, value);
                    row[index] = Stored(field, value);
                }
                else if (old is not null)
                {
                    row[index] = old[index];
                }
                else
                {
                    value = field.Type == FieldType.YesNo ? false : null;
                    if (!field.IsAutoNumber)
                    {
                        CheckValue(schema, field, value);
                    }

                    row[index] = field is { IsAutoNumber: true, Type: FieldType.ReplicationId } ? Stored(field, Guid.NewGuid()) : Stored(field, value);
                }
            }

            rows.Add(row);
        }

        DeleteByIds(schema, [.. change.Deleted, .. change.Written.Select(w => w.RowId).OfType<long>()]);

        // where the AutoWert is the rowid, SQLite takes it from that column
        var ownRowId = SqliteSchema.AutoNumberIsRowId(schema);
        var names = (ownRowId ? columns : ["rowid", .. columns]).Select(c => c == "rowid" ? c : SqliteSchema.Quote(c)).ToList();
        var sql = $"INSERT INTO main.{table} ({string.Join(", ", names)}) VALUES ({string.Join(", ", names.Select((_, i) => "$" + (i + 1).ToString(CultureInfo.InvariantCulture)))})";
        var next = Convert.ToInt64(Store.Scalar($"SELECT COALESCE(MAX(rowid), 0) FROM main.{table}") ?? 0L, CultureInfo.InvariantCulture);
        next = Math.Max(next, change.Written.Max(w => w.RowId) ?? 0) + 1;
        var ids = new List<long>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var id = change.Written[index].RowId ?? next++;
            Translate(() => Store.Execute(sql, ownRowId ? rows[index] : [id, .. rows[index]]));
            ids.Add(ownRowId ? Convert.ToInt64(Store.Scalar("SELECT last_insert_rowid()"), CultureInfo.InvariantCulture) : id);
        }

        return ids;
    }
}
