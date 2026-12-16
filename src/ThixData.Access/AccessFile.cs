using System.Buffers.Binary;
using System.Text;

namespace ThixData.Access;

/// <summary>The version of an Access file.</summary>
public enum AccessFormat
{
    /// <summary>Access 97 (Jet 3, 2 KB pages).</summary>
    Jet3,

    /// <summary>Access 2000–2003 (Jet 4, .mdb).</summary>
    Jet4,

    /// <summary>Access 2007 (ACE 12, .accdb).</summary>
    Ace12,

    /// <summary>Access 2010 (ACE 14, .accdb).</summary>
    Ace14,

    /// <summary>Access 2013 and later (ACE 16+, .accdb; Großzahl from Access 2016).</summary>
    Ace16,

    /// <summary>Access 2019/365 (ACE 17: Datum/Uhrzeit erweitert).</summary>
    Ace17,
}

/// <summary>
/// The pages of an Access file in memory: Jet 4 / ACE use pages of 4096 bytes (Jet 3: 2048). Page 0 is the database definition (the engine's
/// name, the version, an RC4-masked header with the code page, the sort order, the password), page 1 the global usage map, page 2 the table
/// definition (TDEF) of MSysObjects. A row is addressed by a data pointer: page × 256 + row.
/// </summary>
internal sealed class AccessFile
{
    /// <summary>RC4 key of the masked header of Jet 4 / ACE (and Jet 3).</summary>
    private static readonly byte[] HeaderKey = [0xC7, 0xDA, 0x39, 0x6B];

    public const int HeaderMaskOffset = 0x18;

    private byte[] _data;

    public AccessFile(byte[] data)
    {
        if (data.Length < 2048 || !IsAccess(data))
        {
            throw new InvalidDataException(T("Die Datei ist keine Access-Datenbank.", "The file is not an Access database."));
        }

        _data = data;
        var version = data[0x14];
        Format = version switch
        {
            0x00 => AccessFormat.Jet3,
            0x01 => AccessFormat.Jet4,
            0x02 => AccessFormat.Ace12,
            0x03 => AccessFormat.Ace14,
            0x05 => AccessFormat.Ace16,
            0x06 => AccessFormat.Ace17,
            _ => throw new InvalidDataException(T($"Diese Access-Version (Kennung {version}) kennt ThixData nicht.", $"ThixData doesn’t know this Access version (ID {version}).")),
        };
        PageSize = Format == AccessFormat.Jet3 ? 2048 : 4096;
        if (data.Length % PageSize != 0)
        {
            // Access writes whole pages; a shorter last page is padded for reading
            Array.Resize(ref _data, (data.Length / PageSize + 1) * PageSize);
        }

        Header = DecodeHeader(_data, Format);
    }

    public AccessFormat Format { get; }

    public int PageSize { get; }

    public bool IsJet3 => Format == AccessFormat.Jet3;

    /// <summary>True for an .accdb (ACE).</summary>
    public bool IsAce => Format >= AccessFormat.Ace12;

    /// <summary>The bytes of the file (whole pages).</summary>
    public byte[] Data => _data;

    public int PageCount => _data.Length / PageSize;

    /// <summary>Page 0's header after the RC4 mask was taken off (offsets from the start of the page).</summary>
    public byte[] Header { get; }

    /// <summary>The code page of text in Jet 3 files (Jet 4 and ACE store text as UTF-16).</summary>
    public int CodePage => BinaryPrimitives.ReadUInt16LittleEndian(Header.AsSpan(0x3C));

    /// <summary>The text sort order of the database (1033 = Allgemein; Jet 3 keeps it elsewhere).</summary>
    public int SortOrder => IsJet3 ? BinaryPrimitives.ReadUInt16LittleEndian(Header.AsSpan(0x3A)) : BinaryPrimitives.ReadUInt16LittleEndian(Header.AsSpan(0x6E));

    /// <summary>The version of the sort order (Access 2010 and later: 1 = the "Allgemein" order of Access 2010, 0 = "Allgemein – Legacy").</summary>
    public int SortOrderVersion => IsJet3 ? 0 : Header[0x70];

    /// <summary>True for "Standard Jet DB" / "Standard ACE DB" at offset 4.</summary>
    public static bool IsAccess(ReadOnlySpan<byte> data) =>
        data.Length >= 0x15 && (data[4..19].SequenceEqual("Standard Jet DB"u8) || data[4..19].SequenceEqual("Standard ACE DB"u8));

    private static byte[] DecodeHeader(byte[] data, AccessFormat format)
    {
        var header = data.AsSpan(0, 0x100).ToArray();
        var length = format == AccessFormat.Jet3 ? 126 : 128;
        var stream = Rc4(HeaderKey, length);
        for (var index = 0; index < length; index++)
        {
            header[HeaderMaskOffset + index] ^= stream[index];
        }

        return header;
    }

    /// <summary>The RC4 key stream of <paramref name="length"/> bytes.</summary>
    internal static byte[] Rc4(ReadOnlySpan<byte> key, int length)
    {
        Span<byte> state = stackalloc byte[256];
        for (var index = 0; index < 256; index++)
        {
            state[index] = (byte)index;
        }

        var j = 0;
        for (var index = 0; index < 256; index++)
        {
            j = (j + state[index] + key[index % key.Length]) & 0xFF;
            (state[index], state[j]) = (state[j], state[index]);
        }

        var result = new byte[length];
        int a = 0, b = 0;
        for (var index = 0; index < length; index++)
        {
            a = (a + 1) & 0xFF;
            b = (b + state[a]) & 0xFF;
            (state[a], state[b]) = (state[b], state[a]);
            result[index] = state[(state[a] + state[b]) & 0xFF];
        }

        return result;
    }

    /// <summary>The database password (Jet 4: masked with the header and the creation date), or null.</summary>
    public string? Password()
    {
        if (IsJet3)
        {
            var bytes = Header.AsSpan(0x42, 20).ToArray();
            var text = Encoding.Latin1.GetString(bytes).TrimEnd('\0');
            return text.Length == 0 ? null : text;
        }

        var password = Header.AsSpan(0x42, 40).ToArray();
        var date = BinaryPrimitives.ReadDoubleLittleEndian(Header.AsSpan(0x72));
        var mask = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(mask, (int)date);
        for (var index = 0; index < password.Length; index++)
        {
            password[index] ^= mask[index % 4];
        }

        var result = Encoding.Unicode.GetString(password).TrimEnd('\0');
        return result.Length == 0 ? null : result;
    }

    public Span<byte> Page(int page)
    {
        if (page < 0 || page >= PageCount)
        {
            throw new InvalidDataException(T($"Die Access-Datei ist beschädigt (Seite {page} fehlt).", $"The Access file is damaged (page {page} is missing)."));
        }

        return _data.AsSpan(page * PageSize, PageSize);
    }

    /// <summary>The type of a page (0 definition, 1 data, 2 table definition, 3/4 index, 5 usage map).</summary>
    public byte PageType(int page) => Page(page)[0];

    /// <summary>A data pointer as page and row.</summary>
    public static (int Page, int Row) Pointer(uint pointer) => ((int)(pointer >> 8), (int)(pointer & 0xFF));

    public static uint MakePointer(int page, int row) => (uint)(page << 8) | (uint)row;

    /// <summary>The offset of the row count of a data page (Jet 4/ACE: 12; Jet 3: 8).</summary>
    public int RowCountOffset => IsJet3 ? 0x08 : 0x0C;

    /// <summary>The rows of a data page: their offset entries.</summary>
    public int RowCount(int page) => BinaryPrimitives.ReadUInt16LittleEndian(Page(page)[RowCountOffset..]);

    public const int DeletedRowFlag = 0x8000;
    public const int OverflowRowFlag = 0x4000;
    public const int RowOffsetMask = 0x1FFF;

    /// <summary>The raw offset entry of a row (with its flags).</summary>
    public int RowEntry(int page, int row) => BinaryPrimitives.ReadUInt16LittleEndian(Page(page)[(RowCountOffset + 2 + row * 2)..]);

    /// <summary>The bytes of a row as stored on its page (flags not followed); empty for a deleted row.</summary>
    public (int Start, int End, int Flags) RowBounds(int page, int row)
    {
        var count = RowCount(page);
        if (row < 0 || row >= count)
        {
            throw new InvalidDataException(T($"Die Access-Datei ist beschädigt (Zeile {row} auf Seite {page}).", $"The Access file is damaged (row {row} on page {page})."));
        }

        var entry = RowEntry(page, row);
        var start = entry & RowOffsetMask;
        var end = row == 0 ? PageSize : RowEntry(page, row - 1) & RowOffsetMask;
        if (start > end || end > PageSize)
        {
            throw new InvalidDataException(T($"Die Access-Datei ist beschädigt (Zeile {row} auf Seite {page}).", $"The Access file is damaged (row {row} on page {page})."));
        }

        return (start, end, entry & ~RowOffsetMask);
    }

    /// <summary>
    /// The bytes of a row by its data pointer, following an overflow (the row moved to another page and left its pointer). Null for a deleted row.
    /// Where a row moved to, Jet marks it deleted (so that a walk over the pages does not meet it twice): behind a pointer that flag does not count.
    /// </summary>
    public ReadOnlySpan<byte> Row(int page, int row)
    {
        for (var hops = 0; hops < 16; hops++)
        {
            var (start, end, flags) = RowBounds(page, row);
            if ((flags & DeletedRowFlag) != 0 && hops == 0)
            {
                return default;
            }

            var bytes = Page(page)[start..end];
            if ((flags & OverflowRowFlag) == 0 || bytes.Length != 4)
            {
                // a row of four bytes with the overflow flag is the pointer to where the row moved (a real row is longer)
                return bytes;
            }

            var pointer = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            (page, row) = Pointer(pointer);
        }

        throw new InvalidDataException(T("Die Access-Datei ist beschädigt (Zeilenverweise im Kreis).", "The Access file is damaged (circular row references)."));
    }

    /// <summary>True when the row entry is deleted.</summary>
    public bool IsDeleted(int page, int row) => (RowEntry(page, row) & DeletedRowFlag) != 0;

    /// <summary>True when the row entry is only the target of an overflow (it is read through the pointer that leads to it, not on its own).</summary>
    public bool IsOverflowTarget(int page, int row) => (RowEntry(page, row) & OverflowRowFlag) != 0;

    /// <summary>Appends empty pages and returns the number of the first.</summary>
    public int AppendPages(int count)
    {
        var first = PageCount;
        Array.Resize(ref _data, _data.Length + count * PageSize);
        return first;
    }

    /// <summary>Gives the file a buffer of its own (an edit works on a copy of the original's bytes).</summary>
    public AccessFile Copy() => new(_data.ToArray());
}
