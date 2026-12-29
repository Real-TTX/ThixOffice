using SkiaSharp;

namespace ThixOffice.Text.Skia;

/// <summary>The typeface for a font name: the font itself, else a metric-compatible or look-alike substitute (<see cref="FontSubstitutes"/>), else the font of the system.</summary>
public static class SkiaTypefaces
{
    /// <summary>The font of the system. On Linux SkiaSharp may know none (its default then has no glyph at all and a text in it is missing): there it is the font that can draw a letter.</summary>
    public static SKTypeface Default { get; } = Usable(SKTypeface.Default) ?? SKFontManager.Default.MatchCharacter('a') ?? SKTypeface.Default;

    public static SKTypeface Find(string family, SKFontStyle style)
    {
        var fonts = SKFontManager.Default;
        foreach (var candidate in FontSubstitutes.CandidatesFor(family))
        {
            if (fonts.MatchFamily(candidate, style) is { } match && (string.Equals(match.FamilyName, candidate, StringComparison.OrdinalIgnoreCase) || candidate.StartsWith('.')))
            {
                return match;
            }
        }

        return Usable(fonts.MatchFamily(family, style)) ?? Usable(fonts.MatchFamily(null, style)) ?? fonts.MatchCharacter(null, style, null, 'a') ?? SKTypeface.Default;
    }

    private static SKTypeface? Usable(SKTypeface? typeface) => typeface is { GlyphCount: > 0 } ? typeface : null;
}
