using Avalonia.Headless.XUnit;
using ThixCalc.Core.Functions;
using ThixCalc.Core.Globalization;
using ThixOffice.Desktop.Tests;

namespace ThixCalc.Tests;

/// <summary>
/// ThixCalc in English (MatDesign docs/LANGUAGES.md, section 6): every picture of the snapshots, the ribbon and every command show no German text (LanguageCheck), except what
/// <see cref="IsData"/> says is data.
/// </summary>
public sealed class LanguageTests
{
    [AvaloniaFact]
    public void ThixCalc_speaks_english()
    {
        using var data = new TestData();

        var found = LanguageCheck.GermanTextsOf(TestData.App, Path.Combine(data.Folder, "english"), IsData);

        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    /// <summary>
    /// Data, not texts of the program: the formula language stays German (function names, their descriptions and arguments – the commands calc.function.* and
    /// what Funktion einfügen/Funktionsargumente/the tip show) and PivotTable captions go into the workbook ("Summe von Betrag").
    /// </summary>
    private static bool IsData(string where, string text) =>
        where.Contains("calc.function.", StringComparison.Ordinal)
        || Descriptions.Value.Contains(text)
        || text.StartsWith("Summe von ", StringComparison.Ordinal);

    private static readonly Lazy<HashSet<string>> Descriptions =
        new(() => FunctionHelp.All(CalcLocale.German).Select(info => info.Description).ToHashSet(StringComparer.Ordinal));
}
