using Avalonia.Headless.XUnit;
using ThixOffice.Desktop.Tests;

namespace ThixData.Tests;

/// <summary>
/// ThixData in English (MatDesign docs/LANGUAGES.md, section 6): every picture of the snapshots, the ribbon and every command show no German text (LanguageCheck), except what
/// <see cref="IsData"/> says is data.
/// </summary>
public sealed class LanguageTests
{
    [AvaloniaFact]
    public void ThixData_speaks_english()
    {
        using var data = new TestData();

        var found = LanguageCheck.GermanTextsOf(TestData.App, Path.Combine(data.Folder, "english"), IsData);

        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    /// <summary>Data, not texts of the program: the sample database "Kundenverwaltung" and its saved query "Preise erhöhen".</summary>
    private static bool IsData(string where, string text) =>
        text.Contains("Kundenverwaltung", StringComparison.Ordinal) || text is "Preise erhöhen";
}
