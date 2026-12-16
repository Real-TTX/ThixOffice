using Avalonia.Headless.XUnit;
using ThixOffice.Desktop.Tests;

namespace ThixContacts.Tests;

/// <summary>
/// ThixContacts in English (MatDesign docs/LANGUAGES.md, section 6): every picture of the snapshots, the ribbon and every command show no German text (LanguageCheck), except what
/// <see cref="IsData"/> says is data.
/// </summary>
public sealed class LanguageTests
{
    [AvaloniaFact]
    public void ThixContacts_speaks_english()
    {
        using var data = new TestData();

        var found = LanguageCheck.GermanTextsOf(TestData.App, Path.Combine(data.Folder, "english"), IsData);

        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    /// <summary>Data, not texts of the program: the sample contacts (notes, addresses, companies, categories).</summary>
    private static bool IsData(string where, string text) =>
        text.StartsWith("Ansprechpartnerin für das Projekt", StringComparison.Ordinal)
        || text.StartsWith("Leopoldstraße", StringComparison.Ordinal)
        || text is "Blau · Grün" or "Wagner & Söhne";
}
