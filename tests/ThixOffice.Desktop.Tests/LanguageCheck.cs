using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using MatDesktop;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Shell;

namespace ThixOffice.Desktop.Tests;

/// <summary>
/// The English check of an app of the suite (MatDesign docs/LANGUAGES.md, section 6), linked into every app's UI tests: the app is drawn in English exactly as
/// <c>--snapshot</c> draws it (the window with the sample, every scene of the app, the backstage pages, Einstellungen, Info, the cloud pages, the dialogs, the setup),
/// and every text a person reads or hears in each picture is looked at: the text of a text block, the content and header of a control, a watermark, a tooltip, the
/// name for a screen reader, the title, description, label and hint of MatDesktop's rows and fields. On top, every tab, group and item of the window's ribbon
/// (contextual tabs too) and every command (label, description, search words). A text with ä, ö, ü or ß or with a German word of <see cref="GermanWord"/> is a
/// finding, unless the app says it is data (the sample document, the formula language …).
/// </summary>
public static partial class LanguageCheck
{
    /// <summary>Texts that are German on purpose everywhere: the name of a language in itself.</summary>
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "Deutsch" };

    [GeneratedRegex(@"[äöüÄÖÜß]|\b(?:und|oder|nicht|kein|keine|keinen|mit|ohne|für|bei|auf|von|vom|zum|zur|der|die|das|den|dem|des|ist|sind|wird|werden|alle|Alle|Dokument|Dokumente|Datei|Dateien|Seite|Seiten|Tabelle|Zeile|Zeilen|Spalte|Spalten|Zelle|Zellen|Folie|Folien|Einfügen|Ansicht|Speichern|Schließen|Einstellungen|Abbrechen|Zurück|Suchen|Ersetzen|Neu|Neue|Neuer|Strg|Umschalt|Entf|Kennwort|Anmelden|Abmelden|Bearbeiten|Ordner|Drucken|Kopieren|Ausschneiden|Rückgängig|Wiederholen|Schriftart|Absatz|Formatvorlagen|Kommentar|Kommentare|Diagramm|Bild|Bilder|Formen|Ansichten|Beenden|Hilfe|Konto|Kalender|Termin|Kontakt|Kontakte|Personen|Nachricht|Abfrage|Datensatz|Feld|Felder|Daten|Formeln|Überprüfen|Entwurf|Übergänge|Animationen|Uhr|Heute|Gestern|Morgen|Ja|Nein)\b")]
    public static partial Regex GermanWord();

    /// <summary>
    /// The German machine the snapshots pretend to run on (OfficeSnapshot, FileSystemProbe, SamplePrinterSystem): Anna's folders and documents, the sample recent
    /// list and the printers. A person on that machine sees these names in any language.
    /// </summary>
    public static bool IsSnapshotMachine(string text) =>
        text.Contains(@"C:\Users\Anna", StringComparison.Ordinal)
        || text is "Dokumente"
        || text.StartsWith("Angebot Müller GmbH.", StringComparison.Ordinal)
        || text.StartsWith("Entwurf alt.", StringComparison.Ordinal)
        || text.StartsWith("Büro – ", StringComparison.Ordinal);

    /// <summary>
    /// Draws <paramref name="app"/> in English into <paramref name="folder"/> and returns the German texts found ("where: text"), without those of the snapshots' machine
    /// (<see cref="IsSnapshotMachine"/>) and those <paramref name="isData"/> calls data (where, text). The language is German again afterwards.
    /// </summary>
    public static IReadOnlyList<string> GermanTextsOf(OfficeApplication app, string folder, Func<string, string, bool> isData)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        void Look(string where, string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            text = text.Trim();
            if (!Allowed.Contains(text) && GermanWord().IsMatch(text) && !IsSnapshotMachine(text) && !isData(where, text))
            {
                found.Add($"{where}: {text}");
            }
        }

        OfficeApplication.ApplyLanguage("en");
        try
        {
            Assert.False(MatLanguage.IsGerman);
            OfficeSnapshot.InspectForTests = (topLevel, name) =>
            {
                if (name.EndsWith("-dark.png", StringComparison.Ordinal))
                {
                    return; // the same texts as in light
                }

                var where = name[..^"-light.png".Length];
                foreach (var text in TextsOf(topLevel))
                {
                    Look(where, text);
                }

                if (topLevel is OfficeWindow window && (where.EndsWith("-main", StringComparison.Ordinal)))
                {
                    LookAtCommands(window, Look);
                }
            };
            OfficeSnapshot.Render(app, folder);
        }
        finally
        {
            OfficeSnapshot.InspectForTests = null;
            OfficeApplication.ApplyLanguage("de");
        }

        return [.. found];
    }

    /// <summary>Every tab, group and item of the ribbon (contextual tabs too) and every command of the window.</summary>
    private static void LookAtCommands(OfficeWindow window, Action<string, string?> look)
    {
        var definition = window.RibbonDefinition;
        look("ribbon", definition.FileLabel);
        foreach (var tab in definition.Tabs)
        {
            look($"ribbon tab {tab.Id}", tab.Label);
            foreach (var group in tab.Groups)
            {
                look($"ribbon group {group.Id}", group.Label);
            }
        }

        foreach (var item in definition.AllItems())
        {
            look($"ribbon item {item.Id}", item.Label);
            look($"ribbon item {item.Id}", item.ToolTip);
        }

        foreach (var command in window.Commands.All)
        {
            look($"command {command.Id}", command.Label);
            look($"command {command.Id}", command.Description);
            foreach (var keyword in command.Keywords)
            {
                look($"command {command.Id} (search word)", keyword);
            }
        }
    }

    /// <summary>What a person reads or hears in a window or dialog, as it is drawn now.</summary>
    public static IEnumerable<string> TextsOf(TopLevel topLevel)
    {
        if (topLevel is Window { Title: { } title })
        {
            yield return title;
        }

        var controls = topLevel.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible)
            .Concat(topLevel.GetLogicalDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible))
            .Distinct();
        foreach (var control in controls)
        {
            foreach (var text in TextsOf(control))
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    yield return text.Trim();
                }
            }
        }
    }

    private static IEnumerable<string?> TextsOf(Control control)
    {
        yield return AutomationProperties.GetName(control);
        yield return ToolTip.GetTip(control) as string;
        switch (control)
        {
            case TextBlock block:
                yield return block.Text;
                break;
            case TextBox box:
                yield return box.Watermark;
                break;
            case MatSettingRow row:
                yield return row.Title;
                yield return row.Description;
                break;
            case MatFormField field:
                yield return field.Label;
                yield return field.Hint;
                break;
            case Avalonia.Controls.Primitives.HeaderedContentControl headered:
                yield return headered.Header as string;
                yield return headered.Content as string;
                break;
            case ContentControl content:
                yield return content.Content as string;
                break;
        }
    }
}
