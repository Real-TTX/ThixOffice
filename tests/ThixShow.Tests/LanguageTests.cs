using Avalonia.Headless.XUnit;
using ThixOffice.Desktop.Tests;

namespace ThixShow.Tests;

/// <summary>
/// ThixShow in English (MatDesign docs/LANGUAGES.md, section 6): every picture of the snapshots, the ribbon and every command show no German text (LanguageCheck), except what
/// <see cref="IsData"/> says is data.
/// </summary>
public sealed class LanguageTests
{
    [AvaloniaFact]
    public void ThixShow_speaks_english()
    {
        using var data = new TestData();

        var found = LanguageCheck.GermanTextsOf(TestData.App, Path.Combine(data.Folder, "english"), IsData);

        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    /// <summary>Data, not texts of the program: the sample deck "Jahresrückblick 2026" (name, slide titles, notes) and the sample MatDrive.</summary>
    private static bool IsData(string where, string text) =>
        text.Contains("Jahresrückblick 2026", StringComparison.Ordinal)
        || text.Contains("Neue Ziele im Norden", StringComparison.Ordinal)
        || text.Contains("Fragen und Diskussion", StringComparison.Ordinal)
        || text.StartsWith("Die Zahlen stammen", StringComparison.Ordinal)
        || text.StartsWith("Kundenpräsentation.", StringComparison.Ordinal);
}
