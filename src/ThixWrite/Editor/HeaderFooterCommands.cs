using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Model;

namespace ThixWrite.Editor;

/// <summary>
/// Einfügen › Kopfzeile, Fußzeile, Seitenzahl and the contextual tab Kopf- und Fußzeile (shown while one is edited): fields,
/// "Erste Seite anders", "Gerade & ungerade Seiten unterschiedlich", "Kopf- und Fußzeile schließen".
/// </summary>
public static class HeaderFooterCommands
{
    /// <summary>The context of the contextual tab.</summary>
    public const string Context = "headerFooter";

    /// <summary>Einfügen › Seitenzahl: (id suffix, label, top, alignment).</summary>
    public static IReadOnlyList<(string Id, string Label, bool Top, ParagraphAlignment Alignment)> PageNumberPlaces =>
    [
        ("top.left", T("Seitenanfang, links", "Top of Page, Left"), true, ParagraphAlignment.Left),
        ("top.center", T("Seitenanfang, zentriert", "Top of Page, Center"), true, ParagraphAlignment.Center),
        ("top.right", T("Seitenanfang, rechts", "Top of Page, Right"), true, ParagraphAlignment.Right),
        ("bottom.left", T("Seitenende, links", "Bottom of Page, Left"), false, ParagraphAlignment.Left),
        ("bottom.center", T("Seitenende, zentriert", "Bottom of Page, Center"), false, ParagraphAlignment.Center),
        ("bottom.right", T("Seitenende, rechts", "Bottom of Page, Right"), false, ParagraphAlignment.Right),
    ];

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool HasEditor() => Editor() is not null;
        bool Editing() => Editor()?.IsEditingHeaderFooter == true;
        int Page() => Editor()?.CaretPage ?? 0;

        var commands = window.Commands;
        foreach (var footer in new[] { false, true })
        {
            var id = footer ? WriteCommandIds.Footer : WriteCommandIds.Header;
            var name = footer ? T("Fußzeile", "Footer") : T("Kopfzeile", "Header");
            commands.Add(new OfficeCommand(id, name, () => Editor()?.EditHeaderFooter(Page(), footer))
            {
                Icon = footer ? "footer" : "header", CanExecute = HasEditor,
                Description = footer ? T("Bearbeitet die Fußzeile – Text am unteren Rand jeder Seite.", "Edits the footer – text at the bottom of every page.") : T("Bearbeitet die Kopfzeile – Text am oberen Rand jeder Seite.", "Edits the header – text at the top of every page."),
                Keywords = footer ? (IsGerman ? ["fußzeile", "unten", "seitenende"] : ["footer", "bottom", "page bottom"]) : (IsGerman ? ["kopfzeile", "oben", "seitenanfang"] : ["header", "top", "page top"]),
            });
            commands.Add(new OfficeCommand($"{id}.edit", F("{0} bearbeiten", "Edit {0}", name), () => Editor()?.EditHeaderFooter(Page(), footer))
            {
                Icon = footer ? "footer" : "header", CanExecute = HasEditor, IsSearchable = false,
            });
            commands.Add(new OfficeCommand($"{id}.remove", F("{0} entfernen", "Remove {0}", name), () => Remove(Editor(), footer))
            {
                Icon = "trash", CanExecute = HasEditor, IsSearchable = false,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.PageNumber, T("Seitenzahl", "Page Number"), () => Editor()?.Document.Session.InsertPageNumber(top: false, ParagraphAlignment.Center))
        {
            Icon = "page-number", CanExecute = HasEditor,
            Description = T("Nummeriert die Seiten – oben oder unten, links, zentriert oder rechts.", "Numbers the pages – at the top or bottom, left, centered or right."), Keywords = IsGerman ? ["seitenzahl", "nummerierung", "seiten", "zahl"] : ["page number", "numbering", "pages", "number"],
        });
        foreach (var (id, label, top, alignment) in PageNumberPlaces)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.PageNumber}.{id}", label, () => Editor()?.Document.Session.InsertPageNumber(top, alignment))
            {
                Icon = "page-number", CanExecute = HasEditor, IsSearchable = false,
            });
        }

        // Kopf- und Fußzeile (contextual)
        commands.Add(new OfficeCommand(WriteCommandIds.HeaderFooterPage, T("Seitenzahl einfügen", "Insert Page Number"), () => Editor()?.Session.InsertField(FieldKind.Page))
        {
            Icon = "page-number", CanExecute = Editing, Description = T("Fügt an der Einfügemarke die Nummer der Seite ein.", "Inserts the number of the page at the insertion point."),
        });
        commands.Add(new OfficeCommand(WriteCommandIds.HeaderFooterPages, T("Seitenanzahl", "Number of Pages"), () => Editor()?.Session.InsertField(FieldKind.NumPages))
        {
            Icon = "file-text", CanExecute = Editing, Description = T("Fügt an der Einfügemarke die Anzahl der Seiten ein.", "Inserts the number of pages at the insertion point."),
        });
        commands.Add(new OfficeCommand(WriteCommandIds.HeaderFooterDate, T("Datum", "Date"), () => Editor()?.Session.InsertField(FieldKind.Date))
        {
            Icon = "calendar", CanExecute = Editing, Description = T("Fügt das Datum ein – es zeigt immer den heutigen Tag.", "Inserts the date – it always shows today."),
        });
        commands.Add(new OfficeCommand(WriteCommandIds.HeaderFooterFirstPage, T("Erste Seite anders", "Different First Page"), () => ToggleFirstPage(Editor()))
        {
            Icon = "file", CanExecute = Editing,
            IsChecked = () => Editor() is { } editor && editor.Document.Content.Sections[editor.Document.Session.CurrentSection].Properties.TitlePage,
            Description = T("Die erste Seite des Abschnitts bekommt eine eigene Kopf- und Fußzeile (z. B. keine).", "The first page of the section gets its own header and footer (for example none)."),
        });
        commands.Add(new OfficeCommand(WriteCommandIds.HeaderFooterEvenOdd, T("Gerade & ungerade Seiten unterschiedlich", "Different Odd & Even Pages"), () => ToggleEvenOdd(Editor()))
        {
            Icon = "columns", CanExecute = Editing,
            IsChecked = () => Editor()?.Document.Content.Settings.EvenAndOddHeaders == true,
            Description = T("Gerade Seiten bekommen eigene Kopf- und Fußzeilen.", "Even pages get their own headers and footers."),
        });
        commands.Add(new OfficeCommand(WriteCommandIds.HeaderFooterClose, T("Kopf- und Fußzeile schließen", "Close Header and Footer"), () => Editor()?.CloseHeaderFooter())
        {
            Icon = "x", CanExecute = Editing, Description = T("Zurück zum Text des Dokuments (Esc, Doppelklick in den Text).", "Back to the text of the document (Esc, double-click the text)."),
        });
    }

    /// <summary>Kopfzeile / Fußzeile entfernen: the one the caret's page shows (in the section that has it).</summary>
    private static void Remove(WriteEditor? editor, bool footer)
    {
        if (editor is null)
        {
            return;
        }

        editor.CloseHeaderFooter();
        var page = editor.Layout.Pages[editor.CaretPage];
        var kind = footer ? page.FooterKind : page.HeaderKind;
        var session = editor.Document.Session;
        session.SetHeaderFooter(session.DefiningSection(page.Section.Index, kind, footer), kind, footer, null);
    }

    /// <summary>"Erste Seite anders" changes which story the page shows: the editor opens the one the page shows now.</summary>
    private static void ToggleFirstPage(WriteEditor? editor)
    {
        if (editor is null)
        {
            return;
        }

        var (page, footer) = editor.EditedPlace;
        editor.CloseHeaderFooter();
        var session = editor.Document.Session;
        var section = editor.Layout.Pages[page].Section.Index;
        session.SetTitlePage(!editor.Document.Content.Sections[section].Properties.TitlePage, section);
        editor.EditHeaderFooter(page, footer);
    }

    private static void ToggleEvenOdd(WriteEditor? editor)
    {
        if (editor is null)
        {
            return;
        }

        var (page, footer) = editor.EditedPlace;
        editor.CloseHeaderFooter();
        editor.Document.Session.SetEvenAndOddHeaders(!editor.Document.Content.Settings.EvenAndOddHeaders);
        editor.EditHeaderFooter(page, footer);
    }
}
