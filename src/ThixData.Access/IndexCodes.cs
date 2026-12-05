using System.Reflection;

namespace ThixData.Access;

/// <summary>
/// Index keys of text in Access's sort orders "Allgemein – Legacy" (Jet 4, Access 2007) and "Allgemein" (Access 2010 and later): every character
/// has inline bytes (its primary weight), and some extra bytes (accents, case), "unprintable" codes or "crazy" flags that follow after the end
/// marker. Ported from Jackcess's GeneralLegacyIndexCodes/GeneralIndexCodes (Apache License 2.0, see Resources/NOTICE-jackcess.txt) with its code
/// tables (Resources/index_codes_*.txt, one line per character).
/// </summary>
internal sealed class IndexCodes
{
    private const byte EndText = 0x01;
    private const byte EndExtraText = 0x00;
    private const int UnprintableCountStart = 7;
    private const int UnprintableCountMultiplier = 4;
    private const int UnprintableOffsetFlags = 0x8000;
    private const byte UnprintableMidfix = 0x06;
    private const byte InternationalExtraPlaceholder = 0x02;
    private const byte CrazyCodeStart = 0x80;
    private const byte CrazyCode1 = 0x02;
    private const byte CrazyCode2 = 0x03;
    private const byte CrazyCodesSuffixStart = 0xFF;
    private const byte CrazyCodesSuffixMidfix = 0x02;
    private const byte CrazyCodesSuffixSeparator = 0xFF;
    private const byte CrazyCodesSuffixRepeat = 0x80;
    private const int CrazyCodesPerSuffixRepeat = 7;
    private const byte CrazyCodesUnprintSuffix = 0xFF;

    /// <summary>The longest text an index keeps (255 characters, like a Kurzer Text).</summary>
    public const int MaxTextIndexLength = 255;

    private static readonly Lazy<IndexCodes> LegacyInstance = new(() => new IndexCodes("index_codes_genleg.txt", "index_codes_ext_genleg.txt", general: false));
    private static readonly Lazy<IndexCodes> GeneralInstance = new(() => new IndexCodes("index_codes_gen.txt", "index_codes_ext_gen.txt", general: true));

    private readonly CharHandler[] _codes;
    private readonly CharHandler[] _extended;
    private readonly bool _general;

    private IndexCodes(string codes, string extended, bool general)
    {
        _general = general;
        _codes = Load(codes, 0x0000, 0x00FF, general);
        _extended = Load(extended, 0x0100, 0xFFFF, general);
    }

    /// <summary>"Allgemein – Legacy": Jet 4 and Access 2007 (sort order version 0).</summary>
    public static IndexCodes Legacy => LegacyInstance.Value;

    /// <summary>"Allgemein": Access 2010 and later (sort order version 1).</summary>
    public static IndexCodes General => GeneralInstance.Value;

    private enum CharType
    {
        Simple,
        International,
        Unprintable,
        UnprintableExt,
        InternationalExt,
        Significant,
        Surrogate,
        Ignored,
    }

    private sealed record CharHandler(CharType Type, byte[]? Inline = null, byte[]? Extra = null, byte[]? Unprintable = null, byte ExtraModifier = 0, byte CrazyFlag = 0);

    private static readonly CharHandler IgnoredHandler = new(CharType.Ignored);

    private static CharHandler[] Load(string resource, int first, int last, bool general)
    {
        using var stream = typeof(IndexCodes).Assembly.GetManifestResourceStream("ThixData.Access.Resources." + resource)
                           ?? throw new InvalidOperationException("missing resource " + resource);
        using var reader = new StreamReader(stream);
        var handlers = new CharHandler[last - first + 1];
        for (var code = first; code <= last; code++)
        {
            var ch = (char)code;
            if (char.IsSurrogate(ch))
            {
                handlers[code - first] = general ? SurrogateHandler(ch) : IgnoredHandler;
                continue;
            }

            var line = reader.ReadLine() ?? throw new InvalidDataException("index codes file too short: " + resource);
            handlers[code - first] = Parse(line.TrimEnd('\r'));
        }

        return handlers;
    }

    private static CharHandler Parse(string line)
    {
        var prefix = line[..1];
        var parts = (line.Length > 1 ? line[1..] : string.Empty).Split(',');
        return prefix switch
        {
            "S" => new CharHandler(CharType.Simple, Inline: Bytes(parts[0], true)),
            "I" => new CharHandler(CharType.International, Inline: Bytes(parts[0], true), Extra: Bytes(parts[1], true)),
            "U" => new CharHandler(CharType.Unprintable, Unprintable: Bytes(parts[0], true)),
            "P" => new CharHandler(CharType.UnprintableExt, ExtraModifier: Bytes(parts[0], true)![0]),
            "Z" => new CharHandler(CharType.InternationalExt, Inline: Bytes(parts[0], true), Extra: Bytes(parts[1], false), CrazyFlag: parts[2] == "1" ? CrazyCode1 : CrazyCode2),
            "G" => new CharHandler(CharType.Significant, Inline: Bytes(parts[0], true)),
            "X" => IgnoredHandler,
            _ => throw new InvalidDataException("unknown index code " + prefix),
        };
    }

    private static byte[]? Bytes(string hex, bool required)
    {
        if (hex.Length == 0)
        {
            return required ? throw new InvalidDataException("empty index code") : null;
        }

        if (hex.Length % 2 != 0)
        {
            hex = "0" + hex;
        }

        return Convert.FromHexString(hex);
    }

    // the "Allgemein" weights of the surrogates are computed (not in the files)
    private static CharHandler SurrogateHandler(char c)
    {
        static byte[] Inline(int index) => [(byte)((index >> 8) & 0xFF), (byte)(index & 0xFF)];
        if (char.IsLowSurrogate(c))
        {
            var offset = (c - 0xDC00) % 1024;
            var shift = offset < 8 ? 9992 : offset < 8 + 254 ? 9990 : offset < 8 + 254 + 254 ? 9988 : offset < 8 + 254 * 3 ? 9986 : 9984;
            return new CharHandler(CharType.Surrogate, Inline: Inline(c - shift), Extra: [0x3F]);
        }

        if (c < 0xD840)
        {
            return new CharHandler(CharType.Surrogate, Inline: Inline(c - 10238), Extra: [0x3F]);
        }

        if (c < 0xD880)
        {
            return new CharHandler(CharType.Surrogate, Inline: Inline(c + 9666), Extra: [0x3E]);
        }

        return c < 0xDB80 ? IgnoredHandler : new CharHandler(CharType.Surrogate, Inline: Inline(c + 9090), Extra: [0x3E]);
    }

    private CharHandler HandlerOf(char c) => c <= 0xFF ? _codes[c] : _extended[c - 0x100];

    /// <summary>Writes the key of a text (not null) into <paramref name="output"/>, inverted for a descending column.</summary>
    public void Write(string value, List<byte> output, bool ascending)
    {
        var text = value.Length > MaxTextIndexLength ? value[..MaxTextIndexLength] : value;
        text = text.TrimEnd(' ');
        var start = output.Count;
        ExtraCodes? extra = null;
        List<byte>? unprintable = null;
        List<byte>? crazy = null;
        var charOffset = 0;
        foreach (var c in text)
        {
            var handler = HandlerOf(c);
            var current = charOffset;
            if (handler.Inline is { } inline)
            {
                output.AddRange(inline);
                // the position of later extra codes counts sort characters: "Æ" is two of them ("AE"), one weight byte each in
                // General Legacy, two in General (checked against Jet 4.0; Jackcess counts one per character)
                charOffset += Math.Max(1, _general ? inline.Length / 2 : inline.Length);
            }

            if (handler.Type == CharType.Simple)
            {
                continue;
            }

            if (handler.Extra is not null || handler.ExtraModifier != 0)
            {
                extra ??= new ExtraCodes();
                WriteExtraCodes(current, handler.Extra, handler.ExtraModifier, extra);
            }

            if (handler.Unprintable is { } codes)
            {
                unprintable ??= [];
                WriteUnprintableCodes(current, codes, unprintable, extra);
            }

            if (handler.CrazyFlag != 0)
            {
                crazy ??= [];
                crazy.Add(handler.CrazyFlag);
            }
        }

        output.Add(EndText);
        var hasExtra = extra is not null && Trim(extra.Bytes, 0, InternationalExtraPlaceholder);
        var hasUnprintable = unprintable is not null;
        var hasCrazy = crazy is not null;
        if (hasExtra || hasUnprintable || hasCrazy)
        {
            if (hasExtra)
            {
                output.AddRange(extra!.Bytes);
            }

            if (hasCrazy || hasUnprintable)
            {
                output.Add(EndText);
                output.Add(EndText);
                if (hasCrazy)
                {
                    WriteCrazyCodes(crazy!, output);
                    if (hasUnprintable)
                    {
                        output.Add(CrazyCodesUnprintSuffix);
                    }
                }

                if (hasUnprintable)
                {
                    output.Add(EndText);
                    output.AddRange(unprintable!);
                }
            }
        }

        if (!ascending)
        {
            output.Add(EndExtraText);
            for (var index = start; index < output.Count; index++)
            {
                output[index] = (byte)~output[index];
            }
        }

        output.Add(EndExtraText);
    }

    private sealed class ExtraCodes
    {
        public List<byte> Bytes { get; } = [];

        public int Chars { get; set; }

        public int UnprintablePrefix { get; set; }
    }

    private static void WriteExtraCodes(int charOffset, byte[]? bytes, byte modifier, ExtraCodes extra)
    {
        if (extra.Chars < charOffset)
        {
            var fill = charOffset - extra.Chars;
            for (var index = 0; index < fill; index++)
            {
                extra.Bytes.Add(InternationalExtraPlaceholder);
            }

            extra.Chars += fill;
        }

        if (bytes is not null)
        {
            extra.Bytes.AddRange(bytes);
            extra.Chars++;
            return;
        }

        if (extra.Bytes.Count > 0)
        {
            extra.Bytes[^1] = (byte)(extra.Bytes[^1] + modifier);
        }
        else
        {
            extra.Bytes.Add(modifier);
            extra.UnprintablePrefix = 1;
        }
    }

    private static void WriteUnprintableCodes(int charOffset, byte[] bytes, List<byte> unprintable, ExtraCodes? extra)
    {
        var position = charOffset;
        if (extra is not null)
        {
            position = extra.Bytes.Count + (charOffset - extra.Chars) - extra.UnprintablePrefix;
        }

        var offset = (UnprintableCountStart + UnprintableCountMultiplier * position) | UnprintableOffsetFlags;
        unprintable.Add((byte)((offset >> 8) & 0xFF));
        unprintable.Add((byte)(offset & 0xFF));
        unprintable.Add(UnprintableMidfix);
        unprintable.AddRange(bytes);
    }

    private static void WriteCrazyCodes(List<byte> crazy, List<byte> output)
    {
        var count = crazy.Count;
        Trim(crazy, CrazyCode2, CrazyCode2);
        if (crazy.Count > 0)
        {
            var current = CrazyCodeStart;
            var slot = 0;
            foreach (var code in crazy)
            {
                current |= (byte)(code << ((2 - slot) * 2));
                if (++slot == 3)
                {
                    output.Add(current);
                    current = CrazyCodeStart;
                    slot = 0;
                }
            }

            if (slot > 0)
            {
                output.Add(current);
            }
        }

        var repeats = (count + CrazyCodesPerSuffixRepeat - 1) / CrazyCodesPerSuffixRepeat;
        output.Add(CrazyCodesSuffixStart);
        output.Add(CrazyCodesSuffixMidfix);
        for (var index = 0; index < repeats; index++)
        {
            output.Add(CrazyCodesSuffixRepeat);
        }

        output.Add(CrazyCodesSuffixSeparator);
        for (var index = 0; index < repeats; index++)
        {
            output.Add(CrazyCodesSuffixRepeat);
        }
    }

    /// <summary>Removes trailing bytes between <paramref name="min"/> and <paramref name="max"/>; true when bytes are left.</summary>
    private static bool Trim(List<byte> bytes, byte min, byte max)
    {
        while (bytes.Count > 0 && bytes[^1] >= min && bytes[^1] <= max)
        {
            bytes.RemoveAt(bytes.Count - 1);
        }

        return bytes.Count > 0;
    }
}
