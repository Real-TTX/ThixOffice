using ThixOffice.Core.Business;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Shell;
using ThixWrite.Dialogs;

namespace ThixWrite.Editor;

/// <summary>Einfügen › Link (Strg+K), Link entfernen, Link öffnen (also Strg+Klick on a link).</summary>
public static class LinkCommands
{
    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool HasEditor() => Editor() is not null;
        bool OnLink() => Editor()?.Session.LinkAtCaret is not null;

        var commands = window.Commands;
        commands.Add(new OfficeCommand(WriteCommandIds.Hyperlink, "Link", () => Editor() is { } editor ? HyperlinkDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "link", Shortcut = "Ctrl+K", CanExecute = HasEditor,
            Description = T("Verknüpft den markierten Text mit einer Webseite oder einer E-Mail-Adresse.", "Links the selected text to a web page or an email address."), Keywords = IsGerman ? ["link", "hyperlink", "verknüpfung", "url", "adresse"] : ["link", "hyperlink", "url", "address", "web page"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.HyperlinkRemove, T("Link entfernen", "Remove Link"), () => Editor()?.Session.RemoveHyperlink())
        {
            Icon = "x", CanExecute = OnLink, Description = T("Macht aus dem Link wieder gewöhnlichen Text.", "Turns the link back into ordinary text."),
        });
        commands.Add(new OfficeCommand(WriteCommandIds.HyperlinkOpen, T("Link öffnen", "Open Link"), () => Editor() is { Session.LinkAtCaret: { } link } editor ? Follow(window, editor, link) : Task.CompletedTask)
        {
            Icon = "external", CanExecute = OnLink, Description = T("Öffnet die Adresse des Links im Browser oder E-Mail-Programm.", "Opens the address of the link in the browser or email program."),
        });
    }

    /// <summary>Follows a link: one to a place in the document (a bookmark, the entries of a table of contents) moves the caret there, any other opens its address.</summary>
    public static Task Follow(OfficeWindow window, WriteEditor editor, ThixWrite.Core.Model.Hyperlink link)
    {
        if (string.IsNullOrEmpty(link.Uri) && link.Anchor is { } anchor)
        {
            editor.Session.GoToBookmark(anchor);
            editor.FocusDocument();
            return Task.CompletedTask;
        }

        return Open(window, link.Uri);
    }

    /// <summary>Opens a link's address through the business layer (only web pages and e-mail); a refusal shows a message.</summary>
    public static Task Open(OfficeWindow window, string? address) =>
        OfficeWindow.RunAsync(window, T("Link öffnen", "Open Link"), () =>
        {
            LinkService.Open(address, Ui.OpenExternal);
            return Task.FromResult(true);
        });
}
