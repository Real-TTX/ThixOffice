using System.Buffers.Binary;
using System.Text;

namespace ThixData.Access;

/// <summary>
/// Rows of Jet 4 / ACE: the column count (2 bytes), the fixed columns at their offsets, the variable columns, then from the end backwards the
/// null mask (a bit per column number: 1 = has a value; a Ja/Nein value IS its bit), the count of variable columns, their offsets and the end
/// of the data. Memo and OLE values are 12-byte references to long values (inline, on one other page, or a chain of pages).
/// </summary>
internal static class RowCodec
{
    public const int LongValueHeader = 12;
    public const uint LongValueInline = 0x80000000;
    public const uint LongValueSinglePage = 0x40000000;
    public const uint LongValueLengthMask = 0x3FFFFFFF;

    /// <summary>The values of a row in the order of <paramref name="columns"/>.</summary>
    public static object?[] Decode(AccessFile file, ReadOnlySpan<byte> row, IReadOnlyList<AccessColumn> columns)
    {
        var values = new object?[columns.Count];
        if (row.Length < 2)
        {
            return values;
        }

        var columnCount = BinaryPrimitives.ReadUInt16LittleEndian(row);
        var maskLength = (columnCount + 7) / 8;
        if (row.Length < 2 + maskLength + 2)
        {
            throw new InvalidDataException(T("Die Access-Datei ist beschädigt (Datensatz zu kurz).", "The Access file is damaged (record too short)."));
        }

        var mask = row[(row.Length - maskLength)..];
        var variableCount = BinaryPrimitives.ReadUInt16LittleEndian(row[(row.Length - maskLength - 2)..]);

        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];
            var number = column.Number;
            var present = number < columnCount && (mask[number / 8] & (1 << (number % 8))) != 0;
            if (column.Type == AccessType.Boolean)
            {
                values[index] = present;
                continue;
            }

            if (!present)
            {
                continue;
            }

            ReadOnlySpan<byte> data;
            if (column.IsFixed)
            {
                var start = 2 + column.FixedOffset;
                var length = FixedLength(column);
                if (start + length > row.Length)
                {
                    continue;
                }

                data = row.Slice(start, length);
            }
            else
            {
                var slot = column.VariableIndex;
                if (slot >= variableCount)
                {
                    continue;
                }

                var start = VariableOffset(row, maskLength, slot);
                var end = VariableOffset(row, maskLength, slot + 1);
                if (start > end || end > row.Length)
                {
                    throw new InvalidDataException(T("Die Access-Datei ist beschädigt (Feldgrenzen).", "The Access file is damaged (field boundaries)."));
                }

                data = row[start..end];
            }

            values[index] = DecodeValue(file, column, data);
        }

        return values;
    }

    private static int VariableOffset(ReadOnlySpan<byte> row, int maskLength, int index) =>
        BinaryPrimitives.ReadUInt16LittleEndian(row[(row.Length - maskLength - 4 - index * 2)..]);

    /// <summary>The length of a fixed column's bytes.</summary>
    public static int FixedLength(AccessColumn column) => column.Type switch
    {
        AccessType.Byte => 1,
        AccessType.Integer => 2,
        AccessType.Long or AccessType.Single or AccessType.Complex => 4,
        AccessType.Money or AccessType.Double or AccessType.DateTime or AccessType.BigInt => 8,
        AccessType.Guid => 16,
        AccessType.Numeric => 17,
        AccessType.ExtendedDateTime => 42,
        _ => column.Length,
    };

    public static object? DecodeValue(AccessFile file, AccessColumn column, ReadOnlySpan<byte> data)
    {
        switch (column.Type)
        {
            case AccessType.Byte:
                return data[0];
            case AccessType.Integer:
                return BinaryPrimitives.ReadInt16LittleEndian(data);
            case AccessType.Long:
                return BinaryPrimitives.ReadInt32LittleEndian(data);
            case AccessType.BigInt:
                return BinaryPrimitives.ReadInt64LittleEndian(data);
            case AccessType.Money:
                return new decimal(BinaryPrimitives.ReadInt64LittleEndian(data)) / 10000m;
            case AccessType.Single:
                return BinaryPrimitives.ReadSingleLittleEndian(data);
            case AccessType.Double:
                return BinaryPrimitives.ReadDoubleLittleEndian(data);
            case AccessType.DateTime:
                return ToDate(BinaryPrimitives.ReadDoubleLittleEndian(data));
            case AccessType.Guid:
                return new Guid(data);
            case AccessType.Numeric:
                return DecodeNumeric(data, column.Scale);
            case AccessType.Complex:
                return new AccessComplexValue(BinaryPrimitives.ReadInt32LittleEndian(data));
            case AccessType.Text:
                return AccessText.Decode(data, file.IsJet3, file.CodePage);
            case AccessType.Binary:
                return data.ToArray();
            case AccessType.Memo:
                return AccessText.Decode(LongValue(file, data), file.IsJet3, file.CodePage);
            case AccessType.Ole:
                return LongValue(file, data);
            case AccessType.ExtendedDateTime:
                return Encoding.ASCII.GetString(data).TrimEnd('\0');
            default:
                return data.ToArray();
        }
    }

    /// <summary>Access's day number as a date (the OLE automation date; out of range values stay numbers).</summary>
    public static object ToDate(double serial) =>
        serial is > -657435.0 and < 2958466.0 ? DateTime.FromOADate(serial) : serial;

    /// <summary>A Dezimal: a sign byte, then 16 bytes – four 32-bit words, the most significant first, each little endian.</summary>
    public static decimal DecodeNumeric(ReadOnlySpan<byte> data, int scale)
    {
        var negative = data[0] != 0;
        var top = BinaryPrimitives.ReadUInt32LittleEndian(data[1..]);
        var high = BinaryPrimitives.ReadUInt32LittleEndian(data[5..]);
        var middle = BinaryPrimitives.ReadUInt32LittleEndian(data[9..]);
        var low = BinaryPrimitives.ReadUInt32LittleEndian(data[13..]);
        if (top != 0)
        {
            throw new InvalidDataException(T("Die Access-Datei enthält eine Dezimalzahl mit mehr als 28 Stellen.", "The Access file contains a decimal number with more than 28 digits."));
        }

        return new decimal((int)low, (int)middle, (int)high, negative, (byte)Math.Clamp(scale, 0, 28));
    }

    /// <summary>The bytes of a long value (memo, OLE) from its 12-byte reference.</summary>
    public static byte[] LongValue(AccessFile file, ReadOnlySpan<byte> reference)
    {
        if (reference.Length < LongValueHeader)
        {
            return reference.ToArray(); // Jet sometimes keeps a very short value without a reference
        }

        var header = BinaryPrimitives.ReadUInt32LittleEndian(reference);
        var length = (int)(header & LongValueLengthMask);
        var kind = header & ~LongValueLengthMask;
        if (kind == LongValueInline)
        {
            return reference.Slice(LongValueHeader, Math.Min(length, reference.Length - LongValueHeader)).ToArray();
        }

        var pointer = BinaryPrimitives.ReadUInt32LittleEndian(reference[4..]);
        if (kind == LongValueSinglePage)
        {
            var (page, row) = AccessFile.Pointer(pointer);
            var bytes = file.Row(page, row);
            return bytes[..Math.Min(length, bytes.Length)].ToArray();
        }

        // a chain of pages: each row starts with the pointer of the next
        var result = new byte[length];
        var filled = 0;
        var hops = 0;
        while (pointer != 0 && filled < length)
        {
            if (++hops > 1_000_000)
            {
                throw new InvalidDataException(T("Die Access-Datei ist beschädigt (Langtext im Kreis).", "The Access file is damaged (circular long text)."));
            }

            var (page, row) = AccessFile.Pointer(pointer);
            var bytes = file.Row(page, row);
            if (bytes.Length < 4)
            {
                break;
            }

            pointer = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            var part = bytes[4..];
            var take = Math.Min(part.Length, length - filled);
            part[..take].CopyTo(result.AsSpan(filled));
            filled += take;
        }

        return filled == length ? result : result[..filled];
    }
}
