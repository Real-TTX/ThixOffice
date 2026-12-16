using ThixShow.Core.Drawing;

namespace ThixShow.Core.Model;

/// <summary>A category of the shapes gallery and its preset geometries in PowerPoint's order.</summary>
public sealed record ShapeCategory(string Name, IReadOnlyList<string> Presets);

/// <summary>
/// The shapes gallery as PowerPoint groups it (Linien, Rechtecke, Standardformen, Blockpfeile, Formelformen, Flussdiagramm, Sterne
/// und Banner, Legenden) – only presets the geometry engine knows – and the German names of the common ones (tooltips).
/// </summary>
public static class ShapeCatalog
{
    private static readonly (string German, string English, string[] Presets)[] Groups =
    [
        ("Linien", "Lines", ["line", "straightConnector1", "bentConnector3", "curvedConnector3"]),
        ("Rechtecke", "Rectangles", ["rect", "roundRect", "snip1Rect", "snip2SameRect", "snip2DiagRect", "snipRoundRect", "round1Rect", "round2SameRect", "round2DiagRect"]),
        ("Standardformen", "Basic Shapes", ["ellipse", "triangle", "rtTriangle", "parallelogram", "trapezoid", "diamond", "pentagon", "hexagon", "heptagon", "octagon", "decagon", "dodecagon",
            "pie", "chord", "teardrop", "frame", "halfFrame", "corner", "diagStripe", "plus", "plaque", "can", "cube", "bevel", "donut", "noSmoking", "blockArc",
            "foldedCorner", "smileyFace", "heart", "lightningBolt", "sun", "moon", "cloud", "arc", "bracketPair", "bracePair", "leftBracket", "rightBracket", "leftBrace", "rightBrace"]),
        ("Blockpfeile", "Block Arrows", ["rightArrow", "leftArrow", "upArrow", "downArrow", "leftRightArrow", "upDownArrow", "quadArrow", "leftRightUpArrow", "bentArrow", "uturnArrow",
            "leftUpArrow", "bentUpArrow", "curvedRightArrow", "curvedLeftArrow", "curvedUpArrow", "curvedDownArrow", "stripedRightArrow", "notchedRightArrow", "homePlate",
            "chevron", "rightArrowCallout", "downArrowCallout", "leftArrowCallout", "upArrowCallout", "leftRightArrowCallout", "quadArrowCallout", "circularArrow"]),
        ("Formelformen", "Equation Shapes", ["mathPlus", "mathMinus", "mathMultiply", "mathDivide", "mathEqual", "mathNotEqual"]),
        ("Flussdiagramm", "Flowchart", ["flowChartProcess", "flowChartAlternateProcess", "flowChartDecision", "flowChartInputOutput", "flowChartPredefinedProcess", "flowChartInternalStorage",
            "flowChartDocument", "flowChartMultidocument", "flowChartTerminator", "flowChartPreparation", "flowChartManualInput", "flowChartManualOperation", "flowChartConnector",
            "flowChartOffpageConnector", "flowChartPunchedCard", "flowChartPunchedTape", "flowChartSummingJunction", "flowChartOr", "flowChartCollate", "flowChartSort",
            "flowChartExtract", "flowChartMerge", "flowChartOnlineStorage", "flowChartDelay", "flowChartMagneticTape", "flowChartMagneticDisk", "flowChartMagneticDrum", "flowChartDisplay"]),
        ("Sterne und Banner", "Stars and Banners", ["irregularSeal1", "irregularSeal2", "star4", "star5", "star6", "star7", "star8", "star10", "star12", "star16", "star24", "star32",
            "ribbon2", "ribbon", "ellipseRibbon2", "ellipseRibbon", "verticalScroll", "horizontalScroll", "wave", "doubleWave"]),
        ("Legenden", "Callouts", ["wedgeRectCallout", "wedgeRoundRectCallout", "wedgeEllipseCallout", "cloudCallout", "borderCallout1", "borderCallout2", "borderCallout3",
            "accentCallout1", "accentCallout2", "accentCallout3", "callout1", "callout2", "callout3", "accentBorderCallout1", "accentBorderCallout2", "accentBorderCallout3"]),
    ];

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["line"] = "Linie", ["straightConnector1"] = "Pfeil", ["bentConnector3"] = "Gewinkelte Verbindung", ["curvedConnector3"] = "Gekrümmte Verbindung",
        ["rect"] = "Rechteck", ["roundRect"] = "Rechteck: abgerundete Ecken", ["snip1Rect"] = "Rechteck: eine Ecke abgeschnitten",
        ["ellipse"] = "Ellipse", ["triangle"] = "Gleichschenkliges Dreieck", ["rtTriangle"] = "Rechtwinkliges Dreieck", ["parallelogram"] = "Parallelogramm",
        ["trapezoid"] = "Trapez", ["diamond"] = "Raute", ["pentagon"] = "Fünfeck", ["hexagon"] = "Sechseck", ["octagon"] = "Achteck", ["plus"] = "Kreuz",
        ["can"] = "Zylinder", ["cube"] = "Würfel", ["donut"] = "Ring", ["heart"] = "Herz", ["lightningBolt"] = "Blitz", ["sun"] = "Sonne", ["moon"] = "Mond",
        ["cloud"] = "Wolke", ["smileyFace"] = "Smiley", ["arc"] = "Bogen", ["frame"] = "Rahmen", ["teardrop"] = "Träne",
        ["rightArrow"] = "Pfeil: nach rechts", ["leftArrow"] = "Pfeil: nach links", ["upArrow"] = "Pfeil: nach oben", ["downArrow"] = "Pfeil: nach unten",
        ["leftRightArrow"] = "Pfeil: nach links und rechts", ["upDownArrow"] = "Pfeil: nach oben und unten", ["quadArrow"] = "Pfeil: in vier Richtungen",
        ["chevron"] = "Pfeil: Chevron", ["homePlate"] = "Pfeil: Fünfeck", ["circularArrow"] = "Pfeil: gebogen",
        ["mathPlus"] = "Plus", ["mathMinus"] = "Minus", ["mathMultiply"] = "Multiplizieren", ["mathDivide"] = "Dividieren", ["mathEqual"] = "Gleich", ["mathNotEqual"] = "Ungleich",
        ["flowChartProcess"] = "Flussdiagramm: Prozess", ["flowChartDecision"] = "Flussdiagramm: Verzweigung", ["flowChartTerminator"] = "Flussdiagramm: Grenzstelle",
        ["flowChartDocument"] = "Flussdiagramm: Dokument", ["flowChartInputOutput"] = "Flussdiagramm: Daten", ["flowChartConnector"] = "Flussdiagramm: Verbindungsstelle",
        ["star4"] = "Stern: 4 Zacken", ["star5"] = "Stern: 5 Zacken", ["star6"] = "Stern: 6 Zacken", ["star8"] = "Stern: 8 Zacken", ["star12"] = "Stern: 12 Zacken",
        ["irregularSeal1"] = "Explosion: 8 Zacken", ["irregularSeal2"] = "Explosion: 14 Zacken", ["wave"] = "Welle", ["doubleWave"] = "Doppelwelle",
        ["wedgeRectCallout"] = "Sprechblase: rechteckig", ["wedgeRoundRectCallout"] = "Sprechblase: rechteckig mit abgerundeten Ecken",
        ["wedgeEllipseCallout"] = "Sprechblase: oval", ["cloudCallout"] = "Gedankenblase: wolkenförmig",
    };

    /// <summary>English PowerPoint's names of the same presets.</summary>
    private static readonly Dictionary<string, string> EnglishNames = new(StringComparer.Ordinal)
    {
        ["line"] = "Line", ["straightConnector1"] = "Line Arrow", ["bentConnector3"] = "Connector: Elbow", ["curvedConnector3"] = "Connector: Curved",
        ["rect"] = "Rectangle", ["roundRect"] = "Rectangle: Rounded Corners", ["snip1Rect"] = "Rectangle: Single Corner Snipped", ["ellipse"] = "Oval",
        ["triangle"] = "Isosceles Triangle", ["rtTriangle"] = "Right Triangle", ["parallelogram"] = "Parallelogram", ["trapezoid"] = "Trapezoid",
        ["diamond"] = "Diamond", ["pentagon"] = "Pentagon", ["hexagon"] = "Hexagon", ["octagon"] = "Octagon",
        ["plus"] = "Cross", ["can"] = "Cylinder", ["cube"] = "Cube", ["donut"] = "Circle: Hollow",
        ["heart"] = "Heart", ["lightningBolt"] = "Lightning Bolt", ["sun"] = "Sun", ["moon"] = "Moon",
        ["cloud"] = "Cloud", ["smileyFace"] = "Smiley Face", ["arc"] = "Arc", ["frame"] = "Frame",
        ["teardrop"] = "Teardrop", ["rightArrow"] = "Arrow: Right", ["leftArrow"] = "Arrow: Left", ["upArrow"] = "Arrow: Up",
        ["downArrow"] = "Arrow: Down", ["leftRightArrow"] = "Arrow: Left-Right", ["upDownArrow"] = "Arrow: Up-Down", ["quadArrow"] = "Arrow: Quad",
        ["chevron"] = "Arrow: Chevron", ["homePlate"] = "Arrow: Pentagon", ["circularArrow"] = "Arrow: Circular", ["mathPlus"] = "Plus Sign",
        ["mathMinus"] = "Minus Sign", ["mathMultiply"] = "Multiplication Sign", ["mathDivide"] = "Division Sign", ["mathEqual"] = "Equals",
        ["mathNotEqual"] = "Not Equal", ["flowChartProcess"] = "Flowchart: Process", ["flowChartDecision"] = "Flowchart: Decision", ["flowChartTerminator"] = "Flowchart: Terminator",
        ["flowChartDocument"] = "Flowchart: Document", ["flowChartInputOutput"] = "Flowchart: Data", ["flowChartConnector"] = "Flowchart: Connector", ["star4"] = "Star: 4 Points",
        ["star5"] = "Star: 5 Points", ["star6"] = "Star: 6 Points", ["star8"] = "Star: 8 Points", ["star12"] = "Star: 12 Points",
        ["irregularSeal1"] = "Explosion: 8 Points", ["irregularSeal2"] = "Explosion: 14 Points", ["wave"] = "Wave", ["doubleWave"] = "Double Wave",
        ["wedgeRectCallout"] = "Speech Bubble: Rectangle", ["wedgeRoundRectCallout"] = "Speech Bubble: Rectangle with Corners Rounded", ["wedgeEllipseCallout"] = "Speech Bubble: Oval", ["cloudCallout"] = "Thought Bubble: Cloud",
    };

    /// <summary>The categories with the presets the geometry engine knows (lines are drawn as lines).</summary>
    public static IReadOnlyList<ShapeCategory> Categories =>
        [.. Groups.Select(group => new ShapeCategory(T(group.German, group.English), [.. group.Presets.Where(preset => preset is "line" or "straightConnector1" || PresetGeometries.IsKnown(preset))]))
            .Where(category => category.Presets.Count > 0)];

    /// <summary>True for the presets drawn as a line from the press to the release.</summary>
    public static bool IsLine(string preset) => preset is "line" or "straightConnector1" or "bentConnector3" or "curvedConnector3";

    /// <summary>The name of a preset in the UI language (its id when ThixShow has none).</summary>
    public static string NameOf(string preset) => (IsGerman ? Names : EnglishNames).TryGetValue(preset, out var name) ? name : preset;
}
