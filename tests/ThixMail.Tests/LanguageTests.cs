using Avalonia.Headless.XUnit;
using ThixOffice.Desktop.Tests;

namespace ThixMail.Tests;

/// <summary>
/// ThixMail in English (MatDesign docs/LANGUAGES.md, section 6): every picture of the snapshots, the ribbon and every command show no German text (LanguageCheck), except what
/// <see cref="IsData"/> says is data.
/// </summary>
public sealed class LanguageTests
{
    [AvaloniaFact]
    public void ThixMail_speaks_english()
    {
        using var data = new TestData();

        var found = LanguageCheck.GermanTextsOf(TestData.App, Path.Combine(data.Folder, "english"), IsData);

        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    /// <summary>
    /// Data, not texts of the program: the sample mailbox, its calendar and contacts, and the own calendars "Eigene Kalender" / "Kalender" – their names are
    /// ThixCalendar's, synced byte for byte with it.
    /// </summary>
    private static bool IsData(string where, string text) =>
        text is "Kalender" or "Eigene Kalender"
        || Sample.Any(part => text.Contains(part, StringComparison.Ordinal));

    private static readonly string[] Sample =
    [
        "Nordlicht", "Donnerstag", "Herbstkollektion", "Workshop", "Beamer", "Messe Köln", "Koelnmesse", "Mittagessen mit Lena", "Kantine", "Sommerfest",
        "Tobias Krüger", "Jürgen Müller", "Abrechnung", "Beispiel Shop",
        // older mails of the sample: which of them a picture shows depends on the day of the run
        "Wartung am Wochenende", "Am Samstag zwischen 8 und 12 Uhr", "Angebot 2026-118", "Protokoll Auftakt",
    ];
}
