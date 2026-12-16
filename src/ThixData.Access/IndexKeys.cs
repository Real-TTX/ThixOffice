using System.Buffers.Binary;
using System.Numerics;

namespace ThixData.Access;

/// <summary>
/// The bytes of index entries (big endian, comparable as unsigned bytes): per column a flag (null: 00 ascending / FF descending; else 7F / 80) and
/// the value – integers with the sign bit flipped, floating point numbers sortable, Ja/Nein as one byte, text by the sort order's codes, GUIDs and
/// binary in 8-byte segments; a descending column inverts its bytes. After Jackcess's IndexData column descriptors (Apache License 2.0).
/// </summary>
internal static class IndexKeys
{
    private const byte AscendingStart = 0x7F;
    private const byte AscendingNull = 0x00;
    private const byte DescendingStart = 0x80;
    private const byte DescendingNull = 0xFF;

    /// <summary>The key of a row for an index: its columns' values in order.</summary>
    public static byte[] Key(IReadOnlyList<(WriteColumn Column, bool Ascending)> columns, Func<WriteColumn, object?> value, bool legacyNumeric)
    {
        var output = new List<byte>(32);
        foreach (var (column, ascending) in columns)
        {
            Write(column, value(column), ascending, legacyNumeric, output);
        }

        return output.ToArray();
    }

    private static void Write(WriteColumn column, object? value, bool ascending, bool legacyNumeric, List<byte> output)
    {
        if (column.Type == AccessType.Boolean)
        {
            output.Add(ascending ? AscendingStart : DescendingStart);
            var flag = value is true;
            output.Add(ascending ? (flag ? (byte)0x00 : (byte)0xFF) : (flag ? (byte)0xFF : (byte)0x00));
            return;
        }

        if (value is null)
        {
            output.Add(ascending ? AscendingNull : DescendingNull);
            return;
        }

        output.Add(ascending ? AscendingStart : DescendingStart);
        switch (column.Type)
        {
            case AccessType.Byte:
                AddFlipped(output, [Convert.ToByte(value, System.Globalization.CultureInfo.InvariantCulture)], flipFirstBit: false, flipAll: !ascending);
                break;
            case AccessType.Integer:
                var shortBytes = new byte[2];
                BinaryPrimitives.WriteInt16BigEndian(shortBytes, Convert.ToInt16(value, System.Globalization.CultureInfo.InvariantCulture));
                AddFlipped(output, shortBytes, flipFirstBit: true, flipAll: !ascending);
                break;
            case AccessType.Long or AccessType.Complex:
                var intBytes = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(intBytes, value is AccessComplexValue complex ? complex.Id : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture));
                AddFlipped(output, intBytes, flipFirstBit: true, flipAll: !ascending);
                break;
            case AccessType.BigInt:
                var longBytes = new byte[8];
                BinaryPrimitives.WriteInt64BigEndian(longBytes, Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture));
                AddFlipped(output, longBytes, flipFirstBit: true, flipAll: !ascending);
                break;
            case AccessType.Money:
                var moneyBytes = new byte[8];
                BinaryPrimitives.WriteInt64BigEndian(moneyBytes, RowEncoder.MoneyUnits(value));
                AddFlipped(output, moneyBytes, flipFirstBit: true, flipAll: !ascending);
                break;
            case AccessType.Single:
                var singleBytes = new byte[4];
                BinaryPrimitives.WriteSingleBigEndian(singleBytes, Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture));
                AddFloating(output, singleBytes, ascending);
                break;
            case AccessType.Double:
                var doubleBytes = new byte[8];
                BinaryPrimitives.WriteDoubleBigEndian(doubleBytes, Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture));
                AddFloating(output, doubleBytes, ascending);
                break;
            case AccessType.DateTime:
                var dateBytes = new byte[8];
                BinaryPrimitives.WriteDoubleBigEndian(dateBytes, RowEncoder.Serial(value));
                AddFloating(output, dateBytes, ascending);
                break;
            case AccessType.Numeric:
                var numeric = NumericBigEndian(Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture), column.Scale);
                var negative = (numeric[0] & 0x80) != 0;
                if (legacyNumeric)
                {
                    // Jet 4: ascending = sign byte FF / 00 and a negative number's bytes flipped; descending = all of that flipped (read from
                    // indexes Jet 4.0 built itself – Jackcess's legacy rule differs for descending keys and Jet then misses entries)
                    if (negative)
                    {
                        Invert(numeric, 0, numeric.Length);
                    }

                    numeric[0] = negative ? (byte)0x00 : (byte)0xFF;
                    if (!ascending)
                    {
                        Invert(numeric, 0, numeric.Length);
                    }
                }
                else
                {
                    numeric[0] = 0xFF;
                    if (negative == ascending)
                    {
                        Invert(numeric, 0, numeric.Length);
                    }
                }

                output.AddRange(numeric);
                break;
            case AccessType.Text or AccessType.Memo:
                (column.SortVersion == 1 ? IndexCodes.General : IndexCodes.Legacy).Write(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty, output, ascending);
                break;
            case AccessType.Guid:
                var guid = value is Guid g ? g : Guid.Parse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!);
                WriteBinary(Convert.FromHexString(guid.ToString("N")), ascending, output);
                break;
            case AccessType.Binary:
                WriteBinary(value as byte[] ?? [], ascending, output);
                break;
            default:
                throw new InvalidDataException(T($"Ein Index über das Feld „{column.Name}“ ({column.Type}) kann ThixData nicht schreiben.", $"ThixData can’t write an index on the field “{column.Name}” ({column.Type})."));
        }
    }

    private static void AddFlipped(List<byte> output, byte[] bytes, bool flipFirstBit, bool flipAll)
    {
        if (flipFirstBit)
        {
            bytes[0] ^= 0x80;
        }

        if (flipAll)
        {
            Invert(bytes, 0, bytes.Length);
        }

        output.AddRange(bytes);
    }

    private static void AddFloating(List<byte> output, byte[] bytes, bool ascending)
    {
        var negative = (bytes[0] & 0x80) != 0;
        if (!negative)
        {
            bytes[0] ^= 0x80;
        }

        if (negative == ascending)
        {
            Invert(bytes, 0, bytes.Length);
        }

        output.AddRange(bytes);
    }

    private static void Invert(byte[] bytes, int start, int length)
    {
        for (var index = start; index < start + length; index++)
        {
            bytes[index] = (byte)~bytes[index];
        }
    }

    /// <summary>A Dezimal as Jackcess writes it big endian: a sign byte (80 negative), then the unscaled value in 16 bytes.</summary>
    internal static byte[] NumericBigEndian(decimal value, int scale)
    {
        var scaled = decimal.Round(value, Math.Clamp(scale, 0, 28), MidpointRounding.AwayFromZero);
        var unscaled = new BigInteger(Math.Abs(scaled) * Pow10(scale));
        var bytes = new byte[17];
        bytes[0] = scaled < 0 ? (byte)0x80 : (byte)0x00;
        var magnitude = unscaled.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (magnitude.Length > 16)
        {
            throw new InvalidDataException(T("Die Dezimalzahl ist zu groß für das Feld.", "The decimal number is too large for the field."));
        }

        magnitude.CopyTo(bytes, 17 - magnitude.Length);
        return bytes;
    }

    private static decimal Pow10(int scale)
    {
        var result = 1m;
        for (var index = 0; index < scale; index++)
        {
            result *= 10;
        }

        return result;
    }

    /// <summary>Binary in 8-byte segments with a length byte (9 = more follows); descending inverts all but the intermediate 9s.</summary>
    private static void WriteBinary(byte[] value, bool ascending, List<byte> output)
    {
        var position = 0;
        var remaining = value.Length;
        var segment = new byte[9];
        while (remaining > 8)
        {
            Array.Copy(value, position, segment, 0, 8);
            if (!ascending)
            {
                Invert(segment, 0, 8);
            }

            segment[8] = 9;
            output.AddRange(segment);
            position += 8;
            remaining -= 8;
        }

        if (remaining > 0)
        {
            Array.Clear(segment);
            Array.Copy(value, position, segment, 0, remaining);
            segment[8] = (byte)remaining;
            if (!ascending)
            {
                Invert(segment, 0, 9);
            }

            output.AddRange(segment);
        }
    }
}
