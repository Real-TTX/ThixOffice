using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ThixData.Access;

/// <summary>A column as it is written: its place in the row (number, fixed offset, variable index) and its 25-byte definition.</summary>
internal sealed class WriteColumn
{
    public required string Name { get; init; }

    public required AccessType Type { get; init; }

    public int Number { get; set; }

    public int VariableIndex { get; set; }

    public int FixedOffset { get; set; }

    /// <summary>The length field of the definition (text: bytes, i.e. characters × 2).</summary>
    public int Length { get; init; }

    public byte Flags { get; init; }

    public byte ExtendedFlags { get; init; }

    public byte Precision { get; init; }

    public byte Scale { get; init; }

    /// <summary>The 4 bytes at offset 11 (sort order + variant + version, precision/scale, or the complex id).</summary>
    public required byte[] Misc { get; init; }

    public bool IsFixed => (Flags & 0x01) != 0;

    public bool IsLongValue => Type is AccessType.Memo or AccessType.Ole;

    public bool IsCompressed => (ExtendedFlags & 0x01) != 0;

    /// <summary>The version of the text sort order (0: Allgemein – Legacy, 1: Allgemein).</summary>
    public int SortVersion => Misc[3];

    public bool IsAutoNumber => (Flags & 0x44) != 0;

    public static int FixedSize(AccessType type) => type switch
    {
        AccessType.Boolean => 1,
        AccessType.Byte => 1,
        AccessType.Integer => 2,
        AccessType.Long or AccessType.Single or AccessType.Complex => 4,
        AccessType.Money or AccessType.Double or AccessType.DateTime or AccessType.BigInt => 8,
        AccessType.Guid => 16,
        AccessType.Numeric => 17,
        AccessType.ExtendedDateTime => 42,
        _ => 0,
    };

    public static bool IsFixedType(AccessType type) => FixedSize(type) > 0;

    /// <summary>The 25 bytes of the column definition.</summary>
    public byte[] Definition()
    {
        var bytes = new byte[TableDefinition.ColumnSize];
        bytes[0] = (byte)Type;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(1), AccessEditor.MagicTableNumber);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(5), (short)Number);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(7), (short)(IsFixed ? 0 : VariableIndex));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(9), (short)Number);
        Misc.AsSpan(0, 4).CopyTo(bytes.AsSpan(11));
        bytes[15] = Flags;
        bytes[16] = ExtendedFlags;
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(21), (short)(IsFixed && Type != AccessType.Boolean ? FixedOffset : 0));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(23), (short)Length);
        return bytes;
    }
}

/// <summary>The pages of a file being edited: new ones appended, released ones remembered for the global usage map.</summary>
internal sealed class PageAllocator(AccessFile file)
{
    public AccessFile File { get; } = file;

    public HashSet<int> Allocated { get; } = [];

    public HashSet<int> Released { get; } = [];

    public int Allocate()
    {
        var page = File.AppendPages(1);
        Allocated.Add(page);
        return page;
    }

    /// <summary>Releases a page (its bytes are cleared; the global usage map marks it free at the end).</summary>
    public void Release(int page)
    {
        if (page <= 2 || Allocated.Contains(page))
        {
            return;
        }

        File.Page(page).Clear();
        Released.Add(page);
    }
}

/// <summary>Writes rows into data pages of one table (header 14 bytes, offsets from the front, rows from the back, at most 255 rows).</summary>
internal sealed class DataPageWriter(PageAllocator pages, int tdefPage, bool longValues = false)
{
    public const int HeaderSize = 14;
    public const int MaxRowsPerPage = 255;

    private int _current = -1;

    public List<int> Pages { get; } = [];

    /// <summary>Puts a row on a page with room (a new one when needed) and returns where it is.</summary>
    public (int Page, int Row) Add(ReadOnlySpan<byte> row)
    {
        if (_current < 0 || !Fits(_current, row.Length))
        {
            _current = NewPage();
        }

        var page = pages.File.Page(_current);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(page[12..]);
        var end = count == 0 ? pages.File.PageSize : BinaryPrimitives.ReadUInt16LittleEndian(page[(HeaderSize + (count - 1) * 2)..]) & AccessFile.RowOffsetMask;
        var start = end - row.Length;
        row.CopyTo(page[start..]);
        BinaryPrimitives.WriteUInt16LittleEndian(page[(HeaderSize + count * 2)..], (ushort)start);
        BinaryPrimitives.WriteUInt16LittleEndian(page[12..], (ushort)(count + 1));
        var free = BinaryPrimitives.ReadUInt16LittleEndian(page[2..]);
        BinaryPrimitives.WriteUInt16LittleEndian(page[2..], (ushort)(free - row.Length - 2));
        return (_current, count);
    }

    /// <summary>True when a row of <paramref name="length"/> bytes fits on <paramref name="pageNumber"/>.</summary>
    public bool Fits(int pageNumber, int length)
    {
        var page = pages.File.Page(pageNumber);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(page[12..]);
        var free = BinaryPrimitives.ReadUInt16LittleEndian(page[2..]);
        return count < MaxRowsPerPage && length + 2 <= free;
    }

    public int NewPage()
    {
        var number = pages.Allocate();
        var page = pages.File.Page(number);
        page.Clear();
        page[0] = 0x01;
        page[1] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(page[2..], (ushort)(pages.File.PageSize - HeaderSize));
        if (longValues)
        {
            "LVAL"u8.CopyTo(page[4..]);
        }
        else
        {
            BinaryPrimitives.WriteInt32LittleEndian(page[4..], tdefPage);
        }

        Pages.Add(number);
        _current = number;
        return number;
    }
}

/// <summary>Long values (memo, OLE) on "LVAL" pages of their column: one page, or a chain whose rows start with the pointer of the next.</summary>
internal sealed class LongValueWriter(PageAllocator pages)
{
    public const int MaxInline = 64;
    public const int MaxRowSize = 4076;

    private readonly Dictionary<int, DataPageWriter> _columns = [];

    /// <summary>The LVAL pages of each column number.</summary>
    public IReadOnlyDictionary<int, DataPageWriter> Columns => _columns;

    /// <summary>The 12-byte reference (and the inline data when it is short and the row has room).</summary>
    public byte[] Write(int column, byte[] value, int remainingRowLength)
    {
        if (value.Length <= MaxInline && RowCodec.LongValueHeader + value.Length <= remainingRowLength)
        {
            var inline = new byte[RowCodec.LongValueHeader + value.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(inline, (uint)value.Length | RowCodec.LongValueInline);
            value.CopyTo(inline, RowCodec.LongValueHeader);
            return inline;
        }

        if (!_columns.TryGetValue(column, out var writer))
        {
            writer = new DataPageWriter(pages, 0, longValues: true);
            _columns[column] = writer;
        }

        var reference = new byte[RowCodec.LongValueHeader];
        if (value.Length <= MaxRowSize)
        {
            var (page, row) = writer.Add(value);
            BinaryPrimitives.WriteUInt32LittleEndian(reference, (uint)value.Length | RowCodec.LongValueSinglePage);
            BinaryPrimitives.WriteUInt32LittleEndian(reference.AsSpan(4), AccessFile.MakePointer(page, row));
            return reference;
        }

        // a chain: written back to front so each part knows the pointer of the next
        var chunk = MaxRowSize - 4;
        var parts = new List<byte[]>();
        for (var offset = 0; offset < value.Length; offset += chunk)
        {
            parts.Add(value[offset..Math.Min(value.Length, offset + chunk)]);
        }

        // allocate the pages first (one part per page, in order)
        var places = new List<int>();
        foreach (var _ in parts)
        {
            places.Add(writer.NewPage());
        }

        uint next = 0;
        var pointers = new uint[parts.Count];
        for (var index = parts.Count - 1; index >= 0; index--)
        {
            var row = new byte[parts[index].Length + 4];
            BinaryPrimitives.WriteUInt32LittleEndian(row, next);
            parts[index].CopyTo(row, 4);
            var page = pages.File.Page(places[index]);
            var start = pages.File.PageSize - row.Length;
            row.CopyTo(page[start..]);
            BinaryPrimitives.WriteUInt16LittleEndian(page[DataPageWriter.HeaderSize..], (ushort)start);
            BinaryPrimitives.WriteUInt16LittleEndian(page[12..], 1);
            var free = BinaryPrimitives.ReadUInt16LittleEndian(page[2..]);
            BinaryPrimitives.WriteUInt16LittleEndian(page[2..], (ushort)(free - row.Length - 2));
            next = AccessFile.MakePointer(places[index], 0);
            pointers[index] = next;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(reference, (uint)value.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(reference.AsSpan(4), pointers[0]);
        return reference;
    }
}

/// <summary>Turns CLR values into the bytes of a row (the inverse of <see cref="RowCodec"/>).</summary>
internal static class RowEncoder
{
    public const int MaxRowSize = 4060;

    public static byte[] Encode(IReadOnlyList<WriteColumn> columns, object?[] values, LongValueWriter longValues, AccessFile file)
    {
        var columnCount = columns.Count == 0 ? 0 : columns.Max(c => c.Number) + 1;
        var mask = new byte[(columnCount + 7) / 8];
        var fixedEnd = 0;
        foreach (var column in columns.Where(c => c.IsFixed))
        {
            fixedEnd = Math.Max(fixedEnd, (column.Type == AccessType.Boolean ? 0 : column.FixedOffset) + (column.Type == AccessType.Boolean ? 1 : WriteColumn.FixedSize(column.Type)));
        }

        var row = new List<byte>(64);
        row.Add((byte)columnCount);
        row.Add((byte)(columnCount >> 8));
        var fixedData = new byte[fixedEnd];
        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];
            if (!column.IsFixed)
            {
                continue;
            }

            var value = values[index];
            if (column.Type == AccessType.Boolean)
            {
                if (value is true)
                {
                    mask[column.Number / 8] |= (byte)(1 << (column.Number % 8));
                }

                continue;
            }

            if (value is null)
            {
                continue;
            }

            mask[column.Number / 8] |= (byte)(1 << (column.Number % 8));
            FixedValue(column, value).CopyTo(fixedData, column.FixedOffset);
        }

        row.AddRange(fixedData);
        var variable = columns.Select((column, index) => (column, index)).Where(p => !p.column.IsFixed).OrderBy(p => p.column.VariableIndex).ToList();
        var variableCount = variable.Count == 0 ? 0 : variable.Max(p => p.column.VariableIndex) + 1;
        if (variableCount > 0)
        {
            var trailer = mask.Length + 4 + variableCount * 2;
            var room = MaxRowSize - row.Count - trailer - variable.Count(p => p.column.IsLongValue && values[p.index] is not null) * RowCodec.LongValueHeader;
            var offsets = new int[variableCount];
            var slot = 0;
            foreach (var (column, index) in variable)
            {
                var offset = row.Count;
                var value = values[index];
                if (value is not null)
                {
                    mask[column.Number / 8] |= (byte)(1 << (column.Number % 8));
                    byte[] data;
                    if (column.IsLongValue)
                    {
                        var raw = column.Type == AccessType.Memo ? AccessText.Encode(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, column.IsCompressed) : value as byte[] ?? [];
                        data = longValues.Write(column.Number, raw, room);
                        room += RowCodec.LongValueHeader;
                    }
                    else
                    {
                        data = VariableValue(column, value);
                    }

                    room -= data.Length;
                    row.AddRange(data);
                }

                while (slot <= column.VariableIndex)
                {
                    offsets[slot++] = offset;
                }
            }

            while (slot < variableCount)
            {
                offsets[slot++] = row.Count;
            }

            var eod = row.Count;
            AddShort(row, eod);
            for (var index = variableCount - 1; index >= 0; index--)
            {
                AddShort(row, offsets[index]);
            }

            AddShort(row, variableCount);
        }

        row.AddRange(mask);
        if (row.Count > MaxRowSize)
        {
            throw new InvalidDataException($"Ein Datensatz ist zu groß für Access ({row.Count} Bytes, höchstens {MaxRowSize}).");
        }

        return row.ToArray();
    }

    private static void AddShort(List<byte> row, int value)
    {
        row.Add((byte)value);
        row.Add((byte)(value >> 8));
    }

    /// <summary>A Währung in ten-thousandths.</summary>
    public static long MoneyUnits(object value) => (long)decimal.Round(Convert.ToDecimal(value, CultureInfo.InvariantCulture) * 10000m, 0, MidpointRounding.ToEven);

    /// <summary>A date as Access's day number.</summary>
    public static double Serial(object value) => value switch
    {
        DateTime date => date.ToOADate(),
        double serial => serial,
        _ => Convert.ToDouble(value, CultureInfo.InvariantCulture),
    };

    public static byte[] FixedValue(WriteColumn column, object value)
    {
        var bytes = new byte[WriteColumn.FixedSize(column.Type)];
        switch (column.Type)
        {
            case AccessType.Byte:
                bytes[0] = Convert.ToByte(value, CultureInfo.InvariantCulture);
                break;
            case AccessType.Integer:
                BinaryPrimitives.WriteInt16LittleEndian(bytes, Convert.ToInt16(value, CultureInfo.InvariantCulture));
                break;
            case AccessType.Long:
                BinaryPrimitives.WriteInt32LittleEndian(bytes, Convert.ToInt32(value, CultureInfo.InvariantCulture));
                break;
            case AccessType.Complex:
                BinaryPrimitives.WriteInt32LittleEndian(bytes, value is AccessComplexValue complex ? complex.Id : Convert.ToInt32(value, CultureInfo.InvariantCulture));
                break;
            case AccessType.BigInt:
                BinaryPrimitives.WriteInt64LittleEndian(bytes, Convert.ToInt64(value, CultureInfo.InvariantCulture));
                break;
            case AccessType.Money:
                BinaryPrimitives.WriteInt64LittleEndian(bytes, MoneyUnits(value));
                break;
            case AccessType.Single:
                BinaryPrimitives.WriteSingleLittleEndian(bytes, Convert.ToSingle(value, CultureInfo.InvariantCulture));
                break;
            case AccessType.Double:
                BinaryPrimitives.WriteDoubleLittleEndian(bytes, Convert.ToDouble(value, CultureInfo.InvariantCulture));
                break;
            case AccessType.DateTime:
                BinaryPrimitives.WriteDoubleLittleEndian(bytes, Serial(value));
                break;
            case AccessType.Guid:
                (value is Guid guid ? guid : Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!)).TryWriteBytes(bytes);
                break;
            case AccessType.Numeric:
                // the file's order: a sign byte, then four 32-bit words most significant first, each little endian
                var bigEndian = IndexKeys.NumericBigEndian(Convert.ToDecimal(value, CultureInfo.InvariantCulture), column.Scale);
                bytes[0] = bigEndian[0];
                for (var word = 0; word < 4; word++)
                {
                    for (var b = 0; b < 4; b++)
                    {
                        bytes[1 + word * 4 + b] = bigEndian[1 + word * 4 + 3 - b];
                    }
                }

                break;
            case AccessType.ExtendedDateTime:
                Encoding.ASCII.GetBytes(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty).AsSpan(0, Math.Min(42, (Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty).Length)).CopyTo(bytes);
                break;
            default:
                if (value is byte[] raw)
                {
                    raw.AsSpan(0, Math.Min(raw.Length, bytes.Length)).CopyTo(bytes);
                }

                break;
        }

        return bytes;
    }

    private static byte[] VariableValue(WriteColumn column, object value) => column.Type switch
    {
        AccessType.Text => AccessText.Encode(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, column.IsCompressed),
        _ => value as byte[] ?? Encoding.Unicode.GetBytes(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
    };
}

/// <summary>The usage map rows of a table and its indexes: inline (a start page + 64 bytes of bits) or reference (pages of bits).</summary>
internal static class UsageMapWriter
{
    public const int RowLength = 69;
    public const int InlineBytes = RowLength - 5;
    public const int InlinePages = InlineBytes * 8;

    /// <summary>A map row of <paramref name="pages"/>: inline when they fit in one window, else a reference map with new bitmap pages.</summary>
    public static byte[] Row(IReadOnlyCollection<int> pages, PageAllocator allocator, bool forceReference = false)
    {
        var row = new byte[RowLength];
        if (!forceReference && (pages.Count == 0 || pages.Max() - pages.Min() < InlinePages))
        {
            var start = pages.Count == 0 ? 0 : pages.Min();
            row[0] = UsageMap.Inline;
            BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(1), start);
            foreach (var page in pages)
            {
                var bit = page - start;
                row[5 + bit / 8] |= (byte)(1 << (bit % 8));
            }

            return row;
        }

        row[0] = UsageMap.Reference;
        var perPage = (allocator.File.PageSize - 4) * 8;
        foreach (var group in pages.GroupBy(page => page / perPage))
        {
            if (group.Key >= (RowLength - 1) / 4)
            {
                throw new InvalidDataException("Die Access-Datei wird zu groß (mehr als 2 GB).");
            }

            var mapPage = allocator.Allocate();
            var bytes = allocator.File.Page(mapPage);
            bytes.Clear();
            bytes[0] = 0x05;
            bytes[1] = 0x01;
            foreach (var page in group)
            {
                var bit = page - group.Key * perPage;
                bytes[4 + bit / 8] |= (byte)(1 << (bit % 8));
            }

            BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(1 + group.Key * 4), mapPage);
        }

        return row;
    }
}

/// <summary>The B-tree of one index: leaf pages of sorted entries (key + row pointer), node pages above them, the root at the top.</summary>
internal static class IndexBuilder
{
    public const int EntryMaskOffset = 27;
    public const int EntryMaskSize = 453;
    public const int EntriesStart = EntryMaskOffset + EntryMaskSize;

    public sealed record Entry(byte[] Key, int Page, int Row, int ChildPage = 0);

    /// <summary>Writes the entries (sorted here) and returns the root page and every page of the index.</summary>
    public static (int Root, List<int> Pages) Build(List<Entry> entries, PageAllocator allocator, int tdefPage)
    {
        entries.Sort(Compare);
        var capacity = Math.Min(allocator.File.PageSize - EntriesStart, EntryMaskSize * 8);
        var pages = new List<int>();
        var level = 0;
        var current = Pack(entries, capacity, leaf: true);
        var written = WriteLevel(current, allocator, tdefPage, leaf: true, level, pages);
        while (written.Count > 1)
        {
            level++;
            var parents = written.Select(child => new Entry(child.Last.Key, child.Last.Page, child.Last.Row, child.Page)).ToList();
            current = Pack(parents, capacity, leaf: false);
            written = WriteLevel(current, allocator, tdefPage, leaf: false, level, pages);
        }

        return (written[0].Page, pages);
    }

    private static int Compare(Entry a, Entry b)
    {
        var order = a.Key.AsSpan().SequenceCompareTo(b.Key);
        if (order != 0)
        {
            return order;
        }

        order = a.Page.CompareTo(b.Page);
        return order != 0 ? order : a.Row.CompareTo(b.Row);
    }

    private static int PrefixLength(byte[] first, byte[] last)
    {
        var length = 0;
        var max = Math.Min(first.Length, last.Length);
        while (length < max && first[length] == last[length])
        {
            length++;
        }

        return length;
    }

    private static List<List<Entry>> Pack(List<Entry> entries, int capacity, bool leaf)
    {
        var groups = new List<List<Entry>>();
        var group = new List<Entry>();
        var sizes = 0;
        foreach (var entry in entries)
        {
            var size = entry.Key.Length + (leaf ? 4 : 8);
            if (group.Count > 0)
            {
                var prefix = PrefixLength(group[0].Key, entry.Key);
                var total = sizes + size - group.Count * prefix; // every entry but the first omits the prefix
                if (total > capacity)
                {
                    groups.Add(group);
                    group = [];
                    sizes = 0;
                }
            }

            group.Add(entry);
            sizes += size;
        }

        groups.Add(group);
        return groups;
    }

    private sealed record WrittenPage(int Page, Entry Last);

    private static List<WrittenPage> WriteLevel(List<List<Entry>> groups, PageAllocator allocator, int tdefPage, bool leaf, int level, List<int> pages)
    {
        var numbers = groups.Select(_ => allocator.Allocate()).ToList();
        pages.AddRange(numbers);
        var result = new List<WrittenPage>();
        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index];
            var page = allocator.File.Page(numbers[index]);
            page.Clear();
            page[0] = leaf ? (byte)0x04 : (byte)0x03;
            page[1] = 0x01;
            BinaryPrimitives.WriteInt32LittleEndian(page[4..], tdefPage);
            BinaryPrimitives.WriteInt32LittleEndian(page[12..], index > 0 ? numbers[index - 1] : 0);
            BinaryPrimitives.WriteInt32LittleEndian(page[16..], index < groups.Count - 1 ? numbers[index + 1] : 0);
            // the node at the right edge names its last child as the tail
            BinaryPrimitives.WriteInt32LittleEndian(page[20..], !leaf && index == groups.Count - 1 && group.Count > 0 ? group[^1].ChildPage : 0);
            var prefix = group.Count == 0 ? 0 : PrefixLength(group[0].Key, group[^1].Key);
            BinaryPrimitives.WriteUInt16LittleEndian(page[24..], (ushort)prefix);
            page[26] = (byte)level;
            var position = EntriesStart;
            if (group.Count > 0)
            {
                group[0].Key.AsSpan(0, prefix).CopyTo(page[position..]);
                position += prefix;
            }

            var total = prefix;
            foreach (var entry in group)
            {
                var rest = entry.Key.AsSpan(prefix);
                rest.CopyTo(page[position..]);
                position += rest.Length;
                page[position] = (byte)(entry.Page >> 16);
                page[position + 1] = (byte)(entry.Page >> 8);
                page[position + 2] = (byte)entry.Page;
                page[position + 3] = (byte)entry.Row;
                position += 4;
                if (!leaf)
                {
                    BinaryPrimitives.WriteInt32BigEndian(page[position..], entry.ChildPage);
                    position += 4;
                }

                total += entry.Key.Length + (leaf ? 4 : 8) - prefix;
                page[EntryMaskOffset + total / 8] |= (byte)(1 << (total % 8));
            }

            BinaryPrimitives.WriteUInt16LittleEndian(page[2..], (ushort)(allocator.File.PageSize - position));
            result.Add(new WrittenPage(numbers[index], group.Count > 0 ? group[^1] : new Entry([], 0, 0)));
        }

        return result;
    }
}
