using System.Buffers.Binary;
using System.Text;

namespace ThixData.Access;

/// <summary>
/// Writes changes into an Access file: tables are written whole (new data pages, long values, every index built from the rows, new usage maps
/// and a new definition on the table's own definition page), new tables get a definition page, a catalog row (MSysObjects) and permissions
/// (MSysACEs), dropped tables lose theirs; relationships (<see cref="SetRelationships"/>) and saved queries (<see cref="SetQueries"/>) are written
/// where they changed. Everything else of the file – forms, reports, macros, modules, unchanged queries, other tables, properties – stays byte for
/// byte, except that writing a table drops the queries' compiled plans (Jet compiles them again). Pages a table no longer uses are marked free in the
/// global usage map (Access reuses them; "Komprimieren" removes them).
/// <code>
/// var editor = new AccessEditor(bytes);
/// editor.WriteTable(definition, rows);
/// var saved = editor.Commit();
/// </code>
/// </summary>
public sealed class AccessEditor
{
    internal const int MagicTableNumber = 1625;
    private const int MagicIndexNumber = 1923;
    private const byte UserTable = 0x4E;
    private const int FullAccessTableAcm = 983294;

    private readonly AccessDatabase _base;
    private readonly AccessFile _file;
    private readonly PageAllocator _pages;
    private readonly List<(AccessTableDefinition Definition, IEnumerable<object?[]> Rows)> _writes = [];
    private readonly HashSet<int> _drops = [];
    private IReadOnlyList<AccessRelationship>? _relationships;
    private IReadOnlyList<AccessQueryDefinition>? _queries;
    private bool _committed;

    public AccessEditor(byte[] file, string? password = null)
    {
        _base = AccessDatabase.Open(file, password);
        _file = new AccessFile(file.ToArray());
        _pages = new PageAllocator(_file);
    }

    /// <summary>The database as it was read (tables, relationships, queries).</summary>
    public AccessDatabase Database => _base;

    public AccessFormat Format => _file.Format;

    /// <summary>An empty Access database of the format (Jackcess's empty databases, made by Access).</summary>
    public static byte[] CreateEmpty(AccessFormat format)
    {
        var name = format switch
        {
            AccessFormat.Jet3 or AccessFormat.Jet4 => "empty2003.mdb",
            AccessFormat.Ace12 => "empty2007.accdb",
            AccessFormat.Ace14 => "empty2010.accdb",
            AccessFormat.Ace16 => "empty2016.accdb",
            _ => "empty2019.accdb",
        };
        using var stream = typeof(AccessEditor).Assembly.GetManifestResourceStream("ThixData.Access.Resources." + name)
                           ?? throw new InvalidOperationException("missing resource " + name);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Writes a table (a new one, or in place of <see cref="AccessTableDefinition.Source"/> / the table of that name) with its rows.</summary>
    public void WriteTable(AccessTableDefinition definition, IEnumerable<object?[]> rows) => _writes.Add((definition, rows));

    /// <summary>Removes a table of the file (its rows, indexes, catalog row, permissions and relationships).</summary>
    public void DropTable(string name)
    {
        var table = _base.Tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("no table " + name);
        _drops.Add(table.Definition.Page);
    }

    /// <summary>
    /// The relationships the file has after the commit (table names as written). Those the file had stay as they are; new ones get their rows in
    /// MSysRelationships, a catalog row and – with referential integrity – an index on both tables; missing ones are removed with all of it.
    /// </summary>
    public void SetRelationships(IReadOnlyList<AccessRelationship> relationships) => _relationships = relationships;

    /// <summary>
    /// The saved queries the file shows after the commit (hidden ones – those of forms and reports – stay as they are). A query whose SQL and name did
    /// not change keeps its rows byte for byte; a changed one gets new rows in MSysQueries (and Jet compiles it again), a new one a catalog row, rows and
    /// the permissions of its container; a missing one is removed with all of it. Every SQL must be one the writer takes (<see cref="QueryProblem"/>).
    /// </summary>
    public void SetQueries(IReadOnlyList<AccessQueryDefinition> queries) => _queries = queries;

    /// <summary>What keeps <paramref name="sql"/> from being written as a saved query of an Access file (German), or null.</summary>
    public static string? QueryProblem(string sql) => AccessQueryWriter.Problem(sql);

    // ------------------------------------------------------------------------------------------------------------ plans

    private sealed class PlannedRealIndex
    {
        public required List<(WriteColumn Column, bool Ascending)> Columns { get; init; }

        public byte Flags { get; set; }

        public int Number { get; set; }

        public int Root { get; set; }

        public List<int> IndexPages { get; set; } = [];

        public uint UsageMap { get; set; }

        /// <summary>The entries written (rows without a value are left out of an index that ignores nulls).</summary>
        public int EntryCount { get; set; }
    }

    private sealed class PlannedLogicalIndex
    {
        public required string Name { get; init; }

        public int Number { get; set; }

        public required PlannedRealIndex Real { get; init; }

        public byte Type { get; init; }

        // a relationship's index: the other table (by its definition page in the original file) and its index there (by name)
        public byte RelatedTableType { get; init; }

        public int RelatedPage { get; set; }

        /// <summary>The other table when it is written now (its page and index numbers come from it).</summary>
        public TablePlan? RelatedPlan { get; set; }

        public string? RelatedIndexName { get; set; }

        public int RelatedIndexNumber { get; set; } = -1;

        public byte CascadeUpdates { get; init; }

        public byte CascadeDeletes { get; init; }

        /// <summary>The 28 bytes of a system table's index as read (kept but for the numbers).</summary>
        public byte[]? Raw { get; init; }

        public bool IsForeignKey => Type == 0x02;
    }

    private sealed class TablePlan
    {
        public required string Name { get; set; }

        public int TdefPage { get; set; }

        /// <summary>The definition page of the table in the original file (0: a new table).</summary>
        public int OriginalPage { get; init; }

        public byte TableType { get; init; } = UserTable;

        public required List<WriteColumn> Columns { get; init; }

        public required List<object?[]> Rows { get; init; }

        public List<PlannedRealIndex> RealIndexes { get; } = [];

        public List<PlannedLogicalIndex> LogicalIndexes { get; } = [];

        public int LastAutoNumber { get; set; }

        public int ComplexAutoNumber { get; init; }

        public TableDefinition? Old { get; init; }

        public byte[]? Properties { get; set; }

        public bool PropertiesChanged { get; set; }

        public uint OwnedMap { get; set; }

        public uint FreeMap { get; set; }

        public List<(int Column, uint Used, uint Free)> ColumnMaps { get; } = [];
    }

    /// <summary>Writes every change into a copy of the file and returns its bytes.</summary>
    public byte[] Commit()
    {
        if (_committed)
        {
            throw new InvalidOperationException("already committed");
        }

        _committed = true;
        var plans = new List<TablePlan>();
        foreach (var (definition, rows) in _writes)
        {
            plans.Add(PlanUserTable(definition, rows.ToList()));
        }

        if (_relationships is not null)
        {
            ApplyRelationshipChanges(plans);
        }

        // a table not written that names a dropped table (or an index whose number changes) in a relationship is written again as it is
        AddDependentTables(plans);

        foreach (var plan in plans)
        {
            if (plan.Old is not null)
            {
                ReleaseTablePages(plan.Old);
            }
        }

        foreach (var page in _drops)
        {
            ReleaseTablePages(_base.Tables.First(t => t.Definition.Page == page).Definition);
        }

        foreach (var plan in plans)
        {
            plan.TdefPage = plan.OriginalPage != 0 ? plan.OriginalPage : _pages.Allocate();
        }

        foreach (var plan in plans)
        {
            WriteContent(plan);
        }

        ResolveRelationshipIndexes(plans);
        foreach (var plan in plans)
        {
            WriteDefinition(plan);
        }

        UpdateCatalog(plans);
        UpdateGlobalUsageMap();
        ClearFreePages();
        return _file.Data;
    }

    /// <summary>
    /// Every page the global usage map calls free is emptied (released pages are cleared already; Access's own empty databases carry free pages
    /// that still hold what they once held): Jet takes free pages again, and nothing of an old page should look alive then – Jackcess too
    /// invalidates the pages it frees.
    /// </summary>
    private void ClearFreePages()
    {
        foreach (var page in UsageMap.Pages(_file, AccessFile.MakePointer(1, 0)))
        {
            if (page > 2 && page < _file.PageCount && _file.Page(page).IndexOfAnyExcept((byte)0) >= 0)
            {
                _file.Page(page).Clear();
            }
        }
    }

    private TablePlan PlanUserTable(AccessTableDefinition definition, List<object?[]> rows)
    {
        var source = definition.Source is { } given
            ? _base.Tables.FirstOrDefault(t => t.Definition.Page == given.Definition.Page)
            : _base.Tables.FirstOrDefault(t => string.Equals(t.Name, definition.Name, StringComparison.OrdinalIgnoreCase) && !_drops.Contains(t.Definition.Page));
        if (source is not null && source.Columns.Any(c => c.IsCalculated))
        {
            throw new InvalidDataException(T($"Die Tabelle „{source.Name}“ hat berechnete Felder; solche Tabellen kann ThixData in Access-Dateien noch nicht speichern.", $"The table “{source.Name}” has calculated fields; ThixData can’t save such tables in Access files yet."));
        }

        var columns = Layout(definition.Columns);
        var plan = new TablePlan
        {
            Name = definition.Name,
            OriginalPage = source?.Definition.Page ?? 0,
            Columns = columns,
            Rows = rows,
            Old = source?.Definition,
            ComplexAutoNumber = source?.Definition.NextComplexAutoNumber ?? 0,
        };

        // indexes of the definition, then the relationship indexes of the original table
        var logicalNumber = 0;
        PlannedRealIndex RealFor(IReadOnlyList<(string Column, bool Descending)> keys, byte flags)
        {
            var wanted = keys.Select(k => (Column: columns.First(c => string.Equals(c.Name, k.Column, StringComparison.OrdinalIgnoreCase)), Ascending: !k.Descending)).ToList();
            var existing = plan.RealIndexes.FirstOrDefault(r => r.Columns.Count == wanted.Count && r.Columns.Zip(wanted).All(p => p.First.Column == p.Second.Column && p.First.Ascending == p.Second.Ascending));
            if (existing is not null)
            {
                existing.Flags |= flags;
                return existing;
            }

            var real = new PlannedRealIndex { Columns = wanted, Flags = flags, Number = plan.RealIndexes.Count };
            plan.RealIndexes.Add(real);
            return real;
        }

        foreach (var index in definition.Indexes.Where(i => i.Columns.Count > 0 && i.Columns.All(c => columns.Any(col => string.Equals(col.Name, c.Column, StringComparison.OrdinalIgnoreCase)))))
        {
            var flags = (byte)(0x80 | (index.IsPrimaryKey ? 0x09 : index.IsUnique ? 0x01 : 0x00) | (index.IgnoreNulls ? 0x02 : 0x00));
            plan.LogicalIndexes.Add(new PlannedLogicalIndex
            {
                Name = index.Name,
                Number = logicalNumber++,
                Real = RealFor(index.Columns, flags),
                Type = index.IsPrimaryKey ? (byte)0x01 : (byte)0x00,
            });
        }

        if (source is not null)
        {
            foreach (var foreign in source.Definition.LogicalIndexes.Where(l => l.IsForeignKeyReference && !_drops.Contains(l.RelatedTablePage)))
            {
                var real = source.Definition.RealIndexes.FirstOrDefault(r => r.Number == foreign.RealIndex);
                var keys = real?.Columns.Select(c => (source.Definition.Columns.FirstOrDefault(col => col.Number == c.Column)?.Name ?? string.Empty, c.Descending)).ToList() ?? [];
                if (keys.Count == 0 || keys.Any(k => columns.All(c => !string.Equals(c.Name, k.Item1, StringComparison.OrdinalIgnoreCase))))
                {
                    continue; // the relationship's fields are gone (the caller removed the relationship)
                }

                var other = _base.Tables.FirstOrDefault(t => t.Definition.Page == foreign.RelatedTablePage);
                plan.LogicalIndexes.Add(new PlannedLogicalIndex
                {
                    Name = foreign.Name,
                    Number = logicalNumber++,
                    Real = RealFor(keys, (byte)((real?.Flags ?? 0x80) & 0x8B)),
                    Type = 0x02,
                    RelatedTableType = foreign.Raw[0x0C],
                    RelatedPage = foreign.RelatedTablePage,
                    RelatedIndexName = other?.Definition.LogicalIndexes.FirstOrDefault(l => l.Number == foreign.RelatedIndex)?.Name,
                    RelatedIndexNumber = foreign.RelatedIndex,
                    CascadeUpdates = foreign.Raw[0x15],
                    CascadeDeletes = foreign.Raw[0x16],
                });
            }
        }

        var autoColumn = columns.FirstOrDefault(c => c.Type == AccessType.Long && (c.Flags & 0x04) != 0);
        var maxAuto = autoColumn is null ? 0 : rows.Select(r => r[columns.IndexOf(autoColumn)]).Where(v => v is not null).Select(v => Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        plan.LastAutoNumber = Math.Max(definition.LastAutoNumber ?? 0, maxAuto);

        var maps = new List<AccessPropertyMap>();
        var tableProperties = definition.Properties ?? source?.Properties;
        if (tableProperties is { Properties.Count: > 0 })
        {
            maps.Add(tableProperties.Clone(string.Empty));
        }

        foreach (var column in definition.Columns)
        {
            if (column.Properties is { Properties.Count: > 0 } properties)
            {
                var map = new AccessPropertyMap(column.Name, 1);
                foreach (var property in properties.Properties)
                {
                    map.Add(property);
                }

                maps.Add(map);
            }
        }

        plan.Properties = maps.Count == 0 ? null : AccessProperties.Write(maps, _file.IsJet3);
        plan.PropertiesChanged = true;
        return plan;
    }

    /// <summary>Column numbers, fixed offsets and variable indexes like Access: fixed columns in order, then texts, then long values.</summary>
    private List<WriteColumn> Layout(IReadOnlyList<AccessColumnDefinition> definitions)
    {
        var sortVersion = (byte)(_file.Format >= AccessFormat.Ace14 ? 1 : 0);
        var result = new List<WriteColumn>();
        var fixedOffset = 0;
        foreach (var (definition, number) in definitions.Select((d, i) => (d, i)))
        {
            var source = definition.Source is { } s && s.Type == definition.Type ? s : null;
            var isFixed = WriteColumn.IsFixedType(definition.Type);
            var flags = (byte)(0x02 | (isFixed ? 0x01 : 0x00));
            if (definition.IsAutoNumber)
            {
                flags |= definition.Type == AccessType.Guid ? (byte)0x40 : (byte)0x04;
            }

            if (definition.IsHyperlink && definition.Type == AccessType.Memo)
            {
                flags |= 0x80;
            }

            var misc = new byte[4];
            if (source is not null)
            {
                source.Definition.AsSpan(11, 4).CopyTo(misc);
            }
            else if (definition.Type == AccessType.Numeric)
            {
                misc[0] = (byte)Math.Clamp(definition.Precision, 1, 28);
                misc[1] = (byte)Math.Clamp(definition.Scale, 0, 28);
            }
            else
            {
                BinaryPrimitives.WriteUInt16LittleEndian(misc, 1033);
                misc[3] = definition.Type is AccessType.Text or AccessType.Memo ? sortVersion : (byte)0;
            }

            if (definition.Type == AccessType.Numeric)
            {
                misc[0] = (byte)Math.Clamp(definition.Precision, 1, 28);
                misc[1] = (byte)Math.Clamp(definition.Scale, 0, 28);
            }

            var length = definition.Type switch
            {
                AccessType.Text => Math.Clamp(definition.Length, 1, 255) * 2,
                AccessType.Binary => Math.Clamp(definition.Length, 1, 510),
                AccessType.Memo or AccessType.Ole => 0,
                _ => WriteColumn.FixedSize(definition.Type),
            };
            var extended = source?.ExtendedFlags ?? (byte)(definition.Type is AccessType.Text or AccessType.Memo && !_file.IsJet3 ? 0x01 : 0x00);
            var column = new WriteColumn
            {
                Name = definition.Name,
                Type = definition.Type,
                Number = number,
                Length = length,
                Flags = flags,
                ExtendedFlags = (byte)(extended & 0x0F),
                Precision = misc[0],
                Scale = misc[1],
                Misc = misc,
            };
            if (isFixed && definition.Type != AccessType.Boolean)
            {
                column.FixedOffset = fixedOffset;
                fixedOffset += WriteColumn.FixedSize(definition.Type);
            }

            result.Add(column);
        }

        var variableIndex = 0;
        foreach (var column in result.Where(c => !c.IsFixed && !c.IsLongValue))
        {
            column.VariableIndex = variableIndex++;
        }

        foreach (var column in result.Where(c => c.IsLongValue))
        {
            column.VariableIndex = variableIndex++;
        }

        return result;
    }

    /// <summary>A table of the file written again as it is (rows and definition), keeping its pages' numbers out of the way of the others.</summary>
    private TablePlan PlanUnchanged(AccessTable table)
    {
        var definitions = table.Columns.Select(column => new AccessColumnDefinition(column.Name, column.Type)
        {
            Length = column.Type == AccessType.Text ? column.TextLength : column.Length,
            Precision = column.Precision,
            Scale = column.Scale,
            IsAutoNumber = column.IsAutoNumber,
            IsHyperlink = column.IsHyperlink,
            Properties = column.Properties,
            Source = column,
        }).ToList();
        var indexes = table.Indexes.Where(i => !i.IsForeignKey).Select(i => new AccessIndexDefinition(i.Name, i.Columns, i.IsPrimaryKey, i.IsUnique, i.IgnoreNulls)).ToList();
        return PlanUserTable(new AccessTableDefinition(table.Name, definitions, indexes) { Properties = table.Properties, LastAutoNumber = table.LastAutoNumber, Source = table },
            table.ReadRows().ToList());
    }

    private void AddDependentTables(List<TablePlan> plans)
    {
        for (var round = 0; round < 10; round++)
        {
            var added = false;
            foreach (var table in _base.Tables)
            {
                if (_drops.Contains(table.Definition.Page) || plans.Any(p => p.OriginalPage == table.Definition.Page))
                {
                    continue;
                }

                foreach (var foreign in table.Definition.LogicalIndexes.Where(l => l.IsForeignKeyReference))
                {
                    var target = plans.FirstOrDefault(p => p.OriginalPage == foreign.RelatedTablePage);
                    var needsRewrite = _drops.Contains(foreign.RelatedTablePage);
                    if (target is not null)
                    {
                        var other = _base.Tables.First(t => t.Definition.Page == foreign.RelatedTablePage);
                        var name = other.Definition.LogicalIndexes.FirstOrDefault(l => l.Number == foreign.RelatedIndex)?.Name;
                        var now = target.LogicalIndexes.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.Ordinal));
                        needsRewrite |= now is null || now.Number != foreign.RelatedIndex;
                    }

                    if (needsRewrite)
                    {
                        plans.Add(PlanUnchanged(table));
                        added = true;
                        break;
                    }
                }
            }

            if (!added)
            {
                return;
            }
        }
    }

    /// <summary>Frees the pages only this table used: data pages, index pages, long-value pages of its column maps, continuation pages, map pages.</summary>
    private void ReleaseTablePages(TableDefinition definition)
    {
        void ReleaseMap(uint pointer, Func<int, bool> belongs)
        {
            List<int> pages;
            try
            {
                pages = UsageMap.Pages(_file, pointer);
            }
            catch (InvalidDataException)
            {
                return;
            }

            foreach (var page in pages)
            {
                if (page < _file.PageCount && belongs(page))
                {
                    _pages.Release(page);
                }
            }

            // a reference map's own bitmap pages
            var (mapPage, mapRow) = AccessFile.Pointer(pointer);
            var row = _file.Row(mapPage, mapRow);
            if (row.Length > 0 && row[0] == UsageMap.Reference)
            {
                for (var at = 1; at + 4 <= row.Length; at += 4)
                {
                    var bitmap = BinaryPrimitives.ReadInt32LittleEndian(row[at..]);
                    if (bitmap > 0 && bitmap < _file.PageCount && _file.PageType(bitmap) == 0x05)
                    {
                        _pages.Release(bitmap);
                    }
                }
            }
        }

        bool Owned(int page, params byte[] types)
        {
            var bytes = _file.Page(page);
            return types.Contains(bytes[0]) && BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]) == definition.Page;
        }

        ReleaseMap(definition.UsedPages, page => Owned(page, 0x01));
        foreach (var real in definition.RealIndexes)
        {
            ReleaseMap(real.UsageMap, page => Owned(page, 0x03, 0x04));
        }

        foreach (var (_, used, _) in definition.ColumnUsageMaps)
        {
            ReleaseMap(used, page => _file.Page(page)[0] == 0x01 && _file.Page(page)[4..8].SequenceEqual("LVAL"u8));
        }

        foreach (var page in definition.Pages.Skip(1))
        {
            _pages.Release(page);
        }
    }

    // ------------------------------------------------------------------------------------------------------------ writing

    /// <summary>The rows into data pages, the indexes from them, the usage maps of all of it.</summary>
    private void WriteContent(TablePlan plan)
    {
        var data = new DataPageWriter(_pages, plan.TdefPage);
        var longValues = new LongValueWriter(_pages);
        var places = new List<(int Page, int Row)>(plan.Rows.Count);
        foreach (var row in plan.Rows)
        {
            places.Add(data.Add(RowEncoder.Encode(plan.Columns, row, longValues, _file)));
        }

        foreach (var real in plan.RealIndexes)
        {
            var entries = new List<IndexBuilder.Entry>(plan.Rows.Count);
            var ignoreNulls = (real.Flags & 0x02) != 0;
            for (var index = 0; index < plan.Rows.Count; index++)
            {
                var row = plan.Rows[index];
                if (ignoreNulls && real.Columns.All(c => row[plan.Columns.IndexOf(c.Column)] is null))
                {
                    continue; // "Nullwerte ignorieren": a row without a value in the index has no entry
                }

                var key = IndexKeys.Key(real.Columns, column => row[plan.Columns.IndexOf(column)], legacyNumeric: !_file.IsAce);
                entries.Add(new IndexBuilder.Entry(key, places[index].Page, places[index].Row));
            }

            real.EntryCount = entries.Count;
            (real.Root, real.IndexPages) = IndexBuilder.Build(entries, _pages, plan.TdefPage);
        }

        // the usage maps on a page of their own: owned (reference), free (inline), one per index, two per long-value column
        var maps = new DataPageWriter(_pages, 0);
        uint Put(byte[] row)
        {
            var (page, number) = maps.Add(row);
            return AccessFile.MakePointer(page, number);
        }

        plan.OwnedMap = Put(UsageMapWriter.Row(data.Pages, _pages, forceReference: true));
        plan.FreeMap = Put(UsageMapWriter.Row([], _pages));
        foreach (var real in plan.RealIndexes)
        {
            real.UsageMap = Put(UsageMapWriter.Row(real.IndexPages, _pages));
        }

        foreach (var column in plan.Columns.Where(c => c.IsLongValue))
        {
            var pages = longValues.Columns.TryGetValue(column.Number, out var writer) ? writer.Pages : [];
            var used = Put(UsageMapWriter.Row(pages, _pages));
            var free = Put(UsageMapWriter.Row([], _pages));
            plan.ColumnMaps.Add((column.Number, used, free));
        }
    }

    /// <summary>Relationship indexes name the other table's index by number: the numbers after this write.</summary>
    private void ResolveRelationshipIndexes(List<TablePlan> plans)
    {
        foreach (var plan in plans)
        {
            foreach (var logical in plan.LogicalIndexes.Where(l => l.IsForeignKey))
            {
                var other = logical.RelatedPlan ?? plans.FirstOrDefault(p => p.OriginalPage != 0 && p.OriginalPage == logical.RelatedPage);
                if (other is not null)
                {
                    logical.RelatedPage = other.TdefPage;
                    if (other.LogicalIndexes.FirstOrDefault(l => string.Equals(l.Name, logical.RelatedIndexName, StringComparison.Ordinal)) is { } match)
                    {
                        logical.RelatedIndexNumber = match.Number;
                    }
                }
            }
        }
    }

    /// <summary>The table definition (TDEF) on the table's page and as many continuation pages as it needs.</summary>
    private void WriteDefinition(TablePlan plan)
    {
        var body = new List<byte>(1024);
        void Int(int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
            body.AddRange(bytes.ToArray());
        }

        void Short(int value)
        {
            body.Add((byte)value);
            body.Add((byte)(value >> 8));
        }

        void Name(string name)
        {
            var bytes = Encoding.Unicode.GetBytes(name);
            Short(bytes.Length);
            body.AddRange(bytes);
        }

        var columnCount = plan.Columns.Count;
        var variableCount = plan.Columns.Count(c => !c.IsFixed);
        body.AddRange(new byte[8]); // page header, written per page below
        Int(0); // total length, set below
        Int(MagicTableNumber);
        Int(plan.Rows.Count);
        Int(plan.LastAutoNumber);
        body.Add(0x01);
        body.AddRange(new byte[3]);
        Int(_file.IsAce ? plan.ComplexAutoNumber : 0);
        body.AddRange(new byte[8]);
        body.Add(plan.TableType);
        Short(columnCount);
        Short(variableCount);
        Short(columnCount);
        Int(plan.LogicalIndexes.Count);
        Int(plan.RealIndexes.Count);
        Int((int)plan.OwnedMap);
        Int((int)plan.FreeMap);
        foreach (var real in plan.RealIndexes)
        {
            Int(0);
            Int(real.EntryCount);
            Int(0);
        }

        foreach (var column in plan.Columns)
        {
            body.AddRange(column.Definition());
        }

        foreach (var column in plan.Columns)
        {
            Name(column.Name);
        }

        foreach (var real in plan.RealIndexes)
        {
            Int(MagicIndexNumber);
            for (var slot = 0; slot < 10; slot++)
            {
                if (slot < real.Columns.Count)
                {
                    Short(real.Columns[slot].Column.Number);
                    body.Add(real.Columns[slot].Ascending ? (byte)0x01 : (byte)0x00);
                }
                else
                {
                    Short(0xFFFF);
                    body.Add(0x00);
                }
            }

            Int((int)real.UsageMap);
            Int(real.Root);
            Int(0);
            body.Add(real.Flags);
            body.AddRange(new byte[5]);
        }

        foreach (var logical in plan.LogicalIndexes)
        {
            if (logical.Raw is { Length: TableDefinition.LogicalIndexSize } raw)
            {
                var copy = raw.ToArray();
                BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(4), logical.Number);
                BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(8), logical.Real.Number);
                body.AddRange(copy);
                continue;
            }

            Int(MagicTableNumber);
            Int(logical.Number);
            Int(logical.Real.Number);
            if (logical.IsForeignKey)
            {
                body.Add(logical.RelatedTableType);
                Int(logical.RelatedIndexNumber);
                Int(logical.RelatedPage);
                body.Add(logical.CascadeUpdates);
                body.Add(logical.CascadeDeletes);
            }
            else
            {
                body.Add(0x00);
                Int(-1);
                Int(0);
                body.Add(0x04);
                body.Add(0x04);
            }

            body.Add(logical.Type);
            Int(0);
        }

        foreach (var logical in plan.LogicalIndexes)
        {
            Name(logical.Name);
        }

        foreach (var (column, used, free) in plan.ColumnMaps)
        {
            Short(column);
            Int((int)used);
            Int((int)free);
        }

        Short(0xFFFF);
        var bytes = body.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), bytes.Length);

        // spread over pages: the first holds 4096 bytes of the buffer, every continuation page 4088 after its 8-byte header
        var pageSize = _file.PageSize;
        var pageNumber = plan.TdefPage;
        var offset = 0;
        var first = true;
        while (true)
        {
            var page = _file.Page(pageNumber);
            page.Clear();
            page[0] = 0x02;
            page[1] = 0x01;
            int take;
            if (first)
            {
                take = Math.Min(pageSize, bytes.Length);
                bytes.AsSpan(0, take).CopyTo(page);
                page[0] = 0x02;
                page[1] = 0x01;
            }
            else
            {
                take = Math.Min(pageSize - 8, bytes.Length - offset);
                bytes.AsSpan(offset, take).CopyTo(page[8..]);
            }

            offset += take;
            BinaryPrimitives.WriteInt32LittleEndian(page[4..], 0);
            if (offset >= bytes.Length)
            {
                var used = first ? take : take + 8;
                BinaryPrimitives.WriteUInt16LittleEndian(page[2..], (ushort)Math.Max(pageSize - used - 8, 0));
                return;
            }

            var next = _pages.Allocate();
            BinaryPrimitives.WriteInt32LittleEndian(page[4..], next);
            BinaryPrimitives.WriteUInt16LittleEndian(page[2..], 0);
            pageNumber = next;
            first = false;
        }
    }

    // ------------------------------------------------------------------------------------------------------------ relationships

    private const int NoIntegrityFlag = 0x02;
    private const int CascadeUpdatesFlag = 0x100;
    private const int CascadeDeletesFlag = 0x1000;
    private const int LeftJoinFlag = 0x01000000;
    private const int RightJoinFlag = 0x02000000;

    private static bool SameRelationship(AccessRelationship a, AccessRelationship b) =>
        string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.PrimaryTable, b.PrimaryTable, StringComparison.OrdinalIgnoreCase) && string.Equals(a.ForeignTable, b.ForeignTable, StringComparison.OrdinalIgnoreCase)
        && a.PrimaryColumns.SequenceEqual(b.PrimaryColumns, StringComparer.OrdinalIgnoreCase) && a.ForeignColumns.SequenceEqual(b.ForeignColumns, StringComparer.OrdinalIgnoreCase)
        && a.EnforceIntegrity == b.EnforceIntegrity && a.CascadeUpdates == b.CascadeUpdates && a.CascadeDeletes == b.CascadeDeletes && a.JoinType == b.JoinType;

    /// <summary>The relationships of the file under the names the tables have after the commit.</summary>
    private List<AccessRelationship> OriginalRelationships(List<TablePlan> plans)
    {
        string NameNow(string original)
        {
            var table = _base.Tables.FirstOrDefault(t => string.Equals(t.Name, original, StringComparison.OrdinalIgnoreCase));
            return table is null ? original : plans.FirstOrDefault(p => p.OriginalPage == table.Definition.Page)?.Name ?? original;
        }

        return _base.Relationships.Select(r => r with { PrimaryTable = NameNow(r.PrimaryTable), ForeignTable = NameNow(r.ForeignTable) }).ToList();
    }

    private TablePlan PlanOf(List<TablePlan> plans, string name)
    {
        var plan = plans.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (plan is not null)
        {
            return plan;
        }

        var table = _base.Tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) && !_drops.Contains(t.Definition.Page))
                    ?? throw new InvalidDataException(T($"Die Tabelle „{name}“ der Beziehung gibt es nicht.", $"The relationship’s table “{name}” doesn’t exist."));
        plan = PlanUnchanged(table);
        plans.Add(plan);
        return plan;
    }

    /// <summary>Removes the indexes of relationships that go and adds those of new ones (both tables are written).</summary>
    private void ApplyRelationshipChanges(List<TablePlan> plans)
    {
        var before = OriginalRelationships(plans);
        var after = _relationships!;
        var removed = before.Where(r => !after.Any(a => SameRelationship(a, r))).ToList();
        var added = after.Where(a => !before.Any(r => SameRelationship(a, r))).ToList();
        foreach (var relationship in removed.Where(r => r.EnforceIntegrity))
        {
            foreach (var name in new[] { relationship.PrimaryTable, relationship.ForeignTable })
            {
                if (plans.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) is null
                    && _base.Tables.All(t => !string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) || _drops.Contains(t.Definition.Page)))
                {
                    continue; // the table goes itself
                }

                var plan = PlanOf(plans, name);
                var foreignIndex = string.Equals(name, relationship.ForeignTable, StringComparison.OrdinalIgnoreCase)
                    ? plan.LogicalIndexes.FirstOrDefault(l => l.IsForeignKey && string.Equals(l.Name, relationship.Name, StringComparison.OrdinalIgnoreCase))
                    : null;
                var primaryIndex = string.Equals(name, relationship.PrimaryTable, StringComparison.OrdinalIgnoreCase)
                    ? plan.LogicalIndexes.FirstOrDefault(l => l.IsForeignKey && string.Equals(l.RelatedIndexName, relationship.Name, StringComparison.OrdinalIgnoreCase))
                    : null;
                foreach (var index in new[] { foreignIndex, primaryIndex })
                {
                    if (index is not null)
                    {
                        plan.LogicalIndexes.Remove(index);
                    }
                }
            }
        }

        foreach (var relationship in added.Where(r => r.EnforceIntegrity))
        {
            var primary = PlanOf(plans, relationship.PrimaryTable);
            var foreign = PlanOf(plans, relationship.ForeignTable);
            var primaryKey = primary.RealIndexes.FirstOrDefault(r => (r.Flags & 0x01) != 0 && r.Columns.Count == relationship.PrimaryColumns.Count
                                                                     && r.Columns.All(c => relationship.PrimaryColumns.Contains(c.Column.Name, StringComparer.OrdinalIgnoreCase)))
                             ?? throw new InvalidDataException(T($"Referentielle Integrität braucht einen eindeutigen Index auf {string.Join(", ", relationship.PrimaryColumns)} in „{relationship.PrimaryTable}“.", $"Referential integrity needs a unique index on {string.Join(", ", relationship.PrimaryColumns)} in “{relationship.PrimaryTable}”."));
            var foreignColumns = relationship.ForeignColumns.Select(name => (Column: foreign.Columns.First(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)), Ascending: true)).ToList();
            var foreignReal = foreign.RealIndexes.FirstOrDefault(r => r.Columns.Count == foreignColumns.Count && r.Columns.Zip(foreignColumns).All(p => p.First.Column == p.Second.Column && p.First.Ascending));
            if (foreignReal is null)
            {
                foreignReal = new PlannedRealIndex { Columns = foreignColumns, Flags = 0x80, Number = foreign.RealIndexes.Count };
                foreign.RealIndexes.Add(foreignReal);
            }

            var primaryName = UniqueIndexName(primary, ".r");
            var cascadeUpdates = (byte)(relationship.CascadeUpdates ? 1 : 0);
            var cascadeDeletes = (byte)(relationship.CascadeDeletes ? 1 : 0);
            foreign.LogicalIndexes.Add(new PlannedLogicalIndex
            {
                Name = relationship.Name,
                Real = foreignReal,
                Type = 0x02,
                RelatedTableType = 0x02,
                RelatedPlan = primary,
                RelatedIndexName = primaryName,
                CascadeUpdates = cascadeUpdates,
                CascadeDeletes = cascadeDeletes,
            });
            primary.LogicalIndexes.Add(new PlannedLogicalIndex
            {
                Name = primaryName,
                Real = primaryKey,
                Type = 0x02,
                RelatedTableType = 0x01,
                RelatedPlan = foreign,
                RelatedIndexName = relationship.Name,
                CascadeUpdates = cascadeUpdates,
                CascadeDeletes = cascadeDeletes,
            });
        }

        // the indexes of every table written are numbered without gaps again; a physical index no logical index uses any more goes (Jet refuses it)
        foreach (var plan in plans)
        {
            plan.RealIndexes.RemoveAll(real => plan.LogicalIndexes.All(logical => !ReferenceEquals(logical.Real, real)));
            for (var index = 0; index < plan.RealIndexes.Count; index++)
            {
                plan.RealIndexes[index].Number = index;
            }

            for (var index = 0; index < plan.LogicalIndexes.Count; index++)
            {
                plan.LogicalIndexes[index].Number = index;
            }
        }

        // a relationship index of an unchanged pair points to the other table's plan when it is written too
        foreach (var plan in plans)
        {
            foreach (var logical in plan.LogicalIndexes.Where(l => l.IsForeignKey && l.RelatedPlan is null))
            {
                logical.RelatedPlan = plans.FirstOrDefault(p => p.OriginalPage != 0 && p.OriginalPage == logical.RelatedPage);
            }
        }
    }

    private static string UniqueIndexName(TablePlan plan, string stem)
    {
        for (var letter = 'B'; ; letter++)
        {
            var name = stem + letter;
            if (letter > 'Z')
            {
                name = stem + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();
            }

            if (plan.LogicalIndexes.All(l => !string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return name;
            }
        }
    }

    /// <summary>The rows of MSysRelationships of a relationship (one per field pair).</summary>
    private static IEnumerable<Dictionary<string, object?>> RelationshipRows(AccessRelationship relationship)
    {
        var flags = (relationship.EnforceIntegrity ? 0 : NoIntegrityFlag) | (relationship.CascadeUpdates ? CascadeUpdatesFlag : 0) | (relationship.CascadeDeletes ? CascadeDeletesFlag : 0)
                    | (relationship.JoinType == 2 ? LeftJoinFlag : relationship.JoinType == 3 ? RightJoinFlag : 0) | (relationship.IsOneToOne ? 0x01 : 0);
        for (var index = 0; index < relationship.ForeignColumns.Count; index++)
        {
            yield return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ccolumn"] = relationship.ForeignColumns.Count,
                ["grbit"] = flags,
                ["icolumn"] = index,
                ["szColumn"] = relationship.ForeignColumns[index],
                ["szObject"] = relationship.ForeignTable,
                ["szReferencedColumn"] = relationship.PrimaryColumns[index],
                ["szReferencedObject"] = relationship.PrimaryTable,
                ["szRelationship"] = relationship.Name,
            };
        }
    }

    // ------------------------------------------------------------------------------------------------------------ catalog

    private static int Int(object? value) => value switch
    {
        int i => i,
        short s => s,
        byte b => b,
        long l => (int)l,
        _ => 0,
    };

    /// <summary>MSysObjects (new, renamed, changed and dropped tables), MSysACEs (permissions of new and dropped tables), MSysRelationships.</summary>
    private void UpdateCatalog(List<TablePlan> plans)
    {
        var catalog = _base.CatalogRows.Select(r => new Dictionary<string, object?>(r, StringComparer.OrdinalIgnoreCase)).ToList();
        var tablesContainer = catalog.First(r => Int(r.GetValueOrDefault("Type")) == 3 && string.Equals(r.GetValueOrDefault("Name") as string, "Tables", StringComparison.OrdinalIgnoreCase));
        var parentId = Int(tablesContainer.GetValueOrDefault("Id"));
        var template = catalog.FirstOrDefault(r => Int(r.GetValueOrDefault("Type")) == 1 && Int(r.GetValueOrDefault("Flags")) == 0)
                       ?? catalog.FirstOrDefault(r => string.Equals(r.GetValueOrDefault("Name") as string, "MSysDb", StringComparison.OrdinalIgnoreCase));
        var now = DateTime.Now;
        var catalogChanged = _drops.Count > 0;
        var newIds = new List<int>();
        var newRelationshipIds = new List<int>();
        foreach (var plan in plans)
        {
            var row = plan.OriginalPage != 0 ? catalog.FirstOrDefault(r => Int(r.GetValueOrDefault("Type")) == 1 && (Int(r.GetValueOrDefault("Id")) & 0x00FFFFFF) == plan.OriginalPage) : null;
            if (row is null)
            {
                row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Id"] = plan.TdefPage,
                    ["ParentId"] = parentId,
                    ["Type"] = (short)1,
                    ["DateCreate"] = now,
                    ["Flags"] = 0,
                    ["Owner"] = template?.GetValueOrDefault("Owner"),
                };
                catalog.Add(row);
                newIds.Add(plan.TdefPage);
            }

            row["Name"] = plan.Name;
            row["DateUpdate"] = now;
            if (plan.PropertiesChanged)
            {
                row["LvProp"] = plan.Properties;
            }

            catalogChanged = true;
        }

        var dropped = _base.Tables.Where(t => _drops.Contains(t.Definition.Page)).ToList();
        catalog.RemoveAll(r => Int(r.GetValueOrDefault("Type")) == 1 && dropped.Any(t => t.ObjectId == Int(r.GetValueOrDefault("Id"))));

        // relationships: renamed tables, dropped tables
        var renames = plans.Where(p => p.OriginalPage != 0)
            .Select(p => (Old: _base.Tables.First(t => t.Definition.Page == p.OriginalPage).Name, New: p.Name))
            .Where(r => !string.Equals(r.Old, r.New, StringComparison.Ordinal)).ToList();
        if (_relationships is not null && _base.SystemTable("MSysRelationships") is { } wantedTable)
        {
            var before = OriginalRelationships(plans);
            var removed = before.Where(r => !_relationships.Any(a => SameRelationship(a, r))).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = _relationships.Where(a => !before.Any(r => SameRelationship(a, r))).ToList();
            var rows = _relationships.SelectMany(RelationshipRows).ToList();
            RewriteSystemTable(wantedTable.Definition, rows);
            var relationshipsContainer = catalog.First(r => Int(r.GetValueOrDefault("Type")) == 3 && string.Equals(r.GetValueOrDefault("Name") as string, "Relationships", StringComparison.OrdinalIgnoreCase));
            catalog.RemoveAll(r => Int(r.GetValueOrDefault("Type")) == 8 && removed.Contains(r.GetValueOrDefault("Name") as string ?? string.Empty)
                                   && added.All(a => !string.Equals(a.Name, r.GetValueOrDefault("Name") as string, StringComparison.OrdinalIgnoreCase)));
            var negativeIds = catalog.Select(r => Int(r.GetValueOrDefault("Id"))).Where(id => id < 0).ToList();
            var nextId = negativeIds.Count == 0 ? int.MinValue : negativeIds.Max() + 1;
            foreach (var relationship in added.Where(a => catalog.All(r => !(Int(r.GetValueOrDefault("Type")) == 8 && string.Equals(r.GetValueOrDefault("Name") as string, a.Name, StringComparison.OrdinalIgnoreCase)))))
            {
                catalog.Add(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Id"] = nextId,
                    ["ParentId"] = Int(relationshipsContainer.GetValueOrDefault("Id")),
                    ["Name"] = relationship.Name,
                    ["Type"] = (short)8,
                    ["DateCreate"] = now,
                    ["DateUpdate"] = now,
                    ["Flags"] = 0,
                    ["Owner"] = template?.GetValueOrDefault("Owner"),
                });
                newRelationshipIds.Add(nextId++);
            }

            catalogChanged = true;
        }
        else if (_base.SystemTable("MSysRelationships") is { } relationships && (renames.Count > 0 || dropped.Count > 0))
        {
            var rows = relationships.Rows.Select(r => new Dictionary<string, object?>(r, StringComparer.OrdinalIgnoreCase)).ToList();
            var gone = rows.Where(r => dropped.Any(t => string.Equals(t.Name, r.GetValueOrDefault("szObject") as string, StringComparison.OrdinalIgnoreCase)
                                                        || string.Equals(t.Name, r.GetValueOrDefault("szReferencedObject") as string, StringComparison.OrdinalIgnoreCase)))
                .Select(r => r.GetValueOrDefault("szRelationship") as string).ToHashSet(StringComparer.OrdinalIgnoreCase);
            rows.RemoveAll(r => gone.Contains(r.GetValueOrDefault("szRelationship") as string));
            foreach (var row in rows)
            {
                foreach (var (old, @new) in renames)
                {
                    if (string.Equals(row.GetValueOrDefault("szObject") as string, old, StringComparison.OrdinalIgnoreCase))
                    {
                        row["szObject"] = @new;
                    }

                    if (string.Equals(row.GetValueOrDefault("szReferencedObject") as string, old, StringComparison.OrdinalIgnoreCase))
                    {
                        row["szReferencedObject"] = @new;
                    }
                }
            }

            catalog.RemoveAll(r => Int(r.GetValueOrDefault("Type")) == 8 && gone.Contains(r.GetValueOrDefault("Name") as string));
            RewriteSystemTable(relationships.Definition, rows);
        }

        // a table written anew may have other fields: the queries' compiled plans (Lv) go, Jet compiles them again from MSysQueries
        if (plans.Count > 0 || _drops.Count > 0)
        {
            foreach (var row in catalog.Where(r => Int(r.GetValueOrDefault("Type")) == AccessDatabase.QueryObject && r.GetValueOrDefault("Lv") is not null))
            {
                row["Lv"] = null;
                catalogChanged = true;
            }
        }

        var newQueryIds = new List<int>();
        var droppedQueryIds = new HashSet<int>();
        if (_queries is not null)
        {
            catalogChanged |= UpdateQueries(catalog, parentId, template, now, newQueryIds, droppedQueryIds);
        }

        var removedRelationshipIds = _base.CatalogRows.Where(r => Int(r.GetValueOrDefault("Type")) == 8).Select(r => Int(r.GetValueOrDefault("Id")))
            .Where(id => catalog.All(r => !(Int(r.GetValueOrDefault("Type")) == 8 && Int(r.GetValueOrDefault("Id")) == id))).ToHashSet();
        if (_base.SystemTable("MSysACEs") is { } aces
            && (newIds.Count > 0 || dropped.Count > 0 || newRelationshipIds.Count > 0 || removedRelationshipIds.Count > 0 || newQueryIds.Count > 0 || droppedQueryIds.Count > 0))
        {
            var rows = aces.Rows.Select(r => new Dictionary<string, object?>(r, StringComparer.OrdinalIgnoreCase)).ToList();
            rows.RemoveAll(r => dropped.Any(t => t.ObjectId == Int(r.GetValueOrDefault("ObjectId"))) || removedRelationshipIds.Contains(Int(r.GetValueOrDefault("ObjectId")))
                                || droppedQueryIds.Contains(Int(r.GetValueOrDefault("ObjectId"))));
            var owner = catalog.FirstOrDefault(r => string.Equals(r.GetValueOrDefault("Name") as string, "MSysDb", StringComparison.OrdinalIgnoreCase))?.GetValueOrDefault("Owner");

            // what Jet gives a new object without a pattern: the inheritable permissions of its container, the first (the creator's) for the database's owner
            List<Dictionary<string, object?>> Inherited(int containerId) => rows
                .Where(r => Int(r.GetValueOrDefault("ObjectId")) == containerId && r.GetValueOrDefault("FInheritable") is true)
                .Select((r, i) => new Dictionary<string, object?>(r, StringComparer.OrdinalIgnoreCase)
                {
                    ["SID"] = i == 0 && owner is not null ? owner : r.GetValueOrDefault("SID"),
                    ["FInheritable"] = false,
                }).ToList();

            var templateId = template is null ? (int?)null : Int(template.GetValueOrDefault("Id"));
            var pattern = rows.Where(r => templateId is not null && Int(r.GetValueOrDefault("ObjectId")) == templateId && Int(template!.GetValueOrDefault("Type")) == 1).ToList();
            if (pattern.Count == 0)
            {
                pattern = Inherited(parentId);
            }

            // a query lives in the container "Tables" like a table and gets the same permissions (Jet does that)
            foreach (var id in newIds.Concat(newQueryIds))
            {
                foreach (var entry in pattern)
                {
                    rows.Add(new Dictionary<string, object?>(entry, StringComparer.OrdinalIgnoreCase) { ["ObjectId"] = id, ["FInheritable"] = false });
                }
            }

            // a relationship takes the permissions of a relationship the file has, else what the container "Relationships" passes on
            var relationshipIds = catalog.Where(r => Int(r.GetValueOrDefault("Type")) == 8).Select(r => Int(r.GetValueOrDefault("Id"))).ToHashSet();
            var relationshipsContainerId = catalog.Where(r => Int(r.GetValueOrDefault("Type")) == 3 && string.Equals(r.GetValueOrDefault("Name") as string, "Relationships", StringComparison.OrdinalIgnoreCase))
                .Select(r => Int(r.GetValueOrDefault("Id"))).FirstOrDefault();
            var relationshipPattern = rows.Where(r => relationshipIds.Contains(Int(r.GetValueOrDefault("ObjectId"))) && !newRelationshipIds.Contains(Int(r.GetValueOrDefault("ObjectId"))))
                .GroupBy(r => Int(r.GetValueOrDefault("ObjectId"))).FirstOrDefault()?.ToList();
            if (relationshipPattern is null or { Count: 0 })
            {
                relationshipPattern = Inherited(relationshipsContainerId);
            }

            if (relationshipPattern.Count == 0)
            {
                relationshipPattern = pattern;
            }

            foreach (var id in newRelationshipIds)
            {
                foreach (var entry in relationshipPattern)
                {
                    rows.Add(new Dictionary<string, object?>(entry, StringComparer.OrdinalIgnoreCase) { ["ObjectId"] = id, ["FInheritable"] = false });
                }
            }

            RewriteSystemTable(aces.Definition, rows);
        }

        if (catalogChanged)
        {
            RewriteSystemTable(_base.Catalog, catalog);
        }
    }

    /// <summary>
    /// The saved queries of <see cref="SetQueries"/> in MSysObjects and MSysQueries: unchanged ones stay, renamed ones get their new name, changed ones
    /// new rows (their compiled plan goes), new ones a catalog row with the next negative id; visible queries not asked for go. True when the catalog
    /// changed.
    /// </summary>
    private bool UpdateQueries(List<Dictionary<string, object?>> catalog, int parentId, Dictionary<string, object?>? template, DateTime now,
        List<int> newIds, HashSet<int> droppedIds)
    {
        var table = _base.SystemTable("MSysQueries") ?? throw new InvalidDataException(T("Die Access-Datei hat keine Tabelle MSysQueries.", "The Access file has no MSysQueries table."));
        var visible = catalog.Where(r => Int(r.GetValueOrDefault("Type")) == AccessDatabase.QueryObject && (Int(r.GetValueOrDefault("Flags")) & 0x08) == 0).ToList();
        var claimed = new HashSet<int>();
        var rewritten = new Dictionary<int, List<QueryRow>>();
        var changed = false;
        var negativeIds = catalog.Select(r => Int(r.GetValueOrDefault("Id"))).Where(id => id < 0).ToList();
        var nextId = negativeIds.Count == 0 ? int.MinValue : negativeIds.Max() + 1;
        var stored = AccessQueries.Rows(table.Rows).GroupBy(r => r.ObjectId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var query in _queries!)
        {
            var sourceName = query.SourceName ?? query.Name;
            var row = visible.FirstOrDefault(r => string.Equals(r.GetValueOrDefault("Name") as string, sourceName, StringComparison.OrdinalIgnoreCase)
                                                  && !claimed.Contains(Int(r.GetValueOrDefault("Id"))));
            if (row is not null)
            {
                var id = Int(row.GetValueOrDefault("Id"));
                claimed.Add(id);

                // the same SQL as read, or SQL that gives the rows the file has: the query stays as it is (only a new name is written)
                var read = _base.Queries.FirstOrDefault(q => q.ObjectId == id);
                var sameSql = read is not null && string.Equals(read.Sql, query.Sql, StringComparison.Ordinal);
                (AccessQueryType Type, List<QueryRow> Rows)? parsed = null;
                if (!sameSql)
                {
                    parsed = AccessQueryWriter.Rows(query.Sql);
                    sameSql = SameRows(parsed.Value.Rows, stored.GetValueOrDefault(id) ?? []);
                }

                if (sameSql && string.Equals(row.GetValueOrDefault("Name") as string, query.Name, StringComparison.Ordinal))
                {
                    continue; // untouched: its rows stay byte for byte
                }

                row["Name"] = query.Name;
                row["DateUpdate"] = now;
                if (!sameSql)
                {
                    rewritten[id] = parsed!.Value.Rows;
                    row["Flags"] = (Int(row.GetValueOrDefault("Flags")) & ~0xF0) | AccessQueryWriter.ObjectFlags(parsed.Value.Type);
                    row["Lv"] = null;
                }

                changed = true;
                continue;
            }

            var (type, rows) = AccessQueryWriter.Rows(query.Sql);
            var newId = nextId++;
            catalog.Add(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["Id"] = newId,
                ["ParentId"] = parentId,
                ["Name"] = query.Name,
                ["Type"] = (short)AccessDatabase.QueryObject,
                ["DateCreate"] = now,
                ["DateUpdate"] = now,
                ["Flags"] = AccessQueryWriter.ObjectFlags(type),
                ["Owner"] = template?.GetValueOrDefault("Owner"),
            });
            newIds.Add(newId);
            rewritten[newId] = rows;
            changed = true;
        }

        foreach (var row in visible.Where(r => !claimed.Contains(Int(r.GetValueOrDefault("Id")))))
        {
            droppedIds.Add(Int(row.GetValueOrDefault("Id")));
            catalog.Remove(row);
            changed = true;
        }

        if (rewritten.Count > 0 || droppedIds.Count > 0)
        {
            var rows = table.Rows.Select(r => new Dictionary<string, object?>(r, StringComparer.OrdinalIgnoreCase)).ToList();
            rows.RemoveAll(r => rewritten.ContainsKey(Int(r.GetValueOrDefault("ObjectId"))) || droppedIds.Contains(Int(r.GetValueOrDefault("ObjectId"))));
            foreach (var (id, queryRows) in rewritten)
            {
                rows.AddRange(queryRows.Select(r => AccessQueries.Values(r with { ObjectId = id })));
            }

            RewriteSystemTable(table.Definition, rows);
        }

        return changed;
    }

    /// <summary>
    /// True when a query's new rows say what its stored rows say: LvExtra counts only for text parameters (Jet leaves leftovers in it elsewhere), and a
    /// deletion's row of * is the same as none (Jet shows both as DELETE *).
    /// </summary>
    internal static bool SameRows(IEnumerable<QueryRow> written, IEnumerable<QueryRow> stored)
    {
        static string Key(QueryRow r) =>
            string.Join('\u0001', r.Attribute, r.Expression?.Trim(), r.Flag, r.Name1, r.Name2, r.Order, r.Attribute == AccessQueries.ParameterAttribute && r.Flag == 10 ? r.Extra : null);

        static List<string> Keys(IEnumerable<QueryRow> rows)
        {
            var list = rows.ToList();
            var deletes = list.Any(r => r.Attribute == AccessQueries.TypeAttribute && r.Flag == (short)AccessQueryType.Delete);
            return list.Where(r => !(deletes && r.Attribute == AccessQueries.FlagAttribute && r.Flag == 1)).Select(Key).Order(StringComparer.Ordinal).ToList();
        }

        return Keys(written).SequenceEqual(Keys(stored));
    }

    /// <summary>A system table written again with its own definition (columns, indexes and type unchanged) and the given rows.</summary>
    private void RewriteSystemTable(TableDefinition definition, List<Dictionary<string, object?>> rows)
    {
        ReleaseTablePages(definition);
        var columns = definition.Columns.Select(column => new WriteColumn
        {
            Name = column.Name,
            Type = column.Type,
            Number = column.Number,
            VariableIndex = column.VariableIndex,
            FixedOffset = column.FixedOffset,
            Length = column.Length,
            Flags = column.Flags,
            ExtendedFlags = column.ExtendedFlags,
            Precision = column.Precision,
            Scale = column.Scale,
            Misc = column.Definition.AsSpan(11, 4).ToArray(),
        }).ToList();
        var plan = new TablePlan
        {
            Name = string.Empty,
            OriginalPage = definition.Page,
            TdefPage = definition.Page,
            TableType = definition.TableType,
            Columns = columns,
            Rows = rows.Select(r => columns.Select(c => r.GetValueOrDefault(c.Name)).ToArray()).ToList(),
            ComplexAutoNumber = definition.NextComplexAutoNumber,
            LastAutoNumber = definition.LastAutoNumber,
        };
        foreach (var real in definition.RealIndexes)
        {
            plan.RealIndexes.Add(new PlannedRealIndex
            {
                Number = real.Number,
                Flags = real.Flags,
                Columns = real.Columns.Select(c => (columns.First(col => col.Number == c.Column), !c.Descending)).ToList(),
            });
        }

        foreach (var logical in definition.LogicalIndexes)
        {
            plan.LogicalIndexes.Add(new PlannedLogicalIndex
            {
                Name = logical.Name,
                Number = logical.Number,
                Real = plan.RealIndexes.First(r => r.Number == logical.RealIndex),
                Type = logical.Type,
                Raw = logical.Raw,
            });
        }

        WriteContent(plan);
        WriteDefinition(plan);
    }

    // ------------------------------------------------------------------------------------------------------------ global usage map

    /// <summary>
    /// The global usage map (page 1, row 0) marks FREE pages: new pages are taken out, released ones put in. An inline map that cannot reach the new
    /// end of the file becomes a reference map (like Access does for larger files).
    /// </summary>
    private void UpdateGlobalUsageMap()
    {
        var (start, end, _) = _file.RowBounds(1, 0);
        var row = _file.Page(1).Slice(start, end - start);
        var pageCount = _file.PageCount;
        if (row[0] == UsageMap.Inline)
        {
            var first = BinaryPrimitives.ReadInt32LittleEndian(row[1..]);
            var bits = (row.Length - 5) * 8;
            if (first == 0 && pageCount <= bits)
            {
                for (var page = 0; page < bits; page++)
                {
                    bool free;
                    if (page >= pageCount || _pages.Released.Contains(page))
                    {
                        free = true; // beyond the end, or released now
                    }
                    else if (_pages.Allocated.Contains(page))
                    {
                        free = false;
                    }
                    else
                    {
                        free = page < _base.File.PageCount && IsFreeInline(row, page);
                    }

                    SetBit(row[5..], page, free);
                }

                return;
            }

            // promote: every page that is not free, read from the old map
            var freePages = new HashSet<int>();
            for (var page = 0; page < bits; page++)
            {
                if (IsFreeInline(row, page) && page + first < _base.File.PageCount)
                {
                    freePages.Add(page + first);
                }
            }

            WriteReferenceGlobal(row, freePages, pageCount);
            return;
        }

        var freeNow = UsageMap.Pages(_base.File, AccessFile.MakePointer(1, 0)).Where(p => p < _base.File.PageCount).ToHashSet();
        WriteReferenceGlobal(row, freeNow, pageCount);
    }

    private static bool IsFreeInline(ReadOnlySpan<byte> row, int bit) => (row[5 + bit / 8] & (1 << (bit % 8))) != 0;

    private static void SetBit(Span<byte> bits, int index, bool value)
    {
        if (value)
        {
            bits[index / 8] |= (byte)(1 << (index % 8));
        }
        else
        {
            bits[index / 8] &= (byte)~(1 << (index % 8));
        }
    }

    private void WriteReferenceGlobal(Span<byte> row, HashSet<int> oldFree, int pageCount)
    {
        foreach (var page in _pages.Allocated)
        {
            oldFree.Remove(page);
        }

        foreach (var page in _pages.Released)
        {
            oldFree.Add(page);
        }

        // the bitmap pages themselves are allocated now (and are in use)
        var perPage = (_file.PageSize - 4) * 8;
        var needed = (pageCount + 64) / perPage + 1;
        var existing = new List<int>();
        if (row[0] == UsageMap.Reference)
        {
            for (var at = 1; at + 4 <= row.Length; at += 4)
            {
                existing.Add(BinaryPrimitives.ReadInt32LittleEndian(row[at..]));
            }
        }

        var maps = new List<int>();
        for (var index = 0; index < needed && index < (row.Length - 1) / 4; index++)
        {
            var page = index < existing.Count && existing[index] > 0 ? existing[index] : _pages.Allocate();
            maps.Add(page);
        }

        var total = _file.PageCount;
        row.Clear();
        row[0] = UsageMap.Reference;
        for (var index = 0; index < maps.Count; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(row[(1 + index * 4)..], maps[index]);
            var bitmap = _file.Page(maps[index]);
            bitmap.Clear();
            bitmap[0] = 0x05;
            bitmap[1] = 0x01;
            for (var bit = 0; bit < perPage; bit++)
            {
                var page = index * perPage + bit;
                var free = page >= total ? true : oldFree.Contains(page) && !maps.Contains(page);
                if (free)
                {
                    bitmap[4 + bit / 8] |= (byte)(1 << (bit % 8));
                }
            }
        }
    }
}
