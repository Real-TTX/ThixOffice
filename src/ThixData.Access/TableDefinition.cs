using System.Buffers.Binary;
using System.Text;

namespace ThixData.Access;

/// <summary>A physical index of a table definition: its columns, its usage map, its root page, its flags.</summary>
internal sealed record RealIndex(int Number, IReadOnlyList<(int Column, bool Descending)> Columns, uint UsageMap, int RootPage, byte Flags, byte[] Raw, int RowCount)
{
    public bool IsUnique => (Flags & 0x01) != 0;

    public bool IgnoreNulls => (Flags & 0x02) != 0;

    public bool IsRequired => (Flags & 0x08) != 0;
}

/// <summary>A logical index: its name, the physical index, its type and the relationship it belongs to.</summary>
internal sealed record LogicalIndex(string Name, int Number, int RealIndex, byte Type, int RelatedIndex, int RelatedTablePage, bool CascadeUpdates, bool CascadeDeletes, byte[] Raw)
{
    public bool IsPrimary => Type == 0x01;

    public bool IsForeignKeyReference => Type == 0x02;
}

/// <summary>
/// A table definition (TDEF) of Jet 4 / ACE read from its pages: the row count, the next AutoWert, the columns (25 bytes each) and their names,
/// the physical and logical indexes, the usage maps of the table and of its long-value columns. Offsets as in mdbtools' and Jackcess's notes.
/// </summary>
internal sealed class TableDefinition
{
    public const int ColumnSize = 25;
    public const int RealIndexSize = 52;
    public const int LogicalIndexSize = 28;
    public const int RealIndexHeaderSize = 12;

    private TableDefinition()
    {
    }

    public int Page { get; private init; }

    /// <summary>The bytes of the definition as one buffer (the continuation pages' bytes after their 8-byte header appended).</summary>
    public byte[] Bytes { get; private init; } = [];

    public IReadOnlyList<int> Pages { get; private init; } = [];

    public int RowCount { get; private init; }

    /// <summary>The last AutoWert handed out (the next row gets one more).</summary>
    public int LastAutoNumber { get; private init; }

    public int NextComplexAutoNumber { get; private init; }

    public byte TableType { get; private init; }

    public int MaxColumns { get; private init; }

    public int VariableColumnCount { get; private init; }

    public uint UsedPages { get; private init; }

    public uint FreePages { get; private init; }

    /// <summary>The columns in the order of the definition (Access shows them by <see cref="AccessColumn.DisplayIndex"/>).</summary>
    public List<AccessColumn> Columns { get; private init; } = [];

    public List<RealIndex> RealIndexes { get; private init; } = [];

    public List<LogicalIndex> LogicalIndexes { get; private init; } = [];

    /// <summary>The usage maps of long-value columns (column number → used, free).</summary>
    public List<(int Column, uint Used, uint Free)> ColumnUsageMaps { get; private init; } = [];

    /// <summary>The bytes after the column usage maps (kept).</summary>
    public byte[] Trailer { get; private init; } = [];

    public static TableDefinition Read(AccessFile file, int page)
    {
        if (file.IsJet3)
        {
            throw new InvalidDataException(T("Access-97-Datenbanken (Jet 3) öffnet ThixData noch nicht. Speichern Sie sie in Access als Access-2000-Datenbank.", "ThixData doesn’t open Access 97 databases (Jet 3) yet. Save them in Access as an Access 2000 database."));
        }

        var first = file.Page(page);
        if (first[0] != 0x02)
        {
            throw new InvalidDataException(T($"Die Access-Datei ist beschädigt (Seite {page} ist keine Tabellendefinition).", $"The Access file is damaged (page {page} is not a table definition)."));
        }

        var buffer = new List<byte>(first.ToArray());
        var pages = new List<int> { page };
        var next = BinaryPrimitives.ReadInt32LittleEndian(first[4..]);
        while (next != 0)
        {
            if (pages.Contains(next) || pages.Count > 1000)
            {
                throw new InvalidDataException(T("Die Access-Datei ist beschädigt (Tabellendefinition im Kreis).", "The Access file is damaged (circular table definition)."));
            }

            var continuation = file.Page(next);
            if (continuation[0] != 0x02)
            {
                throw new InvalidDataException(T("Die Access-Datei ist beschädigt (Fortsetzung der Tabellendefinition fehlt).", "The Access file is damaged (the continuation of the table definition is missing)."));
            }

            pages.Add(next);
            buffer.AddRange(continuation[8..].ToArray());
            next = BinaryPrimitives.ReadInt32LittleEndian(continuation[4..]);
        }

        var bytes = buffer.ToArray();
        var span = bytes.AsSpan();
        int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));
        int Short(int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));

        var columnCount = Short(0x2D);
        var logicalCount = Int(0x2F);
        var realCount = Int(0x33);
        if (columnCount > 4096 || logicalCount > 1024 || realCount > 1024 || logicalCount < 0 || realCount < 0)
        {
            throw new InvalidDataException(T("Die Access-Datei ist beschädigt (Tabellendefinition unlesbar).", "The Access file is damaged (unreadable table definition)."));
        }

        var at = 0x3F;
        var realRowCounts = new List<int>();
        for (var index = 0; index < realCount; index++)
        {
            realRowCounts.Add(Int(at + 4));
            at += RealIndexHeaderSize;
        }

        var definitions = new List<byte[]>();
        for (var index = 0; index < columnCount; index++)
        {
            definitions.Add(span.Slice(at, ColumnSize).ToArray());
            at += ColumnSize;
        }

        var columns = new List<AccessColumn>();
        foreach (var definition in definitions)
        {
            var length = Short(at);
            columns.Add(new AccessColumn(Encoding.Unicode.GetString(span.Slice(at + 2, length)), definition));
            at += 2 + length;
        }

        var realIndexes = new List<RealIndex>();
        for (var index = 0; index < realCount; index++)
        {
            var raw = span.Slice(at, RealIndexSize).ToArray();
            var indexColumns = new List<(int, bool)>();
            for (var slot = 0; slot < 10; slot++)
            {
                var column = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(4 + slot * 3));
                if (column == 0xFFFF)
                {
                    continue;
                }

                indexColumns.Add((column, raw[4 + slot * 3 + 2] != 0x01));
            }

            realIndexes.Add(new RealIndex(index, indexColumns, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0x22)), BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(0x26)),
                raw[0x2E], raw, realRowCounts[index]));
            at += RealIndexSize;
        }

        var logical = new List<(byte[] Raw, int Number, int Real, byte RelType, int RelIndex, int RelPage, bool Up, bool Del, byte Type)>();
        for (var index = 0; index < logicalCount; index++)
        {
            var raw = span.Slice(at, LogicalIndexSize).ToArray();
            logical.Add((raw, BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4)), BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(8)), raw[0x0C],
                BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(0x0D)), BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(0x11)), raw[0x15] != 0, raw[0x16] != 0, raw[0x17]));
            at += LogicalIndexSize;
        }

        var logicalIndexes = new List<LogicalIndex>();
        foreach (var entry in logical)
        {
            var length = Short(at);
            var name = Encoding.Unicode.GetString(span.Slice(at + 2, length));
            at += 2 + length;
            logicalIndexes.Add(new LogicalIndex(name, entry.Number, entry.Real, entry.Type, entry.RelIndex, entry.RelPage, entry.Up, entry.Del, entry.Raw));
        }

        var columnMaps = new List<(int, uint, uint)>();
        while (at + 2 <= span.Length)
        {
            var column = Short(at);
            if (column == 0xFFFF)
            {
                at += 2;
                break;
            }

            if (at + 10 > span.Length)
            {
                break;
            }

            columnMaps.Add((column, BinaryPrimitives.ReadUInt32LittleEndian(span[(at + 2)..]), BinaryPrimitives.ReadUInt32LittleEndian(span[(at + 6)..])));
            at += 10;
        }

        var declaredLength = Int(0x08);
        var end = Math.Clamp(declaredLength + 8, at, span.Length);
        return new TableDefinition
        {
            Page = page,
            Bytes = bytes,
            Pages = pages,
            RowCount = Int(0x10),
            LastAutoNumber = Int(0x14),
            NextComplexAutoNumber = Int(0x1C),
            TableType = span[0x28],
            MaxColumns = Short(0x29),
            VariableColumnCount = Short(0x2B),
            UsedPages = (uint)Int(0x37),
            FreePages = (uint)Int(0x3B),
            Columns = columns,
            RealIndexes = realIndexes,
            LogicalIndexes = logicalIndexes,
            ColumnUsageMaps = columnMaps,
            Trailer = span[at..end].ToArray(),
        };
    }
}
