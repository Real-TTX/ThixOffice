using Avalonia.Headless.XUnit;
using ThixOffice.Desktop.Tests;

namespace ThixWrite.Tests;

/// <summary>
/// ThixWrite in English (MatDesign docs/LANGUAGES.md, section 6): every picture of the snapshots, the ribbon and every command show no German text (LanguageCheck), except what
/// <see cref="IsData"/> says is data.
/// </summary>
public sealed class LanguageTests
{
    [AvaloniaFact]
    public void ThixWrite_speaks_english()
    {
        using var data = new TestData();

        var found = LanguageCheck.GermanTextsOf(TestData.App, Path.Combine(data.Folder, "english"), IsData);

        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    /// <summary>
    /// Data, not texts of the program: Word's colour sets (their names go into the document's theme) and watermarks (their text goes into the document), the
    /// sample report and the corpus documents the snapshots open.
    /// </summary>
    private static bool IsData(string where, string text) =>
        where.Contains("write.themeColors.", StringComparison.Ordinal)
        || where.Contains("write.watermark.", StringComparison.Ordinal)
        || text.Contains("Versandkostn", StringComparison.Ordinal) // the sample report's misspelt sentence (spelling dialog)
        || text is "Nächste Schritte" // a heading of the sample report (navigation pane)
        || text.StartsWith("Bilder und Formen", StringComparison.Ordinal); // the title of a corpus document
}
