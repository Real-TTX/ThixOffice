using System.Buffers.Binary;
using System.Text;

namespace ThixData.Access;

/// <summary>One property of a property map: its name, its data type and its value.</summary>
public sealed record AccessProperty(string Name, AccessType Type, object? Value, bool IsDdl);

/// <summary>
/// The properties of an object or one of its columns, as MSysObjects.LvProp keeps them (block 0x00: the object's own, 0x01: a column's by name).
/// </summary>
public sealed class AccessPropertyMap(string name, int blockType)
{
    private readonly List<AccessProperty> _properties = [];

    public string Name { get; } = name;

    internal int BlockType { get; } = blockType;

    public IReadOnlyList<AccessProperty> Properties => _properties;

    public AccessProperty? Find(string name) => _properties.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public string? Text(string name) => Find(name)?.Value as string is { Length: > 0 } text ? text : null;

    public long? Number(string name) => Find(name)?.Value switch
    {
        byte b => b,
        short s => s,
        int i => i,
        long l => l,
        _ => null,
    };

    public bool? Bool(string name) => Find(name)?.Value switch
    {
        bool b => b,
        byte b => b != 0,
        short s => s != 0,
        _ => null,
    };

    internal void Add(AccessProperty property) => _properties.Add(property);

    /// <summary>Sets (or removes, for null) a property; a new one gets <paramref name="type"/>.</summary>
    public void Set(string name, AccessType type, object? value)
    {
        var index = _properties.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (value is null || value is string { Length: 0 })
        {
            if (index >= 0)
            {
                _properties.RemoveAt(index);
            }

            return;
        }

        var property = new AccessProperty(index >= 0 ? _properties[index].Name : name, index >= 0 ? _properties[index].Type : type, value, index >= 0 && _properties[index].IsDdl);
        if (index >= 0)
        {
            _properties[index] = property;
        }
        else
        {
            _properties.Add(property);
        }
    }

    public AccessPropertyMap Clone(string? name = null)
    {
        var copy = new AccessPropertyMap(name ?? Name, BlockType);
        copy._properties.AddRange(_properties);
        return copy;
    }
}

/// <summary>Reads and writes the property blob of MSysObjects.LvProp ("MR2\0" + blocks: names, then maps).</summary>
internal static class AccessProperties
{
    private static readonly byte[] Jet4Header = "MR2\0"u8.ToArray();
    private static readonly byte[] Jet3Header = "KKD\0"u8.ToArray();

    public static List<AccessPropertyMap> Read(byte[]? blob, bool jet3)
    {
        var maps = new List<AccessPropertyMap>();
        if (blob is null || blob.Length < 4)
        {
            return maps;
        }

        if (!blob.AsSpan(0, 4).SequenceEqual(jet3 ? Jet3Header : Jet4Header))
        {
            return maps; // a blob ThixData does not know: no properties (it stays as it is unless the table is rewritten)
        }

        var names = new List<string>();
        var at = 4;
        while (at + 6 <= blob.Length)
        {
            var length = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(at));
            var type = BinaryPrimitives.ReadInt16LittleEndian(blob.AsSpan(at + 4));
            var end = at + length;
            if (length < 6 || end > blob.Length)
            {
                break;
            }

            var block = blob.AsSpan(at + 6, length - 6);
            if (type == 0x80)
            {
                var position = 0;
                while (position + 2 <= block.Length)
                {
                    var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(block[position..]);
                    position += 2;
                    names.Add(AccessText.DecodeUncompressed(block.Slice(position, Math.Min(nameLength, block.Length - position)), jet3));
                    position += nameLength;
                }
            }
            else if (type is 0x00 or 0x01)
            {
                maps.Add(ReadMap(block, names, type, jet3));
            }

            at = end;
        }

        return maps;
    }

    private static AccessPropertyMap ReadMap(ReadOnlySpan<byte> block, List<string> names, int type, bool jet3)
    {
        var position = 0;
        var name = string.Empty;
        if (block.Length >= 4)
        {
            var nameBlock = BinaryPrimitives.ReadInt32LittleEndian(block);
            if (nameBlock > 6 && nameBlock <= block.Length)
            {
                var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(block[4..]);
                name = AccessText.DecodeUncompressed(block.Slice(6, Math.Min(nameLength, block.Length - 6)), jet3);
            }

            position = Math.Max(4, nameBlock);
        }

        var map = new AccessPropertyMap(name, type);
        while (position + 8 <= block.Length)
        {
            var valueLength = BinaryPrimitives.ReadUInt16LittleEndian(block[position..]);
            if (valueLength < 8 || position + valueLength > block.Length)
            {
                break;
            }

            var isDdl = block[position + 2] != 0;
            var dataType = (AccessType)block[position + 3];
            var nameIndex = BinaryPrimitives.ReadUInt16LittleEndian(block[(position + 4)..]);
            var size = BinaryPrimitives.ReadUInt16LittleEndian(block[(position + 6)..]);
            var data = block.Slice(position + 8, Math.Min(size, valueLength - 8)).ToArray();
            if (nameIndex < names.Count)
            {
                map.Add(new AccessProperty(names[nameIndex], dataType, Decode(dataType, data, jet3), isDdl));
            }

            position += valueLength;
        }

        return map;
    }

    private static object? Decode(AccessType type, byte[] data, bool jet3) => type switch
    {
        AccessType.Boolean => data.Length > 0 && data[0] != 0,
        AccessType.Byte => data.Length > 0 ? data[0] : (byte)0,
        AccessType.Integer => data.Length >= 2 ? BinaryPrimitives.ReadInt16LittleEndian(data) : (short)0,
        AccessType.Long or AccessType.Complex => data.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(data) : 0,
        AccessType.Double => data.Length >= 8 ? BinaryPrimitives.ReadDoubleLittleEndian(data) : 0d,
        AccessType.Single => data.Length >= 4 ? BinaryPrimitives.ReadSingleLittleEndian(data) : 0f,
        AccessType.DateTime => data.Length >= 8 ? BinaryPrimitives.ReadDoubleLittleEndian(data) : 0d,
        AccessType.Text or AccessType.Memo => AccessText.Decode(data, jet3),
        AccessType.Guid when data.Length == 16 => new Guid(data),
        _ => data,
    };

    /// <summary>The bytes of a property value (the inverse of the reader).</summary>
    private static byte[] Encode(AccessType type, object? value, bool jet3)
    {
        switch (type)
        {
            case AccessType.Boolean:
                return [(byte)(value is true ? 0xFF : 0x00)];
            case AccessType.Byte:
                return [Convert.ToByte(value, System.Globalization.CultureInfo.InvariantCulture)];
            case AccessType.Integer:
                var shortBytes = new byte[2];
                BinaryPrimitives.WriteInt16LittleEndian(shortBytes, Convert.ToInt16(value, System.Globalization.CultureInfo.InvariantCulture));
                return shortBytes;
            case AccessType.Long or AccessType.Complex:
                var intBytes = new byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(intBytes, Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture));
                return intBytes;
            case AccessType.Double or AccessType.DateTime:
                var doubleBytes = new byte[8];
                BinaryPrimitives.WriteDoubleLittleEndian(doubleBytes, Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture));
                return doubleBytes;
            case AccessType.Text or AccessType.Memo:
                return jet3 ? Encoding.Latin1.GetBytes((string)value!) : Encoding.Unicode.GetBytes((string)value!);
            case AccessType.Guid when value is Guid guid:
                return guid.ToByteArray();
            default:
                return value as byte[] ?? [];
        }
    }

    /// <summary>The blob of <paramref name="maps"/> (names collected in the order they are used).</summary>
    public static byte[] Write(IReadOnlyList<AccessPropertyMap> maps, bool jet3)
    {
        var names = new List<string>();
        int NameIndex(string name)
        {
            var index = names.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                return index;
            }

            names.Add(name);
            return names.Count - 1;
        }

        var blocks = new List<byte[]>();
        foreach (var map in maps)
        {
            using var block = new MemoryStream();
            var mapName = jet3 ? Encoding.Latin1.GetBytes(map.Name) : Encoding.Unicode.GetBytes(map.Name);
            WriteInt32(block, mapName.Length + 6);
            WriteInt16(block, mapName.Length);
            block.Write(mapName);
            foreach (var property in map.Properties)
            {
                var data = Encode(property.Type, property.Value, jet3);
                WriteInt16(block, data.Length + 8);
                block.WriteByte((byte)(property.IsDdl ? 1 : 0));
                block.WriteByte((byte)property.Type);
                WriteInt16(block, NameIndex(property.Name));
                WriteInt16(block, data.Length);
                block.Write(data);
            }

            blocks.Add(Block(map.BlockType, block.ToArray()));
        }

        using var namesBlock = new MemoryStream();
        foreach (var name in names)
        {
            var bytes = jet3 ? Encoding.Latin1.GetBytes(name) : Encoding.Unicode.GetBytes(name);
            WriteInt16(namesBlock, bytes.Length);
            namesBlock.Write(bytes);
        }

        using var result = new MemoryStream();
        result.Write(jet3 ? Jet3Header : Jet4Header);
        result.Write(Block(0x80, namesBlock.ToArray()));
        foreach (var block in blocks)
        {
            result.Write(block);
        }

        return result.ToArray();
    }

    private static byte[] Block(int type, byte[] content)
    {
        var block = new byte[content.Length + 6];
        BinaryPrimitives.WriteInt32LittleEndian(block, block.Length);
        BinaryPrimitives.WriteInt16LittleEndian(block.AsSpan(4), (short)type);
        content.CopyTo(block, 6);
        return block;
    }

    private static void WriteInt32(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    private static void WriteInt16(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, (short)value);
        stream.Write(bytes);
    }
}
