using System.Text;

namespace ThixData.Access;

/// <summary>
/// Text as Jet 4 / ACE store it: UTF-16 little endian, or "compressed Unicode" – a text starting with FF FE whose characters below 256 are one
/// byte each; a 00 byte switches between one-byte and two-byte characters. Jet 3 uses the database's code page.
/// </summary>
internal static class AccessText
{
    static AccessText() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>The longest text Jet stores compressed.</summary>
    public const int MaxCompressedLength = 1024;

    public static string Decode(ReadOnlySpan<byte> bytes, bool jet3, int codePage = 1252)
    {
        if (jet3)
        {
            return Encoding.GetEncoding(codePage is 0 ? 1252 : codePage).GetString(bytes);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            // segments separated by single 00 bytes, alternating: one byte per character, then UTF-16 (never containing a 00 byte)
            var text = new StringBuilder(bytes.Length);
            var compressed = true;
            var start = 2;
            for (var at = 2; at <= bytes.Length; at++)
            {
                if (at < bytes.Length && bytes[at] != 0x00)
                {
                    continue;
                }

                var segment = bytes[start..at];
                if (compressed)
                {
                    foreach (var b in segment)
                    {
                        text.Append((char)b);
                    }
                }
                else
                {
                    text.Append(Encoding.Unicode.GetString(segment[..(segment.Length & ~1)]));
                }

                compressed = !compressed;
                start = at + 1;
            }

            return text.ToString();
        }

        return DecodeUncompressed(bytes, jet3);
    }

    public static string DecodeUncompressed(ReadOnlySpan<byte> bytes, bool jet3) =>
        jet3 ? Encoding.Latin1.GetString(bytes) : Encoding.Unicode.GetString(bytes[..(bytes.Length & ~1)]);

    /// <summary>
    /// A text as a compressed column stores it: "FF FE" + one byte per character when every character is below 256 and it saves room, else
    /// plain UTF-16 (Access compresses only texts that fit that way; mixing modes is allowed but never needed for correctness).
    /// </summary>
    public static byte[] Encode(string text, bool compress)
    {
        // Jet compresses only texts of at most 1024 characters (a longer memo is read as plain UTF-16)
        if (compress && text.Length > 0 && text.Length <= MaxCompressedLength && text.All(ch => ch is > '\0' and < (char)256))
        {
            var bytes = new byte[text.Length + 2];
            bytes[0] = 0xFF;
            bytes[1] = 0xFE;
            for (var index = 0; index < text.Length; index++)
            {
                bytes[index + 2] = (byte)text[index];
            }

            return bytes;
        }

        return Encoding.Unicode.GetBytes(text);
    }
}
