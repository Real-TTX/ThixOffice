using ThixOffice.Core.Commands;
using ThixOffice.Core.Spelling;
using ThixOffice.Desktop.Shell;

namespace ThixWrite.Editor;

/// <summary>Überprüfen › Kommentare: Neuer Kommentar (Strg+Alt+K), Löschen, Vorheriger, Weiter, Kommentare anzeigen.</summary>
public static class ReviewCommands
{
    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool InBody() => Editor() is { IsEditingHeaderFooter: false, IsEditingNote: false };
        bool HasComments() => Editor() is { } editor && editor.Document.Session.Comments().Count > 0;
        bool OnComment() => Editor()?.Document.Session.CommentAtCaret is not null;

        var commands = window.Commands;
        commands.Add(new OfficeCommand(WriteCommandIds.Spelling, T("Rechtschreibung", "Spelling"), () => Editor() is { } editor ? CheckSpellingAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "spell-check", Shortcut = "F7", MacShortcut = "Ctrl+Alt+L",
            CanExecute = () => Editor() is { IsEditingHeaderFooter: false, IsEditingNote: false } editor && editor.Spelling.Checker is not null,
            Description = T("Prüft die Rechtschreibung von der Einfügemarke an – Wort für Wort, mit Vorschlägen.", "Checks the spelling from the insertion point on – word by word, with suggestions."),
            Keywords = IsGerman ? ["rechtschreibung", "rechtschreibprüfung", "korrektur", "tippfehler", "spelling", "prüfen"] : ["spelling", "spell check", "proofing", "typo", "check"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.WordCount, T("Wörter zählen", "Word Count"), () => Editor() is { } editor ? Dialogs.WordCountDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "file-text", CanExecute = () => Editor() is not null,
            Description = T("Zählt Seiten, Wörter, Zeichen und Absätze – des Dokuments oder der Markierung.", "Counts pages, words, characters and paragraphs – of the document or the selection."),
            Keywords = IsGerman ? ["wörter zählen", "wortanzahl", "zeichen", "statistik", "anzahl"] : ["word count", "number of words", "characters", "statistics", "count"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.Language, T("Sprache", "Language"), () => { })
        {
            Icon = "globe", CanExecute = () => Editor() is not null && LanguageChoices().Count > 0,
            Description = T("Legt fest, in welcher Sprache die Rechtschreibung geprüft wird.", "Sets the language the spelling is checked in."),
            Keywords = IsGerman ? ["sprache", "korrekturhilfen", "rechtschreibung sprache"] : ["language", "proofing tools", "spelling language"],
        });
        foreach (var tag in LanguageChoices())
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.Language}.{tag}", SpellingService.DisplayName(tag), () => Editor()?.Document.Session.SetLanguage(tag))
            {
                Icon = "globe", IsSearchable = false, CanExecute = () => Editor() is not null,
                IsChecked = () => Editor() is { } editor && SpellingService.Resolve(editor.Document.Session.Language) is { } used && string.Equals(used, tag, StringComparison.OrdinalIgnoreCase),
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.NewComment, T("Neuer Kommentar", "New Comment"), () => Editor()?.AddComment())
        {
            Icon = "comment", Shortcut = "Ctrl+Alt+K", CanExecute = InBody,
            Description = T("Fügt einen Kommentar zum markierten Text (oder zum Wort an der Einfügemarke) hinzu.", "Adds a comment to the selected text (or to the word at the insertion point)."),
            Keywords = IsGerman ? ["kommentar", "anmerkung", "notiz", "kommentieren", "comment"] : ["comment", "annotation", "note", "remark"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.DeleteComment, T("Löschen", "Delete"), () => DeleteAtCaret(Editor()))
        {
            Icon = "trash", CanExecute = HasComments,
            Description = T("Löscht den Kommentar an der Einfügemarke – oder alle Kommentare des Dokuments.", "Deletes the comment at the insertion point – or every comment of the document."),
            Keywords = IsGerman ? ["kommentar löschen", "kommentare entfernen"] : ["delete comment", "remove comments"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.DeleteCommentOne, T("Löschen", "Delete"), () => DeleteAtCaret(Editor()))
        {
            Icon = "trash", CanExecute = OnComment, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(WriteCommandIds.DeleteAllComments, T("Alle Kommentare im Dokument löschen", "Delete All Comments in Document"), () => Editor()?.Document.Session.DeleteAllComments())
        {
            Icon = "trash", CanExecute = HasComments,
            Description = T("Löscht alle Kommentare – der Text bleibt.", "Deletes every comment – the text stays."), Keywords = IsGerman ? ["alle kommentare löschen"] : ["delete all comments"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PreviousComment, T("Vorheriger", "Previous"), () => Step(Editor(), forward: false))
        {
            Icon = "chevron-left", CanExecute = HasComments, Description = T("Springt zum vorherigen Kommentar.", "Goes to the previous comment."), Keywords = IsGerman ? ["vorheriger kommentar"] : ["previous comment"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.NextComment, T("Weiter", "Next"), () => Step(Editor(), forward: true))
        {
            Icon = "chevron-right", CanExecute = HasComments, Description = T("Springt zum nächsten Kommentar.", "Goes to the next comment."), Keywords = IsGerman ? ["nächster kommentar"] : ["next comment"],
        });
        bool HasRevisions() => Editor()?.Document.Session.HasRevisions == true;
        commands.Add(new OfficeCommand(WriteCommandIds.TrackChanges, T("Änderungen nachverfolgen", "Track Changes"), () =>
        {
            if (Editor() is { } editor)
            {
                editor.Document.Session.RevisionAuthor = ThixOffice.Core.Business.SettingsService.AuthorName;
                editor.Document.Session.SetTrackChanges(!editor.Document.Session.TrackChanges);
            }
        })
        {
            Icon = "edit", Shortcut = "Ctrl+Shift+E", CanExecute = () => Editor() is not null, IsChecked = () => Editor()?.Document.Session.TrackChanges == true,
            Description = T("Zeichnet jede Änderung mit Autor und Zeit auf, damit sie angenommen oder abgelehnt werden kann.", "Records every change with author and time, so that it can be accepted or rejected."),
            Keywords = IsGerman ? ["änderungen nachverfolgen", "überarbeiten", "track changes", "markup"] : ["track changes", "revisions", "markup"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.Markup, "Markup", () => { })
        {
            Icon = "eye", CanExecute = () => Editor() is not null,
            Description = T("Wie Änderungen gezeigt werden: alle Markups, einfaches Markup, keines oder das Original.", "How changes are shown: all markup, simple markup, none or the original."), Keywords = IsGerman ? ["markup", "anzeige für überarbeitungen", "original"] : ["markup", "display for review", "original"],
        });
        foreach (var (id, label, view) in MarkupViews)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.Markup}.{id}", label, () => SetView(Editor(), view))
            {
                Icon = "eye", CanExecute = () => Editor() is not null, IsSearchable = false, IsChecked = () => Editor()?.Layout.RevisionView == view,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.AcceptRevision, T("Annehmen", "Accept"), () => Resolve(Editor(), accept: true))
        {
            Icon = "check", CanExecute = HasRevisions,
            Description = T("Nimmt die Änderung an der Einfügemarke (oder in der Markierung) an und geht zur nächsten.", "Accepts the change at the insertion point (or in the selection) and moves to the next one."), Keywords = IsGerman ? ["annehmen", "änderung annehmen"] : ["accept", "accept change"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.RejectRevision, T("Ablehnen", "Reject"), () => Resolve(Editor(), accept: false))
        {
            Icon = "x", CanExecute = HasRevisions,
            Description = T("Lehnt die Änderung an der Einfügemarke (oder in der Markierung) ab und geht zur nächsten.", "Rejects the change at the insertion point (or in the selection) and moves to the next one."), Keywords = IsGerman ? ["ablehnen", "änderung ablehnen"] : ["reject", "reject change"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PreviousRevision, T("Vorherige", "Previous"), () => Editor()?.Document.Session.NextRevision(forward: false))
        {
            Icon = "chevron-left", CanExecute = HasRevisions, Description = T("Springt zur vorherigen Änderung.", "Goes to the previous change."), Keywords = IsGerman ? ["vorherige änderung"] : ["previous change"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.NextRevision, T("Nächste", "Next"), () => Editor()?.Document.Session.NextRevision(forward: true))
        {
            Icon = "chevron-right", CanExecute = HasRevisions, Description = T("Springt zur nächsten Änderung.", "Goes to the next change."), Keywords = IsGerman ? ["nächste änderung"] : ["next change"],
        });

        commands.Add(new OfficeCommand(WriteCommandIds.ShowComments, T("Kommentare anzeigen", "Show Comments"), () => Toggle(Editor()))
        {
            Icon = "message-square", CanExecute = () => Editor() is not null, IsChecked = () => Editor()?.ShowComments == true,
            Description = T("Zeigt die Kommentare rechts neben den Seiten.", "Shows the comments to the right of the pages."), Keywords = IsGerman ? ["kommentare anzeigen", "kommentarbereich"] : ["show comments", "comments pane"],
        });
    }

    /// <summary>The "Markup" views: id, label, view.</summary>
    public static IReadOnlyList<(string Id, string Label, Core.Layout.RevisionView View)> MarkupViews =>
    [
        ("simple", T("Einfaches Markup", "Simple Markup"), Core.Layout.RevisionView.SimpleMarkup),
        ("all", T("Alle Markups", "All Markup"), Core.Layout.RevisionView.AllMarkup),
        ("none", T("Markup: keine", "No Markup"), Core.Layout.RevisionView.NoMarkup),
        ("original", "Original", Core.Layout.RevisionView.Original),
    ];

    private static void SetView(WriteEditor? editor, Core.Layout.RevisionView view)
    {
        if (editor is null)
        {
            return;
        }

        editor.Layout.RevisionView = view;
        editor.Layout.Update();
        editor.Surface.InvalidateMeasure();
        editor.Surface.InvalidateVisual();
        editor.ScheduleState();
    }

    /// <summary>Annehmen / Ablehnen, then on to the next change (Word's "… und weiter").</summary>
    private static void Resolve(WriteEditor? editor, bool accept)
    {
        if (editor is null)
        {
            return;
        }

        editor.CloseHeaderFooter();
        var session = editor.Document.Session;
        session.ResolveRevision(accept);
        session.NextRevision(forward: true);
        editor.FocusDocument();
    }

    /// <summary>The languages the Sprache menu offers: those the system can check (at most twelve, German and English first).</summary>
    public static IReadOnlyList<string> LanguageChoices() =>
        SpellingService.Languages
            .OrderBy(tag => tag.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? 0 : tag.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(tag => tag, StringComparer.OrdinalIgnoreCase)
            .Where(tag => tag.All(character => char.IsLetterOrDigit(character) || character == '-'))
            .Take(12)
            .ToList();

    /// <summary>Rechtschreibung (F7): the dialog steps through the unknown words from the caret on.</summary>
    private static async Task CheckSpellingAsync(OfficeWindow window, WriteEditor editor)
    {
        editor.CloseHeaderFooter();
        await Dialogs.SpellingDialog.ShowAsync(window, editor);
        editor.FocusDocument();
    }

    private static void DeleteAtCaret(WriteEditor? editor)
    {
        if (editor?.Document.Session.CommentAtCaret is { } placed)
        {
            editor.Document.Session.DeleteComment(placed.Reference);
        }
    }

    private static void Step(WriteEditor? editor, bool forward)
    {
        if (editor is null)
        {
            return;
        }

        editor.CloseHeaderFooter();
        editor.ShowComments = true;
        editor.Document.Session.NextComment(forward);
        editor.FocusDocument();
    }

    private static void Toggle(WriteEditor? editor)
    {
        if (editor is not null)
        {
            editor.ShowComments = !editor.ShowComments;
        }
    }
}
