using ThixOffice.Core.Business;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Editing;
using ThixWrite.Dialogs;

namespace ThixWrite.Editor;

/// <summary>Einfügen › Seiten (Deckblatt, Leere Seite), Text › Initiale and Links › Lesezeichen.</summary>
public static class InsertCommands
{
    /// <summary>The cover page designs: id, label, design.</summary>
    public static IReadOnlyList<(string Id, string Label, CoverDesign Design)> CoverDesigns =>
    [
        ("band", "Band", CoverDesign.Band),
        ("sidebar", T("Seitenleiste", "Sidebar"), CoverDesign.Sidebar),
        ("frame", T("Rahmen", "Frame"), CoverDesign.Frame),
    ];

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool HasEditor() => Editor() is not null;
        var commands = window.Commands;

        commands.Add(new OfficeCommand(WriteCommandIds.CoverPage, T("Deckblatt", "Cover Page"), () => Task.CompletedTask)
        {
            Icon = "template", CanExecute = HasEditor,
            Description = T("Setzt ein gestaltetes Deckblatt an den Anfang des Dokuments (ein vorhandenes wird ersetzt).", "Puts a designed cover page at the start of the document (an existing one is replaced)."), Keywords = IsGerman ? ["titelseite", "deckblatt", "cover"] : ["title page", "cover page", "cover"],
        });
        foreach (var (id, label, design) in CoverDesigns)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.CoverPage}.{id}", label, () =>
            {
                if (Editor() is { } editor)
                {
                    editor.CloseHeaderFooter();
                    editor.Session.InsertCoverPage(design, "[Titel des Dokuments]", "[Untertitel]", SettingsService.AuthorName, DateTime.Today);
                }
            })
            {
                Icon = "template", CanExecute = HasEditor, IsSearchable = false,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.BlankPage, T("Leere Seite", "Blank Page"), () => Editor()?.Session.InsertBlankPage())
        {
            Icon = "file-new", CanExecute = HasEditor,
            Description = T("Fügt an der Einfügemarke eine leere Seite ein.", "Inserts a blank page at the insertion point."), Keywords = IsGerman ? ["seite", "leer", "einfügen"] : ["page", "blank", "insert"],
        });

        commands.Add(new OfficeCommand(WriteCommandIds.DropCap, T("Initiale", "Drop Cap"), () => Task.CompletedTask)
        {
            Icon = "font-grow", CanExecute = HasEditor,
            Description = T("Macht den ersten Buchstaben des Absatzes groß über mehrere Zeilen.", "Makes the first letter of the paragraph large across several lines."), Keywords = IsGerman ? ["initiale", "großbuchstabe", "anfangsbuchstabe"] : ["drop cap", "capital letter", "initial"],
        });
        commands.Add(new OfficeCommand($"{WriteCommandIds.DropCap}.none", T("Ohne", "None"), () => Editor()?.Session.SetDropCap(0))
        {
            Icon = "x", CanExecute = HasEditor, IsSearchable = false, IsChecked = () => Editor()?.Session.DropCapLines == 0,
        });
        commands.Add(new OfficeCommand($"{WriteCommandIds.DropCap}.drop", T("Im Text", "Dropped"), () => Editor()?.Session.SetDropCap(3))
        {
            Icon = "font-grow", CanExecute = HasEditor, IsSearchable = false, IsChecked = () => Editor()?.Session.DropCapLines > 0,
        });

        commands.Add(new OfficeCommand(WriteCommandIds.Bookmark, T("Lesezeichen", "Bookmark"), () => Editor() is { } editor ? BookmarkDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "tag", CanExecute = HasEditor,
            Description = T("Benennt eine Stelle des Dokuments als Textmarke; Links können zu ihr springen.", "Names a place in the document as a bookmark; links can jump to it."), Keywords = IsGerman ? ["textmarke", "lesezeichen", "sprungmarke"] : ["bookmark", "anchor", "jump"],
        });
    }
}
