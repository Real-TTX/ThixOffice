using System.Collections.Immutable;

namespace ThixWrite.Core.Model;

/// <summary>The theme a document refers to: heading and body fonts and the colour scheme (minimal; the XML is kept by the package).</summary>
public sealed record Theme(string MajorFont, string MinorFont, ImmutableDictionary<string, string> Palette)
{
    /// <summary>The Office theme (Calibri Light / Calibri).</summary>
    public static readonly Theme Office = new(BuiltInStyles.HeadingFont, BuiltInStyles.BodyFont, new Dictionary<string, string>
    {
        ["dk1"] = "000000",
        ["lt1"] = "FFFFFF",
        ["dk2"] = "44546A",
        ["lt2"] = "E7E6E6",
        ["accent1"] = "4472C4",
        ["accent2"] = "ED7D31",
        ["accent3"] = "A5A5A5",
        ["accent4"] = "FFC000",
        ["accent5"] = "5B9BD5",
        ["accent6"] = "70AD47",
        ["hlink"] = "0563C1",
        ["folHlink"] = "954F72",
    }.ToImmutableDictionary());

    /// <summary>The colour scheme's name (a:clrScheme name: "Office", "Blau" …), null when unknown.</summary>
    public string? ColorsName { get; init; }

    /// <summary>The font scheme's name (a:fontScheme name), null when unknown.</summary>
    public string? FontsName { get; init; }

    public string FontOf(ThemeFontSlot slot) => slot == ThemeFontSlot.Major ? MajorFont : MinorFont;

    /// <summary>True when both themes have the same fonts and colours (names aside).</summary>
    public bool ContentEquals(Theme other) =>
        MajorFont == other.MajorFont && MinorFont == other.MinorFont
        && Palette.Count == other.Palette.Count
        && Palette.All(pair => other.Palette.TryGetValue(pair.Key, out var value) && string.Equals(value, pair.Value, StringComparison.OrdinalIgnoreCase));

    /// <summary>This theme with the colours of <paramref name="colors"/> (Entwurf › Farben).</summary>
    public Theme WithColors(ThemeColorSet colors) =>
        this with { Palette = Palette.SetItems(colors.Palette), ColorsName = colors.Name };

    /// <summary>This theme with the fonts of <paramref name="fonts"/> (Entwurf › Schriftarten).</summary>
    public Theme WithFonts(ThemeFontSet fonts) =>
        this with { MajorFont = fonts.Heading, MinorFont = fonts.Body, FontsName = fonts.Name };

    /// <summary>The colour of a theme colour name as Word writes it in w:themeColor (text1 = dk1, background1 = lt1 …).</summary>
    public string? ColorOf(string themeColor)
    {
        var key = themeColor switch
        {
            "text1" or "dark1" => "dk1",
            "text2" or "dark2" => "dk2",
            "background1" or "light1" => "lt1",
            "background2" or "light2" => "lt2",
            "hyperlink" => "hlink",
            "followedHyperlink" => "folHlink",
            _ => themeColor,
        };
        return Palette.TryGetValue(key, out var value) ? value : null;
    }
}

/// <summary>Document-wide settings the model uses (the settings part itself is kept by the package).</summary>
public sealed record DocumentSettings
{
    public static readonly DocumentSettings Default = new();

    /// <summary>The distance of the default tab stops (Word: 1.25 cm).</summary>
    public double DefaultTabStop { get; init; } = 35.4;

    /// <summary>"Gerade & ungerade Seiten unterschiedlich" (w:evenAndOddHeaders): even pages show the Even headers and footers.</summary>
    public bool EvenAndOddHeaders { get; init; }

    /// <summary>"Änderungen nachverfolgen" (w:trackRevisions): edits are recorded as tracked changes.</summary>
    public bool TrackRevisions { get; init; }
}

/// <summary>
/// Content of an opened file that ThixWrite keeps but cannot show or edit fully (plan §8: never lose content silently).
/// The UI warns with <see cref="Message"/> when a document has notes; everything listed is written back on save.
/// </summary>
public sealed record UnsupportedContent(PreservedKind Kind, int Count)
{
    /// <summary>"3 × Tabelle" – German, for the warning.</summary>
    public string Message => $"{Count} × {Label(Kind)}";

    /// <summary>The German name of a kind of content, without what happens to it (an OpenDocument file: it is not kept).</summary>
    public static string PlainLabel(PreservedKind kind) => kind switch
    {
        PreservedKind.Drawing or PreservedKind.FloatingDrawing => T("Zeichnung oder Form", "Drawing or shape"),
        PreservedKind.Table => T("Tabelle in einer Tabelle (ihr Text wird gezeigt)", "Table inside a table (its text is shown)"),
        PreservedKind.Math => T("Formel", "Equation"),
        PreservedKind.EmbeddedObject => T("Eingebettetes Objekt", "Embedded object"),
        PreservedKind.Comment => T("Kommentar", "Comment"),
        _ => T("Unbekannter Inhalt", "Unknown content"),
    };

    /// <summary>The German name of a kind of preserved content.</summary>
    public static string Label(PreservedKind kind) => kind switch
    {
        PreservedKind.Drawing => T("Grafik oder Bild (Platzhalter, wird beim Speichern erhalten)", "Graphic or picture (placeholder, kept when saving)"),
        PreservedKind.FloatingDrawing => T("Frei positioniertes Bild (wird im Textfluss angezeigt, seine Position bleibt erhalten)", "Floating picture (shown in the text flow, its position is kept)"),
        PreservedKind.Field => T("Feld (Ergebnis wird angezeigt, nicht aktualisiert)", "Field (result shown, not updated)"),
        PreservedKind.TrackedChange => T("Nachverfolgte Änderung (angezeigt, nicht bearbeitbar)", "Tracked change (shown, not editable)"),
        PreservedKind.Comment => T("Kommentar (wird erhalten, nicht angezeigt)", "Comment (kept, not shown)"),
        PreservedKind.Footnote => T("Fußnote (wird erhalten, nicht angezeigt)", "Footnote (kept, not shown)"),
        PreservedKind.Endnote => T("Endnote (wird erhalten, nicht angezeigt)", "Endnote (kept, not shown)"),
        PreservedKind.Math => T("Formel (angezeigt, nicht bearbeitbar)", "Equation (shown, not editable)"),
        PreservedKind.ContentControl => T("Inhaltssteuerelement (angezeigt, nicht bearbeitbar)", "Content control (shown, not editable)"),
        PreservedKind.Table => T("Verschachtelte Tabelle (angezeigt, noch nicht bearbeitbar)", "Nested table (shown, not yet editable)"),
        PreservedKind.EmbeddedObject => T("Eingebettetes Objekt (wird erhalten, nicht angezeigt)", "Embedded object (kept, not shown)"),
        PreservedKind.ColumnBreak => T("Spaltenumbruch (wird erhalten)", "Column break (kept)"),
        PreservedKind.Markup => T("Zusätzliche Auszeichnung (wird erhalten)", "Additional markup (kept)"),
        PreservedKind.Bookmark => T("Textmarke", "Bookmark"),
        _ => T("Unbekannter Inhalt (wird erhalten, nicht angezeigt)", "Unknown content (kept, not shown)"),
    };
}

/// <summary>
/// The original docx package of an opened document. The writer starts from it and replaces only the parts ThixWrite owns
/// (document body, styles, numbering), so headers, footers, images, comments, footnotes, custom XML … and every relationship id
/// inside preserved XML stay valid.
/// </summary>
public sealed class PreservedPackage(byte[] bytes)
{
    private readonly byte[] _bytes = bytes;

    /// <summary>A fresh readable copy of the original package.</summary>
    public MemoryStream Open()
    {
        var stream = new MemoryStream();
        stream.Write(_bytes);
        stream.Position = 0;
        return stream;
    }

    public int Size => _bytes.Length;
}
