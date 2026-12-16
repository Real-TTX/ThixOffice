using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Model;

namespace ThixWrite.Editor;

/// <summary>Referenzen: Fußnote einfügen (Strg+Alt+F), Endnote einfügen (Strg+Alt+D), Nächste Fußnote.</summary>
public static class ReferenceCommands
{
    /// <summary>The entries of "Nächste Fußnote": (id suffix, label, kind, forward).</summary>
    public static IReadOnlyList<(string Id, string Label, NoteKind Kind, bool Forward)> NoteSteps =>
    [
        ("footnote.next", T("Nächste Fußnote", "Next Footnote"), NoteKind.Footnote, true),
        ("footnote.previous", T("Vorherige Fußnote", "Previous Footnote"), NoteKind.Footnote, false),
        ("endnote.next", T("Nächste Endnote", "Next Endnote"), NoteKind.Endnote, true),
        ("endnote.previous", T("Vorherige Endnote", "Previous Endnote"), NoteKind.Endnote, false),
    ];

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool InBody() => Editor() is { IsEditingHeaderFooter: false };
        bool HasNotes() => Editor() is { } editor && NoteNumbering.All(editor.Document.Content).Any();

        var commands = window.Commands;
        bool HasToc() => Editor()?.Document.Session.FindTableOfContents() is not null;
        commands.Add(new OfficeCommand(WriteCommandIds.Toc, T("Inhaltsverzeichnis", "Table of Contents"), () => InsertToc(Editor()))
        {
            Icon = "toc", CanExecute = InBody,
            Description = T("Fügt ein Inhaltsverzeichnis aus den Überschriften ein – mit Seitenzahlen und Links zu den Überschriften.", "Inserts a table of contents from the headings – with page numbers and links to the headings."),
            Keywords = IsGerman ? ["inhaltsverzeichnis", "verzeichnis", "inhalt", "toc", "gliederung"] : ["table of contents", "contents", "toc", "outline"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.TocInsert, T("Automatisches Verzeichnis", "Automatic Table"), () => InsertToc(Editor()))
        {
            Icon = "toc", CanExecute = InBody, IsSearchable = false,
            Description = T("Überschrift „Inhalt“ und die Überschriften 1 bis 3 mit Seitenzahlen.", "The heading “Contents” and headings 1 to 3 with page numbers."),
        });
        commands.Add(new OfficeCommand(WriteCommandIds.TocRemove, T("Inhaltsverzeichnis entfernen", "Remove Table of Contents"), () => Editor()?.Document.Session.RemoveTableOfContents())
        {
            Icon = "trash", CanExecute = HasToc, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(WriteCommandIds.TocUpdate, T("Tabelle aktualisieren", "Update Table"), () => Editor()?.Document.Session.UpdateTableOfContents())
        {
            Icon = "refresh", CanExecute = HasToc,
            Description = T("Aktualisiert das Inhaltsverzeichnis – neue Überschriften und Seitenzahlen.", "Updates the table of contents – new headings and page numbers."),
            Keywords = IsGerman ? ["inhaltsverzeichnis aktualisieren", "verzeichnis aktualisieren", "seitenzahlen", "toc"] : ["update table of contents", "update table", "page numbers", "toc"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.NavigationPane, T("Navigationsbereich", "Navigation Pane"), () => ToggleNavigation(Editor()))
        {
            Icon = "sidebar", CanExecute = () => Editor() is not null, IsChecked = () => Editor()?.ShowNavigation == true,
            Description = T("Zeigt die Überschriften des Dokuments links – ein Klick springt hin.", "Shows the headings of the document on the left – a click jumps there."),
            Keywords = IsGerman ? ["navigation", "navigationsbereich", "überschriften", "gliederung", "springen"] : ["navigation", "navigation pane", "headings", "outline", "jump"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.InsertFootnote, T("Fußnote einfügen", "Insert Footnote"), () => Editor()?.InsertNote(NoteKind.Footnote))
        {
            Icon = "footnote", Shortcut = "Ctrl+Alt+F", MacShortcut = "Ctrl+Alt+Shift+F", CanExecute = InBody,
            Description = T("Fügt an der Einfügemarke eine Fußnote ein – ihr Text steht unten auf der Seite.", "Inserts a footnote at the insertion point – its text is at the bottom of the page."),
            Keywords = IsGerman ? ["fußnote", "anmerkung", "quelle", "fussnote", "footnote"] : ["footnote", "note", "source", "citation"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.InsertEndnote, T("Endnote einfügen", "Insert Endnote"), () => Editor()?.InsertNote(NoteKind.Endnote))
        {
            Icon = "list-ordered", Shortcut = "Ctrl+Alt+D", MacShortcut = "Ctrl+Alt+E", CanExecute = InBody,
            Description = T("Fügt an der Einfügemarke eine Endnote ein – ihr Text steht am Ende des Dokuments.", "Inserts an endnote at the insertion point – its text is at the end of the document."),
            Keywords = IsGerman ? ["endnote", "anmerkung", "quelle", "literatur"] : ["endnote", "note", "source", "bibliography"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.NextFootnote, T("Nächste Fußnote", "Next Footnote"), () => Step(Editor(), NoteKind.Footnote, true))
        {
            Icon = "arrow-down", CanExecute = HasNotes,
            Description = T("Springt zur nächsten (oder vorherigen) Fuß- oder Endnote im Text.", "Goes to the next (or previous) footnote or endnote in the text."),
            Keywords = IsGerman ? ["nächste fußnote", "vorherige fußnote", "endnote", "springen"] : ["next footnote", "previous footnote", "endnote", "jump"],
        });
        foreach (var (id, label, kind, forward) in NoteSteps)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.NextFootnote}.{id}", label, () => Step(Editor(), kind, forward))
            {
                Icon = forward ? "arrow-down" : "arrow-up", CanExecute = HasNotes, IsSearchable = false,
            });
        }
    }

    /// <summary>Inhaltsverzeichnis: a new one at the caret; when the document has one already, that one is updated (Word asks, the result is the same).</summary>
    private static void InsertToc(WriteEditor? editor)
    {
        if (editor is null)
        {
            return;
        }

        editor.CloseHeaderFooter();
        var session = editor.Document.Session;
        if (!session.UpdateTableOfContents())
        {
            session.InsertTableOfContents();
        }

        editor.FocusDocument();
    }

    private static void ToggleNavigation(WriteEditor? editor)
    {
        if (editor is not null)
        {
            editor.ShowNavigation = !editor.ShowNavigation;
        }
    }

    private static void Step(WriteEditor? editor, NoteKind kind, bool forward)
    {
        if (editor is null)
        {
            return;
        }

        editor.CloseHeaderFooter();
        editor.Document.Session.NextNote(kind, forward);
        editor.FocusDocument();
    }
}
