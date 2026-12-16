namespace ThixShow.Core.Model;

/// <summary>The slide size: width and height in EMU and the p:sldSz type ("screen16x9", "screen4x3", "custom" …).</summary>
public sealed record SlideSize(long Width, long Height, string? Type = null)
{
    /// <summary>16:9 widescreen, 33.867 × 19.05 cm (PowerPoint's default since 2013).</summary>
    public static SlideSize Widescreen { get; } = new(12192000, 6858000);

    /// <summary>4:3, 25.4 × 19.05 cm.</summary>
    public static SlideSize Standard { get; } = new(9144000, 6858000, "screen4x3");

    /// <summary>16:9 as PowerPoint 2010 made it, 25.4 × 14.288 cm.</summary>
    public static SlideSize OnScreen16x9 { get; } = new(9144000, 5143500, "screen16x9");

    public double WidthPoints => Units.EmuToPoints(Width);

    public double HeightPoints => Units.EmuToPoints(Height);

    public double AspectRatio => Height == 0 ? 1 : Width / (double)Height;
}

/// <summary>
/// What an opened file had that ThixShow keeps but cannot show or edit fully (plan §8: never lose content silently): the UI
/// warns with <see cref="Message"/>; everything listed is written back on save.
/// </summary>
public sealed record UnsupportedContent(string Kind, int Count)
{
    /// <summary>"2 × SmartArt-Grafik (wird erhalten, als Platzhalter angezeigt)" – German, for the warning.</summary>
    public string Message => $"{Count} × {Label(Kind)}";

    /// <summary>"2 × SmartArt-Grafik" – for content that is NOT kept (an OpenDocument file: what it had or what it cannot take).</summary>
    public string PlainMessage => $"{Count} × {PlainLabel(Kind)}";

    /// <summary>The German name of a kind of content without a promise to keep it.</summary>
    public static string PlainLabel(string kind) => kind switch
    {
        "chart" => T("Diagramm", "Chart"),
        "diagram" => T("SmartArt-Grafik", "SmartArt graphic"),
        "ole" => T("Eingebettetes Objekt", "Embedded object"),
        "media" => T("Video oder Audio (nur das Vorschaubild bleibt)", "Video or audio (only the preview picture is kept)"),
        "comments" => T("Kommentare", "Comments"),
        "macros" => T("Makros", "Macros"),
        "customXml" => T("Benutzerdefinierte XML-Daten", "Custom XML data"),
        "fonts" => T("Eingebettete Schriftarten", "Embedded fonts"),
        "ink" => T("Freihandeingabe", "Ink"),
        "math" => T("Formel", "Equation"),
        "interactive" => T("Interaktive Animation per Auslöser", "Interactive animation with a trigger"),
        "animation" => T("Animationseffekt (nur Erscheinen und Verblassen werden übernommen)", "Animation effect (only Appear and Fade are taken over)"),
        "transition" => T("Folienübergang (als Verblassen übernommen)", "Slide transition (taken over as Fade)"),
        "geometry" => T("Unbekannte Form (als Rechteck übernommen)", "Unknown shape (taken over as a rectangle)"),
        "effects" => T("Formeffekt wie Leuchten, Spiegelung oder weiche Kanten", "Shape effect such as glow, reflection or soft edges"),
        "pattern" => T("Musterfüllung (als einfarbige Füllung übernommen)", "Pattern fill (taken over as a solid fill)"),
        "sections" => T("Abschnitte", "Sections"),
        "action" => T("Aktion beim Klicken auf eine Form", "Action on clicking a shape"),
        "3d" => T("3D-Objekt", "3D object"),
        "form" => T("Formularsteuerelement", "Form control"),
        "element" => T("Unbekanntes Element", "Unknown element"),
        _ => T("Unbekannter Inhalt", "Unknown content"),
    };

    public static string Label(string kind) => kind switch
    {
        "chart" => T("Diagramm (wird angezeigt und erhalten, aber nicht bearbeitet)", "Chart (shown and kept, but not edited)"),
        "diagram" => T("SmartArt-Grafik (wird erhalten, als Platzhalter angezeigt)", "SmartArt graphic (kept, shown as a placeholder)"),
        "ole" => T("Eingebettetes Objekt (wird erhalten, als Bild angezeigt)", "Embedded object (kept, shown as a picture)"),
        "media" => T("Video oder Audio (wird erhalten, das Vorschaubild wird angezeigt)", "Video or audio (kept, the preview picture is shown)"),
        "comments" => T("Kommentare (werden erhalten, nicht angezeigt)", "Comments (kept, not shown)"),
        "macros" => T("Makros (werden erhalten, aber nie ausgeführt)", "Macros (kept, but never run)"),
        "customXml" => T("Benutzerdefinierte XML-Daten (werden erhalten)", "Custom XML data (kept)"),
        "fonts" => T("Eingebettete Schriftarten (werden erhalten, nicht verwendet)", "Embedded fonts (kept, not used)"),
        "ink" => T("Freihandeingabe (wird erhalten, nicht angezeigt)", "Ink (kept, not shown)"),
        "math" => T("Formel (wird erhalten, als Platzhalter angezeigt)", "Equation (kept, shown as a placeholder)"),
        "interactive" => T("Interaktive Animation per Auslöser (wird erhalten, in der Bildschirmpräsentation nicht abgespielt)", "Interactive animation with a trigger (kept, not played in the slide show)"),
        "animation" => T("Animationseffekt, den ThixShow nicht abspielt (wird erhalten, als Verblassen gezeigt)", "Animation effect ThixShow does not play (kept, shown as Fade)"),
        "transition" => T("Folienübergang, den ThixShow nicht zeigt (wird erhalten, als Verblassen gezeigt)", "Slide transition ThixShow does not show (kept, shown as Fade)"),
        "geometry" => T("Unbekannte Form (wird erhalten, als Rechteck angezeigt)", "Unknown shape (kept, shown as a rectangle)"),
        "picture" => T("Bildformat, das ThixShow nicht anzeigt (EMF/WMF/SVG/TIFF; wird erhalten)", "Picture format ThixShow does not show (EMF/WMF/SVG/TIFF; kept)"),
        "element" => T("Unbekanntes Element (wird erhalten, nicht angezeigt)", "Unknown element (kept, not shown)"),
        _ => T("Unbekannter Inhalt (wird erhalten, nicht angezeigt)", "Unknown content (kept, not shown)"),
    };
}

/// <summary>
/// The original package of an opened presentation. The writer starts from a copy of it and replaces only what ThixShow owns
/// (presentation.xml's slide lists and sizes, the slides, layouts, masters, themes, notes it changed), so SmartArt, charts, media,
/// OLE objects, comments, custom XML, VBA, embedded fonts and every relationship of kept XML survive.
/// </summary>
public sealed class PreservedPackage(byte[] bytes)
{
    private readonly byte[] _bytes = bytes;

    public MemoryStream Open()
    {
        var stream = new MemoryStream();
        stream.Write(_bytes);
        stream.Position = 0;
        return stream;
    }

    public int Size => _bytes.Length;
}

/// <summary>
/// A presentation: slide size, default text style, masters (each with its theme and layouts), slides in order, sections, the
/// notes master (kept), document properties. Immutable – the editing session swaps whole instances, so undo is exact and an
/// unchanged slide keeps its instance (views redraw only what changed; the writer leaves its part alone).
/// </summary>
public sealed record Presentation
{
    public SlideSize SlideSize { get; init; } = SlideSize.Widescreen;

    /// <summary>The notes page size (p:notesSz), EMU; portrait A4-ish by default.</summary>
    public EmuSize NotesSize { get; init; } = new(6858000, 9144000);

    public ListStyle DefaultTextStyle { get; init; } = ListStyle.Empty;

    public ValueList<SlideMaster> Masters { get; init; }

    public ValueList<Slide> Slides { get; init; }

    public ValueList<SlideSection> Sections { get; init; }

    /// <summary>p:notesMaster as read (kept; notes pages are drawn with a layout of ThixShow's).</summary>
    public string? NotesMasterPartUri { get; init; }

    /// <summary>Table styles of tableStyles.xml (the default style id first).</summary>
    public ValueList<TableStyle> TableStyles { get; init; }

    public string? DefaultTableStyleId { get; init; }

    public string? Title { get; init; }

    public string? Author { get; init; }

    /// <summary>The pptm flavour (a VBA project inside; macros never run).</summary>
    public bool IsMacroEnabled { get; init; }

    /// <summary>presentation.xml as read (p:extLst, p:custShowLst, p:photoAlbum, p:kinsoku, p:modifyVerifier …), written around the owned parts.</summary>
    public XmlFragment? Source { get; init; }

    public PreservedPackage? Package { get; init; }

    public ValueList<UnsupportedContent> UnsupportedContent { get; init; }

    /// <summary>The slides as they were read, by id (not part of equality: the writer leaves a slide's part alone while it is unchanged).</summary>
    public IReadOnlyDictionary<uint, Slide>? OriginalSlides { get; init; }

    public int SlideCount => Slides.Count;

    public Slide? FindSlide(uint id) => Slides.FirstOrDefault(slide => slide.Id == id);

    public int IndexOf(uint slideId) => Slides.FindIndex(slide => slide.Id == slideId);

    public SlideLayout? FindLayout(uint layoutId) =>
        Masters.SelectMany(master => master.Layouts).FirstOrDefault(layout => layout.Id == layoutId);

    public SlideMaster? MasterOf(uint layoutId) =>
        Masters.FirstOrDefault(master => master.Layouts.Any(layout => layout.Id == layoutId));

    /// <summary>The layout of <paramref name="slide"/> (the first layout when its id is unknown).</summary>
    public SlideLayout LayoutOf(Slide slide) => FindLayout(slide.LayoutId) ?? Masters[0].Layouts[0];

    public SlideMaster MasterOf(Slide slide) => MasterOf(slide.LayoutId) ?? Masters[0];

    /// <summary>The section a slide is in (null when the presentation has no sections).</summary>
    public SlideSection? SectionOf(uint slideId) => Sections.FirstOrDefault(section => section.SlideIds.Contains(slideId));

    /// <summary>The next free slide id (≥ 256).</summary>
    public uint NextSlideId => Slides.Select(slide => slide.Id).DefaultIfEmpty(255u).Max() + 1;

    /// <summary>The next free master/layout id (≥ 2147483648).</summary>
    public uint NextMasterOrLayoutId => Masters
        .SelectMany(master => master.Layouts.Select(layout => layout.Id).Append(master.Id))
        .DefaultIfEmpty(2147483647u)
        .Max() + 1;

    public bool Equals(Presentation? other) =>
        other is not null &&
        SlideSize == other.SlideSize &&
        NotesSize == other.NotesSize &&
        DefaultTextStyle == other.DefaultTextStyle &&
        Masters == other.Masters &&
        Slides == other.Slides &&
        Sections == other.Sections &&
        NotesMasterPartUri == other.NotesMasterPartUri &&
        TableStyles == other.TableStyles &&
        DefaultTableStyleId == other.DefaultTableStyleId &&
        Title == other.Title &&
        Author == other.Author &&
        IsMacroEnabled == other.IsMacroEnabled &&
        Source == other.Source;

    public override int GetHashCode() => HashCode.Combine(SlideSize, Slides.Count, Masters.Count);
}
