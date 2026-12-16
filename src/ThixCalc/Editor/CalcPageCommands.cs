namespace ThixCalc.Editor;

/// <summary>The choices of Seitenlayout (margins, paper sizes, fit to pages) as German Excel names them.</summary>
public static partial class CalcPageCommands
{
    /// <summary>The margin presets (cm: top, bottom, left, right, header, footer), as Excel names them.</summary>
    public static IReadOnlyList<(string Id, string Label, double Top, double Bottom, double Left, double Right, double Header, double Footer)> MarginPresets =>
    [
        ("normal", T("Normal", "Normal"), 1.91, 1.91, 1.78, 1.78, 0.76, 0.76),
        ("wide", T("Breit", "Wide"), 2.54, 2.54, 2.54, 2.54, 1.27, 1.27),
        ("narrow", T("Schmal", "Narrow"), 1.91, 1.91, 0.64, 0.64, 0.76, 0.76),
    ];

    /// <summary>The paper sizes (mm, portrait).</summary>
    public static IReadOnlyList<(string Id, string Label, double Width, double Height)> PaperSizes =>
    [
        ("a4", T("A4 (21 × 29,7 cm)", "A4 (21 × 29.7 cm)"), 210, 297),
        ("a5", T("A5 (14,8 × 21 cm)", "A5 (14.8 × 21 cm)"), 148, 210),
        ("a3", T("A3 (29,7 × 42 cm)", "A3 (29.7 × 42 cm)"), 297, 420),
        ("letter", T("Letter (21,59 × 27,94 cm)", "Letter (21.59 × 27.94 cm)"), 215.9, 279.4),
        ("legal", T("Legal (21,59 × 35,56 cm)", "Legal (21.59 × 35.56 cm)"), 215.9, 355.6),
    ];

    /// <summary>Skalierung: no scaling, the sheet on one page, all columns on one page, all rows on one page.</summary>
    public static IReadOnlyList<(string Id, string Label, int Wide, int Tall)> FitChoices =>
    [
        ("none", T("Keine Skalierung", "No Scaling"), 0, 0),
        ("page", T("Blatt auf einer Seite darstellen", "Fit Sheet on One Page"), 1, 1),
        ("columns", T("Alle Spalten auf einer Seite darstellen", "Fit All Columns on One Page"), 1, 0),
        ("rows", T("Alle Zeilen auf einer Seite darstellen", "Fit All Rows on One Page"), 0, 1),
    ];
}
