using ThixMail.Compose;
using ThixMail.Core;
using ThixMail.Core.Mime;
using ThixMail.Core.Model;
using ThixMail.Pages;
using ThixOffice.Core.Business;
using ThixOffice.Core.Commands;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;

namespace ThixMail.Editor;

/// <summary>
/// ThixMail's commands – what the ribbon, "Was möchten Sie tun?", the keys and the context menus run. Keys of the German Outlook: Strg+N neue E-Mail,
/// Strg+R Antworten, Strg+Umschalt+R Allen antworten, Strg+F Weiterleiten (in the German Outlook Strg+F forwards; searching is Strg+E or F3), Entf
/// löschen (with "Rückgängig"), Rücktaste archivieren, Strg+Q gelesen, Strg+U ungelesen, Einfg zur Nachverfolgung, Strg+Umschalt+V verschieben, F9
/// senden/empfangen, Strg+P drucken, F12 speichern unter. The Mac keeps ⌘ for Strg and uses Outlook for Mac's keys where they differ (⌘J forward,
/// ⌘T/⇧⌘T read/unread, ⇧⌘M move, ⌘K send/receive, ⌥⌘F search).
/// </summary>
public static class MailCommands
{
    public static void Add(OfficeWindow window)
    {
        MailEditor Editor() => (MailEditor)window.Editor;
        bool Open() => window.Editor is MailEditor { Document.IsClosed: false };
        bool HasOne() => Open() && window.Editor is MailEditor { Current: not null };
        bool HasSome() => Open() && window.Editor is MailEditor editor && editor.SelectedIds.Count > 0;
        bool HasAccount() => Open() && window.Editor is MailEditor editor && editor.Document.Accounts.Accounts.Count > 0;
        bool HasFolder() => Open() && window.Editor is MailEditor { CurrentFolder: not null };
        bool HasOwnFolder() => Open() && window.Editor is MailEditor { CurrentFolder.Role: FolderRole.None };
        var commands = new OfficeCommandRegistry(); // gathered here, then registered on the window for the view "E-Mail" (see the end)

        commands.Add(new OfficeCommand(MailCommandIds.NewMail, T("Neue E-Mail", "New Email"), () => NewMailAsync(window))
        {
            Icon = "mail",
            Shortcut = "Ctrl+N",
            Description = T("Schreibt eine neue E-Mail in einem eigenen Fenster.", "Writes a new email in a window of its own."),
            Keywords = IsGerman ? ["neu", "schreiben", "verfassen", "nachricht", "mail"] : ["new", "write", "compose", "message", "mail"],
            CanExecute = HasAccount,
        });
        commands.Add(new OfficeCommand(MailCommandIds.Reply, T("Antworten", "Reply"), () => ReplyAsync(window, DraftOrigin.Reply))
        {
            Icon = "back",
            Shortcut = "Ctrl+R",
            Description = T("Antwortet dem Absender der ausgewählten Nachricht.", "Replies to the sender of the selected message."),
            Keywords = IsGerman ? ["antwort", "reply", "zurückschreiben"] : ["reply", "answer", "respond"],
            CanExecute = HasOne,
        });
        commands.Add(new OfficeCommand(MailCommandIds.ReplyAll, T("Allen antworten", "Reply All"), () => ReplyAsync(window, DraftOrigin.ReplyAll))
        {
            Icon = "users",
            Shortcut = "Ctrl+Shift+R",
            Description = T("Antwortet dem Absender und allen anderen Empfängern.", "Replies to the sender and all other recipients."),
            Keywords = IsGerman ? ["antwort", "alle", "reply all"] : ["reply", "all", "reply all"],
            CanExecute = HasOne,
        });
        commands.Add(new OfficeCommand(MailCommandIds.Forward, T("Weiterleiten", "Forward"), () => ReplyAsync(window, DraftOrigin.Forward))
        {
            Icon = "arrow-right",
            Shortcut = "Ctrl+F",
            MacShortcut = "Ctrl+J",
            Description = T("Leitet die ausgewählte Nachricht mit ihren Anlagen weiter.", "Forwards the selected message with its attachments."),
            Keywords = IsGerman ? ["weiterleiten", "forward", "senden an"] : ["forward", "send to", "pass on"],
            CanExecute = HasOne,
        });
        commands.Add(new OfficeCommand(MailCommandIds.Delete, T("Löschen", "Delete"), () => DeleteAsync(window, Editor(), Editor().SelectedIds))
        {
            Icon = "trash",
            Shortcut = "Delete",
            MacShortcut = "Ctrl+Back",
            Description = T("Verschiebt die ausgewählten Nachrichten nach „Gelöschte Elemente“ – „Rückgängig“ holt sie zurück.", "Moves the selected messages to “Deleted Items” – “Undo” brings them back."),
            Keywords = IsGerman ? ["entfernen", "papierkorb", "weg"] : ["remove", "trash", "delete"],
            CanExecute = HasSome,
            YieldsToTextField = true,
        });
        commands.Add(new OfficeCommand(MailCommandIds.Archive, T("Archivieren", "Archive"), () => Editor().Run(() =>
        {
            var editor = Editor();
            var ids = editor.SelectedIds;
            editor.Session.Archive(ids);
            window.ShowMessage(ids.Count == 1 ? T("1 Element wurde archiviert.", "1 item was archived.") : F("{0} Elemente wurden archiviert.", "{0} items were archived.", ids.Count), InfoSeverity.Info, isClosable: true, T("Rückgängig", "Undo"), () => window.Document.Undo());
        }))
        {
            Icon = "archive",
            Shortcut = "Back",
            Description = T("Verschiebt die ausgewählten Nachrichten in den Ordner „Archiv“ des Kontos.", "Moves the selected messages to the account’s “Archive” folder."),
            Keywords = IsGerman ? ["archiv", "ablegen", "aufräumen"] : ["archive", "file", "clean up"],
            CanExecute = HasSome,
            YieldsToTextField = true,
        });
        commands.Add(new OfficeCommand(MailCommandIds.Move, T("Verschieben", "Move"), () => MoveAsync(window, Editor()))
        {
            Icon = "folder",
            Shortcut = "Ctrl+Shift+V",
            MacShortcut = "Ctrl+Shift+M",
            Description = T("Verschiebt die ausgewählten Nachrichten in einen anderen Ordner (auch per Ziehen auf den Ordner).", "Moves the selected messages to another folder (also by dragging them onto the folder)."),
            Keywords = IsGerman ? ["verschieben", "ordner", "ablegen"] : ["move", "folder", "file"],
            CanExecute = HasSome,
        });
        commands.Add(new OfficeCommand(MailCommandIds.MarkRead, T("Als gelesen markieren", "Mark as Read"), () => Editor().Run(() => Editor().Session.SetRead(Editor().SelectedIds, true)))
        {
            Icon = "check",
            Shortcut = "Ctrl+Q",
            MacShortcut = "Ctrl+T",
            Description = T("Markiert die ausgewählten Nachrichten als gelesen.", "Marks the selected messages as read."),
            Keywords = IsGerman ? ["gelesen", "markieren"] : ["read", "mark"],
            CanExecute = HasSome,
        });
        commands.Add(new OfficeCommand(MailCommandIds.MarkUnread, T("Als ungelesen markieren", "Mark as Unread"), () => Editor().Run(() => Editor().Session.SetRead(Editor().SelectedIds, false)))
        {
            Icon = "mail",
            Shortcut = "Ctrl+U",
            MacShortcut = "Ctrl+Shift+T",
            Description = T("Markiert die ausgewählten Nachrichten als ungelesen.", "Marks the selected messages as unread."),
            Keywords = IsGerman ? ["ungelesen", "neu", "markieren"] : ["unread", "new", "mark"],
            CanExecute = HasSome,
        });
        commands.Add(new OfficeCommand(MailCommandIds.ToggleRead, T("Ungelesen/Gelesen", "Unread/Read"), () => Editor().Run(() =>
        {
            var editor = Editor();
            var headers = editor.Document.Store.Headers(editor.SelectedIds);
            editor.Session.SetRead(editor.SelectedIds, headers.Any(h => !h.IsRead));
        }))
        {
            Icon = "mail",
            Description = T("Markiert die ausgewählten Nachrichten als gelesen oder ungelesen.", "Marks the selected messages as read or unread."),
            Keywords = IsGerman ? ["gelesen", "ungelesen"] : ["read", "unread"],
            CanExecute = HasSome,
        });
        commands.Add(new OfficeCommand(MailCommandIds.Flag, T("Zur Nachverfolgung", "Follow Up"), () => Editor().Run(() =>
        {
            var editor = Editor();
            var headers = editor.Document.Store.Headers(editor.SelectedIds);
            editor.Session.SetFlagged(editor.SelectedIds, headers.Any(h => !h.IsFlagged));
        }))
        {
            Icon = "pin",
            Shortcut = "Insert",
            MacShortcut = "Ctrl+Shift+G",
            Description = T("Kennzeichnet die ausgewählten Nachrichten zur Nachverfolgung – oder nimmt die Kennzeichnung weg.", "Flags the selected messages for follow-up – or clears the flag."),
            Keywords = IsGerman ? ["kennzeichnen", "flagge", "markieren", "wichtig", "nachverfolgung"] : ["flag", "mark", "important", "follow up"],
            CanExecute = HasSome,
            IsChecked = () => window.Editor is MailEditor { Current.IsFlagged: true },
        });
        commands.Add(new OfficeCommand(MailCommandIds.Categorize, T("Kategorisieren", "Categorize"), () => CategorizeAsync(window, Editor()))
        {
            Icon = "tag",
            Description = T("Gibt den ausgewählten Nachrichten eine Kategorie – oder nimmt sie wieder weg.", "Gives the selected messages a category – or takes it away again."),
            Keywords = IsGerman ? ["kategorie", "farbe", "markieren", "schlagwort"] : ["category", "color", "mark", "tag"],
            CanExecute = HasSome,
        });
        commands.Add(new OfficeCommand(MailCommandIds.Search, T("Suchen", "Search"), () => Editor().FocusSearch())
        {
            Icon = "search",
            Shortcut = "Ctrl+E",
            MacShortcut = "Ctrl+Alt+F",
            Description = T("Sucht in Betreff, Absender, Empfängern und Text – im Ordner oder in allen Ordnern.", "Searches subject, sender, recipients and text – in the folder or in all folders."),
            Keywords = IsGerman ? ["suchen", "finden", "filter"] : ["search", "find", "filter"],
        });
        commands.Add(new OfficeCommand("mail.searchF3", T("Suchen (F3)", "Search (F3)"), () => Editor().FocusSearch()) { Icon = "search", Shortcut = "F3", IsSearchable = false });
        commands.Add(new OfficeCommand(MailCommandIds.Copy, T("Kopieren", "Copy"), () => CopyAsync(window, Editor()))
        {
            Icon = "copy",
            Shortcut = "Ctrl+C",
            Description = T("Kopiert den markierten Text der Nachricht.", "Copies the selected text of the message."),
            YieldsToTextField = true,
            IsSearchable = false,
        });
        commands.Add(new OfficeCommand(MailCommandIds.SelectAll, T("Alle auswählen", "Select All"), () => Editor().List.SelectAll())
        {
            Icon = "check-square",
            Shortcut = "Ctrl+A",
            YieldsToTextField = true,
            IsSearchable = false,
        });
        commands.Add(new OfficeCommand(MailCommandIds.OpenMessage, T("Öffnen", "Open"), () => OpenMessageAsync(window, Editor()))
        {
            Icon = "external",
            Shortcut = "Ctrl+O",
            Description = T("Öffnet die ausgewählte Nachricht in einem eigenen Fenster (ein Entwurf öffnet sich zum Bearbeiten).", "Opens the selected message in a window of its own (a draft opens for editing)."),
            CanExecute = HasOne,
        });
        commands.Add(new OfficeCommand(MailCommandIds.SaveAs, T("Speichern unter", "Save As"), () => SaveAsAsync(window, Editor()))
        {
            Icon = "save-as",
            Shortcut = "F12",
            MacShortcut = "Ctrl+Shift+S",
            Description = T("Speichert die ausgewählte Nachricht als .eml-Datei.", "Saves the selected message as an .eml file."),
            Keywords = IsGerman ? ["speichern", "eml", "datei", "exportieren"] : ["save", "eml", "file", "export"],
            CanExecute = HasOne,
        });
        commands.Add(new OfficeCommand(MailCommandIds.Print, T("Drucken", "Print"), () => window.ShowBackstage(MailPrintPage.PageId))
        {
            Icon = "print",
            Shortcut = "Ctrl+P",
            Description = T("Druckt die ausgewählte Nachricht – in der Ansicht Kalender den Kalender (Tages-, Wochen- oder Monatsformat).", "Prints the selected message – in the Calendar view the calendar (daily, weekly or monthly style)."),
            Keywords = IsGerman ? ["drucken", "pdf", "papier", "kalender"] : ["print", "pdf", "paper", "calendar"],
            CanExecute = () => HasOne() || window.Editor is MailEditor { ActiveView: MailArea.Calendar, CalendarView: not null },
        });

        // Senden/Empfangen
        commands.Add(new OfficeCommand(MailCommandIds.SendReceive, T("Alle Ordner senden/empfangen", "Send/Receive All Folders"), () => Editor().Run(() => Editor().Document.SendReceiveAll()))
        {
            Icon = "refresh",
            Shortcut = "F9",
            MacShortcut = "Ctrl+K",
            Description = T("Sendet den Postausgang und holt neue Nachrichten in allen Ordnern aller Konten.", "Sends the Outbox and gets new messages in all folders of all accounts."),
            Keywords = IsGerman ? ["senden", "empfangen", "abrufen", "aktualisieren", "synchronisieren"] : ["send", "receive", "get", "refresh", "sync"],
            CanExecute = () => HasAccount() && !Editor().Document.IsWorkingOffline,
        });
        commands.Add(new OfficeCommand(MailCommandIds.WorkOffline, T("Offline arbeiten", "Work Offline"), () => Editor().Document.SetWorkingOfflineAsync(!Editor().Document.IsWorkingOffline))
        {
            Icon = "power",
            Description = T("Trennt alle Verbindungen. Was Sie tun und senden, wartet, bis Sie wieder online arbeiten.", "Disconnects all connections. What you do and send waits until you work online again."),
            Keywords = IsGerman ? ["offline", "online", "verbindung", "trennen"] : ["offline", "online", "connection", "disconnect"],
            IsChecked = () => window.Editor is MailEditor { Document.IsWorkingOffline: true },
        });

        // Ordner
        commands.Add(new OfficeCommand(MailCommandIds.NewFolder, T("Neuer Ordner", "New Folder"), () => NewFolderAsync(window, Editor()))
        {
            Icon = "folder-open",
            Description = T("Legt einen Ordner im gewählten Ordner (oder im Konto) an.", "Creates a folder in the selected folder (or in the account)."),
            Keywords = IsGerman ? ["ordner", "neu", "anlegen"] : ["folder", "new", "create"],
            CanExecute = () => Open() && window.Editor is MailEditor { CurrentNode.AccountId: not null },
        });
        commands.Add(new OfficeCommand(MailCommandIds.RenameFolder, T("Ordner umbenennen", "Rename Folder"), () => RenameFolderAsync(window, Editor()))
        {
            Icon = "edit",
            Description = T("Gibt dem gewählten Ordner einen neuen Namen.", "Gives the selected folder a new name."),
            Keywords = IsGerman ? ["ordner", "umbenennen", "name"] : ["folder", "rename", "name"],
            CanExecute = HasOwnFolder,
        });
        commands.Add(new OfficeCommand(MailCommandIds.DeleteFolder, T("Ordner löschen", "Delete Folder"), () => DeleteFolderAsync(window, Editor()))
        {
            Icon = "trash",
            Description = T("Löscht den gewählten Ordner mit seinen Nachrichten.", "Deletes the selected folder with its messages."),
            Keywords = IsGerman ? ["ordner", "löschen", "entfernen"] : ["folder", "delete", "remove"],
            CanExecute = HasOwnFolder,
        });
        commands.Add(new OfficeCommand(MailCommandIds.MarkAllRead, T("Alle als gelesen markieren", "Mark All as Read"), () => Editor().Run(() => Editor().Session.MarkAllRead(Editor().CurrentFolder!.Id)))
        {
            Icon = "check-circle",
            Description = T("Markiert alle Nachrichten des Ordners als gelesen.", "Marks all messages of the folder as read."),
            Keywords = IsGerman ? ["alle", "gelesen", "ordner"] : ["all", "read", "folder"],
            CanExecute = HasFolder,
        });
        commands.Add(new OfficeCommand(MailCommandIds.EmptyFolder, T("Ordner leeren", "Empty Folder"), () => EmptyFolderAsync(window, Editor()))
        {
            Icon = "broom",
            Description = T("Löscht alle Nachrichten des Ordners endgültig (etwa „Gelöschte Elemente“).", "Permanently deletes all messages of the folder (such as “Deleted Items”)."),
            Keywords = IsGerman ? ["leeren", "papierkorb", "endgültig"] : ["empty", "trash", "permanently"],
            CanExecute = HasFolder,
        });

        // Ansicht
        commands.Add(new OfficeCommand(MailCommandIds.PaneRight, T("Rechts", "Right"), () => Editor().Pane = ReadingPanePosition.Right)
        {
            Icon = "columns",
            Description = T("Zeigt den Lesebereich rechts neben der Liste.", "Shows the reading pane to the right of the list."),
            Keywords = IsGerman ? ["lesebereich", "rechts", "vorschau"] : ["reading pane", "right", "preview"],
            IsChecked = () => window.Editor is MailEditor { Pane: ReadingPanePosition.Right },
        });
        commands.Add(new OfficeCommand(MailCommandIds.PaneBottom, T("Unten", "Bottom"), () => Editor().Pane = ReadingPanePosition.Bottom)
        {
            Icon = "layers",
            Description = T("Zeigt den Lesebereich unter der Liste.", "Shows the reading pane below the list."),
            Keywords = IsGerman ? ["lesebereich", "unten", "vorschau"] : ["reading pane", "bottom", "preview"],
            IsChecked = () => window.Editor is MailEditor { Pane: ReadingPanePosition.Bottom },
        });
        commands.Add(new OfficeCommand(MailCommandIds.PaneOff, T("Aus", "Off"), () => Editor().Pane = ReadingPanePosition.Off)
        {
            Icon = "eye-off",
            Description = T("Blendet den Lesebereich aus (Nachrichten öffnen sich mit Doppelklick).", "Hides the reading pane (messages open with a double-click)."),
            Keywords = IsGerman ? ["lesebereich", "aus", "ausblenden"] : ["reading pane", "off", "hide"],
            IsChecked = () => window.Editor is MailEditor { Pane: ReadingPanePosition.Off },
        });
        commands.Add(new OfficeCommand(MailCommandIds.Conversations, T("Als Unterhaltungen anzeigen", "Show as Conversations"), () => Editor().SetConversations(!Editor().ShowsConversations))
        {
            Icon = "message-square",
            Description = T("Fasst Nachrichten mit demselben Gesprächsverlauf zu einer Zeile zusammen.", "Groups messages of the same conversation into one row."),
            Keywords = IsGerman ? ["unterhaltung", "konversation", "thread", "gruppieren"] : ["conversation", "thread", "group"],
            IsChecked = () => window.Editor is MailEditor { ShowsConversations: true },
        });
        commands.Add(new OfficeCommand(MailCommandIds.DensityCompact, T("Kompakt", "Compact"), () => Editor().SetCompact(true))
        {
            Icon = "list",
            Description = T("Zeigt mehr Nachrichten auf einmal (ohne Vorschautext).", "Shows more messages at once (without preview text)."),
            Keywords = IsGerman ? ["dichte", "kompakt", "eng"] : ["density", "compact", "tight"],
            IsChecked = () => window.Editor is MailEditor { IsCompact: true },
        });
        commands.Add(new OfficeCommand(MailCommandIds.DensityComfortable, T("Geräumig", "Roomy"), () => Editor().SetCompact(false))
        {
            Icon = "list-checks",
            Description = T("Zeigt zu jeder Nachricht die ersten Worte des Textes.", "Shows the first words of the text for every message."),
            Keywords = IsGerman ? ["dichte", "geräumig", "vorschau"] : ["density", "roomy", "preview"],
            IsChecked = () => window.Editor is MailEditor { IsCompact: false },
        });
        commands.Add(new OfficeCommand(MailCommandIds.FolderPane, T("Ordnerbereich", "Folder Pane"), () => Editor().SetFolderPane(!Editor().ShowsFolderPane))
        {
            Icon = "sidebar",
            Description = T("Blendet den Ordnerbereich ein oder aus.", "Shows or hides the folder pane."),
            Keywords = IsGerman ? ["ordnerbereich", "navigation", "seitenleiste"] : ["folder pane", "navigation", "sidebar"],
            IsChecked = () => window.Editor is MailEditor { ShowsFolderPane: true },
        });
        commands.Add(new OfficeCommand(MailCommandIds.LoadImages, T("Bilder laden", "Download Pictures"), () => Editor().LoadImagesAsync(always: false))
        {
            Icon = "image",
            Description = T("Lädt die blockierten Bilder dieser Nachricht aus dem Internet.", "Downloads the blocked pictures of this message from the internet."),
            Keywords = IsGerman ? ["bilder", "laden", "blockiert", "extern"] : ["pictures", "download", "blocked", "external"],
            CanExecute = () => window.Editor is MailEditor { Reader.ShowsImagesBar: true },
        });
        commands.Add(new OfficeCommand(MailCommandIds.AddSenderToContacts, T("Zu Kontakten hinzufügen", "Add to Contacts"), () => AddSenderAsync(window, Editor()))
        {
            Icon = "user",
            Description = T("Legt den Absender der ausgewählten Nachricht als Kontakt an (Personen in der MatCloud).", "Adds the sender of the selected message as a contact (People in MatCloud)."),
            Keywords = IsGerman ? ["kontakt", "absender", "adressbuch", "person", "speichern"] : ["contact", "sender", "address book", "person", "save"],
            CanExecute = () => HasOne() && Editor().Document.Pim.IsAvailable,
        });
        commands.Add(new OfficeCommand(MailCommandIds.NewFromTemplate, T("Neue E-Mail aus Vorlage", "New Email from Template"), () => NewFromTemplateAsync(window, Editor()))
        {
            Icon = "template",
            Description = T("Beginnt eine neue Nachricht mit Betreff und Text einer Vorlage (Vorlagen speichern Sie im Nachrichtenfenster).", "Starts a new message with the subject and text of a template (you save templates in the message window)."),
            Keywords = IsGerman ? ["vorlage", "neu", "muster", "template"] : ["template", "new", "pattern"],
            CanExecute = () => HasAccount() && Editor().Document.Accounts.Templates.Count > 0,
        });
        commands.Add(new OfficeCommand(MailCommandIds.CreateRule, T("Regel erstellen", "Create Rule"), () => CreateRuleAsync(window, Editor()))
        {
            Icon = "filter",
            Description = T("Legt eine Regel nach dem Absender und dem Betreff der ausgewählten Nachricht an.", "Creates a rule from the sender and subject of the selected message."),
            Keywords = IsGerman ? ["regel", "erstellen", "filter", "automatisch", "sortieren"] : ["rule", "create", "filter", "automatic", "sort"],
            CanExecute = HasOne,
        });
        commands.Add(new OfficeCommand(MailCommandIds.ManageRules, T("Regeln verwalten", "Manage Rules"), () => window.ShowSettings(MailSettings.RulesTab))
        {
            Icon = "list-checks",
            Description = T("Zeigt die Regeln: anlegen, ändern, ordnen, ein- und ausschalten.", "Shows the rules: create, change, order, switch on and off."),
            Keywords = IsGerman ? ["regeln", "verwalten", "filter", "benachrichtigungen", "automatisch"] : ["rules", "manage", "filter", "alerts", "automatic"],
            CanExecute = Open,
        });
        commands.Add(new OfficeCommand(MailCommandIds.RunRules, T("Regeln jetzt anwenden", "Run Rules Now"), () => Editor().Run(() =>
        {
            // the chosen folder, or – in Alle Posteingänge / a search folder – every Posteingang
            var folders = Editor().CurrentFolder is { } current ? [current.Id]
                : Editor().Document.Accounts.Accounts.Select(a => Editor().Document.Store.FolderByRole(a.Id, FolderRole.Inbox)?.Id).OfType<long>().ToList();
            var changed = folders.Sum(id => Editor().Session.ApplyRulesNow(id));
            window.ShowMessage(changed == 0 ? T("Keine Nachricht in diesem Ordner passt zu einer Regel.", "No message in this folder matches a rule.") : changed == 1 ? T("Eine Nachricht wurde nach den Regeln geändert.", "One message was changed by the rules.")
                : F("{0} Nachrichten wurden nach den Regeln geändert.", "{0} messages were changed by the rules.", changed), InfoSeverity.Success, isClosable: true);
        }))
        {
            Icon = "play",
            Description = T("Wendet die eingeschalteten Regeln auf alle Nachrichten des aktuellen Ordners an (rückgängig zu machen).", "Applies the rules that are on to all messages of the current folder (can be undone)."),
            Keywords = IsGerman ? ["regeln", "anwenden", "ausführen", "jetzt"] : ["rules", "apply", "run", "now"],
            CanExecute = () => HasAccount() && Editor().Document.Accounts.Rules.Any(r => r.IsEnabled),
        });
        commands.Add(new OfficeCommand(MailCommandIds.AddAccount, T("Konto hinzufügen", "Add Account"), () => window.ShowBackstage(AccountsPage.PageId))
        {
            Icon = "user",
            Description = T("Richtet ein E-Mail-Konto ein (IMAP und SMTP; die Einstellungen werden meist selbst gefunden).", "Sets up an email account (IMAP and SMTP; the settings are usually found by themselves)."),
            Keywords = IsGerman ? ["konto", "einrichten", "imap", "smtp", "hinzufügen", "postfach"] : ["account", "set up", "imap", "smtp", "add", "mailbox"],
        });

        // The mail commands act while the view "E-Mail" is shown (Kalender and Personen have their own Strg+N, Entf, Strg+E …); accounts and offline
        // work everywhere, Drucken also in the calendar (it prints the calendar there).
        var everywhere = new HashSet<string>(StringComparer.Ordinal) { MailCommandIds.AddAccount, MailCommandIds.WorkOffline, MailCommandIds.Print };
        bool InMail() => window.Editor is MailEditor { ActiveView: MailArea.Mail };
        foreach (var command in commands.All)
        {
            var always = everywhere.Contains(command.Id);
            window.Commands.Add(new OfficeCommand(command.Id, command.Label, () => command.ExecuteAsync())
            {
                Icon = command.Icon,
                Shortcut = command.Shortcut,
                MacShortcut = command.MacShortcut,
                Description = command.Description,
                Keywords = command.Keywords,
                CanExecute = () => (always || InMail()) && command.IsEnabled,
                IsChecked = command.IsChecked,
                IsSearchable = command.IsSearchable,
                SearchPenalty = command.SearchPenalty,
                YieldsToTextField = command.YieldsToTextField,
            });
        }
    }

    /// <summary>"Zu Kontakten hinzufügen": the contact dialog with the sender's name and address (an existing contact of that address opens instead).</summary>
    private static async Task AddSenderAsync(OfficeWindow window, MailEditor editor)
    {
        if (editor.Current is not { } header || editor.Document.Pim.People is not { } people)
        {
            return;
        }

        var address = header.From.Address;
        var existing = people.People.FirstOrDefault(p => p.Data.Emails.Any(e => e.Value.Equals(address, StringComparison.OrdinalIgnoreCase)));
        var dialog = new ThixOffice.Pim.Desktop.People.ContactDialog(people, existing);
        if (existing is null)
        {
            var name = header.From.Name.Trim();
            var comma = name.IndexOf(',');
            var space = name.LastIndexOf(' ');
            (dialog.GivenName.Text, dialog.FamilyName.Text) = comma > 0 ? (name[(comma + 1)..].Trim(), name[..comma].Trim()) // "Schulz, Maria"
                : space > 0 ? (name[..space], name[(space + 1)..]) : (name, "");
            dialog.Emails.Rows[0].Box.Text = address;
        }

        if (await dialog.ShowAsync(window))
        {
            window.ShowMessage(existing is null ? F("„{0}“ ist jetzt in Ihren Kontakten.", "“{0}” is now in your contacts.", header.From.Display) : T("Der Kontakt wurde gespeichert.", "The contact was saved."), InfoSeverity.Success, isClosable: true);
        }
    }

    /// <summary>A new message to <paramref name="addresses"/> (Personen › E-Mail senden), from the first account.</summary>
    public static Task ComposeToAddressesAsync(OfficeWindow window, IReadOnlyList<string> addresses)
    {
        var editor = (MailEditor)window.Editor;
        var account = editor.Document.Accounts.Accounts.FirstOrDefault();
        if (account is null)
        {
            window.ShowBackstage(AccountsPage.PageId);
            return Task.CompletedTask;
        }

        var to = addresses.Select(address => new MailAddress("", address)).ToList();
        OpenComposer(window, WithSignature(editor.Document, new Draft { AccountId = account.Id, From = account.Sender, To = to }, account, reply: false));
        return Task.CompletedTask;
    }

    // ===== composing =====

    /// <summary>Opens a compose window for <paramref name="draft"/> (owned by the main window).</summary>
    public static ComposeWindow OpenComposer(OfficeWindow window, Draft draft)
    {
        var editor = (MailEditor)window.Editor;
        var compose = new ComposeWindow(editor.Document, draft, OfficeApplication.Instance.Logo);
        compose.Show(window);
        return compose;
    }

    internal static Task NewMailAsync(OfficeWindow window)
    {
        var editor = (MailEditor)window.Editor;
        var account = editor.CurrentFolder is { } folder ? editor.Document.Accounts.Account(folder.AccountId) : null;
        account ??= editor.Document.Accounts.Accounts.FirstOrDefault();
        if (account is null)
        {
            window.ShowBackstage(AccountsPage.PageId);
            return Task.CompletedTask;
        }

        OpenComposer(window, WithSignature(editor.Document, new Draft { AccountId = account.Id, From = account.Sender }, account, reply: false));
        return Task.CompletedTask;
    }

    /// <summary>A mailto: link of a message: a new message to its address (and subject).</summary>
    public static Task ComposeToAsync(OfficeWindow window, string mailto)
    {
        var editor = (MailEditor)window.Editor;
        var account = editor.Document.Accounts.Accounts.FirstOrDefault();
        if (account is null)
        {
            return Task.CompletedTask;
        }

        var rest = mailto[7..];
        var query = rest.IndexOf('?');
        var to = Uri.UnescapeDataString(query < 0 ? rest : rest[..query]);
        var subject = query < 0 ? "" : rest[(query + 1)..].Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2 && p[0].Equals("subject", StringComparison.OrdinalIgnoreCase))
            .Select(p => Uri.UnescapeDataString(p[1])).FirstOrDefault() ?? "";
        OpenComposer(window, WithSignature(editor.Document, new Draft { AccountId = account.Id, From = account.Sender, To = [new MailAddress("", to)], Subject = subject }, account, reply: false));
        return Task.CompletedTask;
    }

    /// <summary>The account's signature (new or reply) into the draft: below an empty line, above a quote.</summary>
    internal static Draft WithSignature(MailDocument document, Draft draft, MailAccount account, bool reply)
    {
        var signature = document.Accounts.Signature(reply ? account.ReplySignatureId : account.NewSignatureId);
        var block = signature is null ? "" : $"<div><br></div><div>{signature.Html}</div>";
        return draft with { Html = "<div><br></div>" + block + draft.Html };
    }

    private static async Task ReplyAsync(OfficeWindow window, DraftOrigin origin)
    {
        var editor = (MailEditor)window.Editor;
        if (editor.Current is not { } header || editor.Document.Accounts.Account(header.AccountId) is not { } account)
        {
            return;
        }

        var raw = await editor.Document.BodyAsync(header.Id, CancellationToken.None);
        var mail = raw is null
            ? new ReadMail { Subject = header.Subject, From = header.From, To = header.To, Cc = header.Cc, ReplyTo = header.ReplyTo, Date = header.Date, MessageId = header.MessageId, References = header.References, Html = "", Text = header.Preview }
            : MailReader.Read(raw);
        var draft = origin == DraftOrigin.Forward ? MailComposer.Forward(mail, account, header.Id) : MailComposer.Reply(mail, account, origin == DraftOrigin.ReplyAll, header.Id);
        OpenComposer(window, WithSignature(editor.Document, draft, account, reply: true));
    }

    private static async Task OpenMessageAsync(OfficeWindow window, MailEditor editor)
    {
        if (editor.Current is not { } header)
        {
            return;
        }

        var raw = await editor.Document.BodyAsync(header.Id, CancellationToken.None);
        if (raw is null)
        {
            window.ShowMessage(T("Der Text dieser Nachricht ist nicht auf diesem Computer und der Mailserver ist nicht erreichbar.", "The text of this message isn’t on this computer and the mail server can’t be reached."), InfoSeverity.Warning, isClosable: true);
            return;
        }

        var folder = editor.Document.Store.Folder(header.FolderId);
        if (folder?.Role == FolderRole.Drafts || header.Flags.HasFlag(MessageFlags.Draft))
        {
            var message = MailMime.Parse(raw);
            OpenComposer(window, MailComposer.FromMessage(MailReader.Read(message), message, header.AccountId) with { SavedDraft = header.Id });
            return;
        }

        new MessageWindow(window, MailReader.Read(raw), header).Show(window);
    }

    // ===== actions =====

    /// <summary>Entf: into Gelöschte Elemente with "Rückgängig" in the message bar; for good only after asking.</summary>
    public static async Task DeleteAsync(OfficeWindow window, MailEditor editor, IReadOnlyList<long> ids)
    {
        if (ids.Count == 0)
        {
            return;
        }

        if (editor.Session.DeletesForGood(ids)
            && !await QuestionDialog.ConfirmAsync(window, T("Endgültig löschen?", "Delete permanently?"),
                ids.Count == 1 ? T("Die Nachricht wird endgültig gelöscht und lässt sich nicht wiederherstellen.", "The message is deleted permanently and can’t be restored.") : F("{0} Nachrichten werden endgültig gelöscht und lassen sich nicht wiederherstellen.", "{0} messages are deleted permanently and can’t be restored.", ids.Count),
                T("Endgültig löschen", "Delete permanently"), isDestructive: true))
        {
            return;
        }

        var forGood = 0;
        editor.Run(() => forGood = editor.Session.Delete(ids));
        var moved = ids.Count - forGood;
        if (moved > 0)
        {
            window.ShowMessage(moved == 1 ? T("1 Element wurde gelöscht.", "1 item was deleted.") : F("{0} Elemente wurden gelöscht.", "{0} items were deleted.", moved), InfoSeverity.Info, isClosable: true, T("Rückgängig", "Undo"), () => window.Document.Undo());
        }
    }

    private static async Task MoveAsync(OfficeWindow window, MailEditor editor)
    {
        var ids = editor.SelectedIds;
        var header = editor.Document.Store.Header(ids.FirstOrDefault());
        if (header is null)
        {
            return;
        }

        // the account's own folders first, then those of the other accounts (a move there copies and deletes)
        var accounts = editor.Document.Accounts.Accounts.OrderBy(a => a.Id == header.AccountId ? 0 : 1).ThenBy(a => a.Order).ToList();
        var folders = accounts.SelectMany(a => editor.Document.Store.Folders(a.Id).Where(f => f.IsSelectable && f.Id != header.FolderId)
            .OrderBy(f => f.RoleOrder).ThenBy(f => f.Path, StringComparer.CurrentCultureIgnoreCase)).ToList();
        var dialog = new MoveDialog(folders, accounts.Count > 1 ? accounts.ToDictionary(a => a.Id, a => a.DisplayName) : null);
        if (await dialog.ShowAsync(window) && dialog.Chosen is { } target)
        {
            await editor.MoveAsync(ids, target.Id);
        }
    }

    private static async Task NewFromTemplateAsync(OfficeWindow window, MailEditor editor)
    {
        var dialog = new TemplateDialog(editor.Document);
        if (!await dialog.ShowAsync(window) || dialog.Chosen is not { } template)
        {
            return;
        }

        var account = editor.CurrentFolder is { } folder ? editor.Document.Accounts.Account(folder.AccountId) : null;
        account ??= editor.Document.Accounts.Accounts[0];
        OpenComposer(window, new Draft
        {
            AccountId = account.Id, From = account.Sender, Subject = template.Subject, Html = template.Html, Text = template.Text, To = template.To ?? [], Cc = template.Cc ?? [],
            Attachments = editor.Document.Accounts.TemplateAttachments(template.Id),
        });
    }

    /// <summary>"Regel erstellen": the rule dialog with the sender and the subject of the message (Outlook's "Regel erstellen …").</summary>
    private static async Task CreateRuleAsync(OfficeWindow window, MailEditor editor)
    {
        if (editor.Current is not { } message)
        {
            return;
        }

        var rules = editor.Document.Accounts.Rules;
        var template = new MailRule
        {
            Name = F("Von {0}", "From {0}", message.From.Display),
            AccountId = message.AccountId,
            FromContains = message.From.Address,
            Order = rules.Count == 0 ? 0 : rules.Max(r => r.Order) + 1,
        };
        var dialog = new RuleDialog(editor.Document, template, isNew: true);
        if (await dialog.ShowAsync(window) && dialog.Saved is { } saved)
        {
            window.ShowMessage(F("Die Regel „{0}“ gilt ab jetzt für neue Nachrichten.", "From now on the rule “{0}” applies to new messages.", saved.Name), InfoSeverity.Success, isClosable: true, T("Jetzt anwenden", "Run now"),
                () => _ = window.Commands.ExecuteAsync(MailCommandIds.RunRules));
        }
    }

    private static async Task CategorizeAsync(OfficeWindow window, MailEditor editor)
    {
        var known = editor.Document.Accounts.Categories.Select(c => c.Name)
            .Union(editor.Document.Store.Headers(editor.SelectedIds).SelectMany(h => h.Categories), StringComparer.OrdinalIgnoreCase).ToList();
        var hint = known.Count > 0 ? F("Vorhanden: {0}", "Existing: {0}", string.Join(", ", known)) : T("z. B. Projekt, Rechnung, Privat", "e.g. Project, Invoice, Personal");
        var name = await TextInputDialog.AskAsync(window, T("Kategorisieren", "Categorize"), F("Kategorie ({0})", "Category ({0})", hint), known.FirstOrDefault() ?? "", T("Zuweisen/Entfernen", "Assign/Remove"));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        editor.Run(() =>
        {
            editor.Session.ToggleCategory(editor.SelectedIds, name.Trim());
            if (!editor.Document.Accounts.Categories.Any(c => c.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                editor.Document.Accounts.Save(new MailCategory(name.Trim(), editor.Document.Accounts.Categories.Count));
            }
        });
    }

    private static async Task CopyAsync(OfficeWindow window, MailEditor editor)
    {
        if (editor.Reader.SelectedText() is { Length: > 0 } text && window.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    private static async Task SaveAsAsync(OfficeWindow window, MailEditor editor)
    {
        if (editor.Current is not { } header)
        {
            return;
        }

        var raw = await editor.Document.BodyAsync(header.Id, CancellationToken.None);
        if (raw is null)
        {
            window.ShowMessage(T("Der Text dieser Nachricht ist nicht auf diesem Computer und der Mailserver ist nicht erreichbar.", "The text of this message isn’t on this computer and the mail server can’t be reached."), InfoSeverity.Warning, isClosable: true);
            return;
        }

        var target = await OfficeApplication.FileDialogs.PickExportTargetAsync(window, EmlFiles.SuggestedName(header.Subject), SettingsService.SaveFolder, T("E-Mail-Nachricht", "Email message"), ".eml");
        if (target is null)
        {
            return;
        }

        try
        {
            EmlFiles.Save(target, raw);
            window.ShowMessage(F("Die Nachricht wurde als „{0}“ gespeichert.", "The message was saved as “{0}”.", Path.GetFileName(target)), InfoSeverity.Success, isClosable: true);
        }
        catch (BusinessException exception)
        {
            window.ShowMessage(exception.Message, InfoSeverity.Error, isClosable: true);
        }
    }

    private static async Task NewFolderAsync(OfficeWindow window, MailEditor editor)
    {
        var node = editor.CurrentNode;
        if (node?.AccountId is not { } accountId)
        {
            return;
        }

        string? error = null;
        while (true)
        {
            var name = await TextInputDialog.AskAsync(window, T("Neuer Ordner", "New Folder"), T("Name des Ordners", "Name of the folder"), "", T("Anlegen", "Create"), error);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            try
            {
                var id = editor.Session.CreateFolder(accountId, node.FolderId, name);
                editor.SelectFolder(id);
                return;
            }
            catch (BusinessException exception)
            {
                error = exception.Message;
            }
        }
    }

    private static async Task RenameFolderAsync(OfficeWindow window, MailEditor editor)
    {
        if (editor.CurrentFolder is not { } folder)
        {
            return;
        }

        string? error = null;
        while (true)
        {
            var name = await TextInputDialog.AskAsync(window, T("Ordner umbenennen", "Rename Folder"), T("Neuer Name", "New name"), folder.Name, T("Umbenennen", "Rename"), error);
            if (string.IsNullOrWhiteSpace(name) || name == folder.Name)
            {
                return;
            }

            try
            {
                editor.Session.RenameFolder(folder.Id, name);
                return;
            }
            catch (BusinessException exception)
            {
                error = exception.Message;
            }
        }
    }

    private static async Task DeleteFolderAsync(OfficeWindow window, MailEditor editor)
    {
        if (editor.CurrentFolder is not { } folder
            || !await QuestionDialog.ConfirmAsync(window, T("Ordner löschen?", "Delete folder?"), F("„{0}“ wird mit allen Nachrichten und Unterordnern gelöscht – auch auf dem Mailserver.", "“{0}” is deleted with all messages and subfolders – also on the mail server.", folder.DisplayName), T("Ordner löschen", "Delete Folder"), isDestructive: true))
        {
            return;
        }

        editor.Run(() => editor.Session.DeleteFolder(folder.Id));
        editor.SelectFolder(null);
    }

    private static async Task EmptyFolderAsync(OfficeWindow window, MailEditor editor)
    {
        if (editor.CurrentFolder is not { } folder
            || !await QuestionDialog.ConfirmAsync(window, T("Ordner leeren?", "Empty folder?"), F("Alle Nachrichten in „{0}“ werden endgültig gelöscht.", "All messages in “{0}” are deleted permanently.", folder.DisplayName), T("Ordner leeren", "Empty Folder"), isDestructive: true))
        {
            return;
        }

        editor.Run(() => editor.Session.EmptyFolder(folder.Id));
    }
}

/// <summary>"Verschieben": the folders of the account, one is chosen.</summary>
public sealed class MoveDialog : OfficeDialog
{
    private readonly IReadOnlyList<MailFolder> _folders;
    private readonly Avalonia.Controls.ListBox _list;

    public MoveDialog(IReadOnlyList<MailFolder> folders, IReadOnlyDictionary<string, string>? accountNames = null)
        : base(T("Elemente verschieben", "Move Items"), 420)
    {
        _folders = folders;
        string Label(MailFolder f) => (f.Path.Count(c => c == f.Delimiter) > 0 ? $"  {f.DisplayName}  ({f.Path})" : f.DisplayName)
                                      + (accountNames?.GetValueOrDefault(f.AccountId) is { } account ? $" – {account}" : "");
        _list = new Avalonia.Controls.ListBox { ItemsSource = folders.Select(Label).ToList(), MaxHeight = 320, SelectedIndex = folders.Count > 0 ? 0 : -1 };
        Avalonia.Automation.AutomationProperties.SetName(_list, T("Zielordner", "Destination folder"));
        _list.DoubleTapped += (_, _) => Confirm();
        SetBody(Field(T("In den Ordner", "To folder"), _list));
    }

    public MailFolder? Chosen { get; private set; }

    public void Choose(string displayName) => _list.SelectedIndex = _folders.ToList().FindIndex(f => f.DisplayName == displayName);

    protected override bool Apply()
    {
        Chosen = _list.SelectedIndex >= 0 ? _folders[_list.SelectedIndex] : null;
        return Chosen is not null;
    }
}
