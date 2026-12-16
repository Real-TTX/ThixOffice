using System.Globalization;
using ThixData.Core.Model;
using ThixData.Core.Store;

namespace ThixData.Core.Editing;

/// <summary>One undoable step of the session.</summary>
internal abstract class SessionStep(string label)
{
    public string Label { get; } = label;

    /// <summary>The tables (current names after the step) whose rows or design the step changes.</summary>
    public virtual IReadOnlyList<string> Tables => [];

    public virtual bool ChangesSchema => false;

    public virtual bool ChangesRelationships => false;

    public virtual bool ChangesQueries => false;

    public abstract void Undo(DataSession session);

    public abstract void Redo(DataSession session);

    /// <summary>The step leaves the history: what it kept aside (snapshot tables) goes.</summary>
    public virtual void Discard(DataSession session)
    {
    }
}

/// <summary>A cell changed (stored values before and after).</summary>
internal sealed class CellStep(string table, long rowId, string field, object? before, object? after) : SessionStep(T("Wert ändern", "Change Value"))
{
    public override IReadOnlyList<string> Tables => [table];

    public override void Undo(DataSession session) => Set(session, before);

    public override void Redo(DataSession session) => Set(session, after);

    private void Set(DataSession session, object? value) =>
        session.Translate(() => session.Store.Execute($"UPDATE main.{SqliteSchema.Quote(table)} SET {SqliteSchema.Quote(field)} = $1 WHERE rowid = $2", value, rowId));
}

/// <summary>Rows added or deleted (their stored values, by rowid).</summary>
internal sealed class RowsStep(string label, string table, IReadOnlyList<string> columns, IReadOnlyList<(long RowId, object?[] Values)> rows, bool Inserted)
    : SessionStep(label)
{
    public override IReadOnlyList<string> Tables => [table];

    public override void Undo(DataSession session)
    {
        if (Inserted)
        {
            Delete(session);
        }
        else
        {
            Insert(session);
        }
    }

    public override void Redo(DataSession session)
    {
        if (Inserted)
        {
            Insert(session);
        }
        else
        {
            Delete(session);
        }
    }

    private void Insert(DataSession session) => session.Store.InTransaction(_ =>
    {
        var sql = $"INSERT INTO main.{SqliteSchema.Quote(table)} (rowid, {string.Join(", ", columns.Select(SqliteSchema.Quote))}) VALUES ($1, "
                  + string.Join(", ", columns.Select((_, index) => "$" + (index + 2).ToString(CultureInfo.InvariantCulture))) + ")";
        foreach (var (rowId, values) in rows)
        {
            session.Translate(() => session.Store.Execute(sql, [rowId, .. values]));
        }
    });

    private void Delete(DataSession session) => session.Store.InTransaction(_ =>
    {
        foreach (var chunk in rows.Chunk(500))
        {
            var list = string.Join(",", chunk.Select(row => row.RowId.ToString(CultureInfo.InvariantCulture)));
            session.Translate(() => session.Store.Execute($"DELETE FROM main.{SqliteSchema.Quote(table)} WHERE rowid IN ({list})"));
        }
    });
}

/// <summary>
/// A copy of tables as they were (rows by rowid, the CREATE statements of the table, its indexes and triggers, the AUTOINCREMENT counter) kept in the
/// working copy's temporary database.
/// </summary>
internal sealed record TableSnapshot(string Table, string Copy, string CreateSql, IReadOnlyList<string> Columns, IReadOnlyList<string> Extras, long? Sequence);

/// <summary>
/// A step that changes the design (or many rows through relationships or an action query): the affected tables are copied before and after, with
/// the schema; undo/redo put the copies back.
/// </summary>
internal sealed class SnapshotStep(string label, DatabaseSchema before, DatabaseSchema after, IReadOnlyList<TableSnapshot> beforeTables,
    IReadOnlyList<TableSnapshot> afterTables, IReadOnlyList<string> touched, bool changesSchema, bool changesRelationships, bool changesQueries) : SessionStep(label)
{
    public override IReadOnlyList<string> Tables => [.. afterTables.Select(t => t.Table), .. touched];

    public override bool ChangesSchema => changesSchema;

    public override bool ChangesRelationships => changesRelationships;

    public override bool ChangesQueries => changesQueries;

    public override void Undo(DataSession session) => session.Restore(before, beforeTables, afterTables.Select(t => t.Table).Concat(touched));

    public override void Redo(DataSession session) => session.Restore(after, afterTables, beforeTables.Select(t => t.Table).Concat(touched));

    public override void Discard(DataSession session)
    {
        foreach (var snapshot in beforeTables.Concat(afterTables))
        {
            session.DropSnapshot(snapshot);
        }
    }
}

/// <summary>A change of the schema alone (a query saved or deleted, a table renamed): the schemas before and after and how to apply them.</summary>
internal sealed class SchemaStep(string label, DatabaseSchema before, DatabaseSchema after, Action<DataSession, DatabaseSchema, DatabaseSchema> apply,
    IReadOnlyList<string> tables, bool changesQueries, bool changesRelationships = false) : SessionStep(label)
{
    public override IReadOnlyList<string> Tables => tables;

    public override bool ChangesSchema => true;

    public override bool ChangesQueries => changesQueries;

    public override bool ChangesRelationships => changesRelationships;

    public override void Undo(DataSession session) => apply(session, after, before);

    public override void Redo(DataSession session) => apply(session, before, after);
}
