using System.Buffers.Binary;

namespace ThixData.Access;

/// <summary>
/// A usage map: which pages belong to a table, an index or the file. It is a row somewhere: type 0 = inline (a start page, then a bit per
/// page), type 1 = reference (the numbers of map pages, type 5, each a bit per page for (page size − 4) × 8 pages).
/// </summary>
internal static class UsageMap
{
    public const byte Inline = 0x00;
    public const byte Reference = 0x01;

    /// <summary>The pages a usage map row marks.</summary>
    public static List<int> Pages(AccessFile file, uint pointer)
    {
        var (page, row) = AccessFile.Pointer(pointer);
        var map = file.Row(page, row);
        var pages = new List<int>();
        if (map.Length == 0)
        {
            return pages;
        }

        if (map[0] == Inline)
        {
            var start = BinaryPrimitives.ReadInt32LittleEndian(map[1..]);
            AddBits(map[5..], start, pages, file.PageCount);
            return pages;
        }

        if (map[0] == Reference)
        {
            var bitsPerPage = (file.PageSize - 4) * 8;
            for (var at = 1; at + 4 <= map.Length; at += 4)
            {
                var mapPage = BinaryPrimitives.ReadInt32LittleEndian(map[at..]);
                if (mapPage == 0)
                {
                    continue;
                }

                var bytes = file.Page(mapPage);
                if (bytes[0] != 0x05)
                {
                    throw new InvalidDataException(T("Die Access-Datei ist beschädigt (Belegungsseite fehlt).", "The Access file is damaged (usage page missing)."));
                }

                AddBits(bytes[4..], (at - 1) / 4 * bitsPerPage, pages, file.PageCount);
            }

            return pages;
        }

        throw new InvalidDataException(T($"Die Access-Datei ist beschädigt (unbekannte Belegungstabelle {map[0]}).", $"The Access file is damaged (unknown usage map {map[0]})."));
    }

    private static void AddBits(ReadOnlySpan<byte> bits, int start, List<int> pages, int pageCount)
    {
        for (var index = 0; index < bits.Length; index++)
        {
            var value = bits[index];
            if (value == 0)
            {
                continue;
            }

            for (var bit = 0; bit < 8; bit++)
            {
                if ((value & (1 << bit)) != 0)
                {
                    var page = start + index * 8 + bit;
                    if (page < pageCount)
                    {
                        pages.Add(page);
                    }
                }
            }
        }
    }
}
