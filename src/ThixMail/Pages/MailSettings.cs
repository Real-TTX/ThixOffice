using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixMail.Core;
using ThixMail.Core.Model;
using ThixMail.Core.Security;
using ThixMail.Editor;
using ThixOffice.Core.Business;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Pages;
using ThixOffice.Desktop.Shell;

namespace ThixMail.Pages;

/// <summary>
/// ThixMail's tabs of Einstellungen (after Allgemein): Lesen (reading pane, when a message counts as read, remote pictures, the offline store's size),
/// Verfassen (the font of new messages), Signaturen (several, each account's default for new messages and for replies) and Benachrichtigungen (a
/// notification for new mail, keep running in the notification area – off by default). Each control saves at once.
/// </summary>
public static class MailSettings
{
    public const string ReadingTab = "mail.reading";
    public const string ComposeTab = "mail.compose";
    public const string SignaturesTab = "mail.signatures";
    public const string NotificationsTab = "mail.notifications";
    public const string RulesTab = "mail.rules";

    public static IEnumerable<SettingsTab> Tabs(OfficeWindow window) =>
    [
        new(ReadingTab, T("Lesen", "Reading"), () => Reading(window)),
        new(ComposeTab, T("Verfassen", "Compose"), Compose),
        new(SignaturesTab, T("Signaturen", "Signatures"), () => new SignaturesPanel(((MailEditor)window.Editor).Document)),
        new(RulesTab, T("Regeln", "Rules"), () => new RulesPanel(window, ((MailEditor)window.Editor).Document)),
        new(NotificationsTab, T("Benachrichtigungen", "Notifications"), Notifications),
    ];

    private static StackPanel Panel() => new() { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 16, 0) };

    private static MatSettingRow Row(string title, string description, Control control) => new() { Title = title, Description = description, Content = control };

    private static Control Reading(OfficeWindow window)
    {
        var editor = (MailEditor)window.Editor;
        var pane = new ComboBox { ItemsSource = new[] { T("Rechts", "Right"), T("Unten", "Bottom"), T("Aus", "Off") }, SelectedIndex = (int)editor.Pane, MinWidth = 160 };
        AutomationProperties.SetName(pane, T("Lesebereich", "Reading pane"));
        pane.SelectionChanged += (_, _) => editor.Pane = (ReadingPanePosition)Math.Max(0, pane.SelectedIndex);
        var seconds = new ComboBox { ItemsSource = new[] { T("Sofort beim Anzeigen", "As soon as shown"), T("Nach 5 Sekunden", "After 5 seconds"), T("Nach 15 Sekunden", "After 15 seconds") }, MinWidth = 200 };
        seconds.SelectedIndex = SettingsService.AppValue(MailDocument.Settings.MarkReadSeconds) switch { "5" => 1, "15" => 2, _ => 0 };
        AutomationProperties.SetName(seconds, T("Als gelesen markieren", "Mark as read"));
        seconds.SelectionChanged += (_, _) => SettingsService.RememberAppValue(MailDocument.Settings.MarkReadSeconds, seconds.SelectedIndex switch { 1 => "5", 2 => "15", _ => null });
        var budget = new ComboBox { ItemsSource = new[] { "250 MB", "500 MB", "1 GB", "5 GB" }, MinWidth = 120 };
        budget.SelectedIndex = SettingsService.AppValue(MailDocument.Settings.CacheBudgetMb) switch { "250" => 0, "1024" => 2, "5120" => 3, _ => 1 };
        AutomationProperties.SetName(budget, T("Offline-Speicher", "Offline storage"));
        budget.SelectionChanged += (_, _) => SettingsService.RememberAppValue(MailDocument.Settings.CacheBudgetMb, budget.SelectedIndex switch { 0 => "250", 2 => "1024", 3 => "5120", _ => null });
        var used = new TextBlock { Text = F("Belegt: {0}", "Used: {0}", MessageView.Size(editor.Document.Store.CachedBytes)), FontSize = MatTokens.Type.FsSm };
        used.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var images = new TextBlock
        {
            Text = T("Bilder aus dem Internet werden nie von selbst geladen: der Absender erführe sonst, dass und wann Sie die Nachricht lesen. Laden Sie sie je Nachricht mit „Bilder laden“ oder für vertraute Absender immer.", "Pictures from the internet are never downloaded by themselves: otherwise the sender would learn that and when you read the message. Download them per message with “Download pictures” or always for trusted senders."),
            TextWrapping = TextWrapping.Wrap,
        };
        images.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var panel = Panel();
        panel.Children.Add(Row(T("Lesebereich", "Reading pane"), T("Wo die ausgewählte Nachricht angezeigt wird.", "Where the selected message is shown."), pane));
        panel.Children.Add(Row(T("Als gelesen markieren", "Mark as read"), T("Wann eine Nachricht im Lesebereich als gelesen gilt.", "When a message in the reading pane counts as read."), seconds));
        panel.Children.Add(Row(T("Bilder aus dem Internet", "Pictures from the internet"), "", images));
        panel.Children.Add(Row(T("Offline-Speicher", "Offline storage"), T("Wie viel Platz die Texte und Anlagen geöffneter Nachrichten auf diesem Computer belegen dürfen. Ältere werden bei Bedarf wieder geladen.", "How much room the texts and attachments of opened messages may take on this computer. Older ones are downloaded again when needed."), new StackPanel { Spacing = 4, Children = { budget, used } }));
        return panel;
    }

    private static Control Compose()
    {
        var fonts = ThixWrite.Editor.WriteFonts.Families;
        var font = new ComboBox { ItemsSource = fonts, MinWidth = 200, SelectedItem = SettingsService.AppValue(MailDocument.Settings.ComposeFont) ?? ThixWrite.Editor.WriteFonts.Default.Body };
        AutomationProperties.SetName(font, T("Schriftart neuer Nachrichten", "Font of new messages"));
        font.SelectionChanged += (_, _) => SettingsService.RememberAppValue(MailDocument.Settings.ComposeFont, font.SelectedItem as string);
        var size = new ComboBox { ItemsSource = new[] { "10", "11", "12", "14" }, MinWidth = 80, SelectedItem = SettingsService.AppValue(MailDocument.Settings.ComposeSize) ?? "11" };
        AutomationProperties.SetName(size, T("Schriftgrad neuer Nachrichten", "Font size of new messages"));
        size.SelectionChanged += (_, _) => SettingsService.RememberAppValue(MailDocument.Settings.ComposeSize, size.SelectedItem as string);
        var format = new TextBlock
        {
            Text = T("ThixMail sendet HTML mit einer Textfassung für Programme, die kein HTML zeigen. Antworten zitieren die ursprüngliche Nachricht unter einem Kopfblock wie Outlook.", "ThixMail sends HTML with a plain-text version for programs that show no HTML. Replies quote the original message under a header block, like Outlook."),
            TextWrapping = TextWrapping.Wrap,
        };
        format.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var panel = Panel();
        panel.Children.Add(Row(T("Schriftart", "Font"), T("Für neue Nachrichten, Antworten und Weiterleitungen.", "For new messages, replies and forwards."), font));
        panel.Children.Add(Row(T("Schriftgrad", "Font size"), T("In Punkt.", "In points."), size));
        panel.Children.Add(Row(T("Format", "Format"), "", format));
        return panel;
    }

    private static Control Notifications()
    {
        var notify = new ToggleSwitch { IsChecked = SettingsService.AppValue(MailDocument.Settings.Notifications) != "false" };
        AutomationProperties.SetName(notify, T("Benachrichtigung bei neuer E-Mail", "Notification of new email"));
        notify.IsCheckedChanged += (_, _) => SettingsService.RememberAppValue(MailDocument.Settings.Notifications, notify.IsChecked == true ? null : "false");
        var panel = Panel();
        // whether ThixMail keeps fetching with its window closed is "Anwendung ins Tray minimieren" in Allgemein (every app of the suite has it)
        panel.Children.Add(Row(T("Benachrichtigung bei neuer E-Mail", "Notification of new email"),
            T("Zeigt Absender und Betreff neuer Nachrichten im Posteingang – nicht, solange das Fenster von ThixMail vorn ist. Mit „Anwendung ins Tray minimieren“ " +
            "(Allgemein) auch bei geschlossenem Fenster.",
            "Shows the sender and subject of new messages in the Inbox – not while the ThixMail window is in front. With “Minimize to tray” " +
            "(General) also with the window closed."), notify));
        return panel;
    }
}

/// <summary>Einstellungen › Signaturen: the list (toolbar-free: few entries) with Neu · Umbenennen · gap · Löschen, the editor of the chosen one, and each account's defaults.</summary>
public sealed class SignaturesPanel : UserControl
{
    private readonly MailDocument _document;
    private readonly ListBox _list = new() { MaxHeight = 200, MinHeight = 80 };
    private readonly TextBox _editor = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 140 };
    private readonly StackPanel _defaults = new() { Spacing = 8 };
    private IReadOnlyList<MailSignature> _signatures = [];
    private bool _loading;

    public SignaturesPanel(MailDocument document)
    {
        _document = document;
        AutomationProperties.SetName(_list, T("Signaturen", "Signatures"));
        AutomationProperties.SetName(_editor, T("Text der Signatur", "Text of the signature"));
        _list.SelectionChanged += (_, _) => ShowSelected();
        _editor.LostFocus += (_, _) => SaveText();
        NewButton = new Button { Content = new IconLabel { Icon = "plus", Text = T("Neu", "New") } }.Themed("MatButton.Primary");
        NewButton.Click += (_, _) => New();
        var delete = new Button { Content = new IconLabel { Icon = "trash", Text = T("Löschen", "Delete") } }.Themed("MatButton.Danger");
        ActionBar.SetSeparated(delete, true);
        delete.Click += (_, _) =>
        {
            if (Selected is { } signature)
            {
                _document.Accounts.RemoveSignature(signature.Id);
                Load();
            }
        };
        DeleteButton = delete;
        var hint = new TextBlock { Text = T("Der Text steht unter neuen Nachrichten oder über dem Zitat einer Antwort. Leere Zeilen bleiben erhalten.", "The text goes under new messages or above the quote of a reply. Empty lines are kept."), TextWrapping = TextWrapping.Wrap, FontSize = MatTokens.Type.FsSm };
        hint.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        Content = new StackPanel
        {
            MaxWidth = 760,
            HorizontalAlignment = HorizontalAlignment.Left,
            Spacing = 10,
            Margin = new Thickness(0, 0, 16, 0),
            Children =
            {
                _list,
                new ActionBar { Children = { NewButton, DeleteButton } },
                new MatFormField { Label = T("Signatur bearbeiten", "Edit signature"), Content = _editor },
                hint,
                new TextBlock { Text = T("Standardsignaturen", "Default signatures") }.Themed("MatText.SectionTitle"),
                _defaults,
            },
        };
        Load();
    }

    public Button NewButton { get; }

    public Button DeleteButton { get; }

    public TextBox Editor => _editor;

    public ListBox List => _list;

    private MailSignature? Selected => _list.SelectedIndex >= 0 && _list.SelectedIndex < _signatures.Count ? _signatures[_list.SelectedIndex] : null;

    private void Load()
    {
        _loading = true;
        var selected = Selected?.Id;
        _signatures = _document.Accounts.Signatures;
        _list.ItemsSource = _signatures.Select(s => s.Name).ToList();
        _list.SelectedIndex = Math.Max(_signatures.ToList().FindIndex(s => s.Id == selected), _signatures.Count > 0 ? 0 : -1);
        _loading = false;
        ShowSelected();
        BuildDefaults();
    }

    private void ShowSelected()
    {
        if (_loading)
        {
            return;
        }

        _editor.IsEnabled = Selected is not null;
        _editor.Text = Selected?.Text ?? "";
    }

    /// <summary>"Neu": a signature named "Signatur n" with the sender's name, chosen for editing.</summary>
    public void New()
    {
        SaveText();
        var name = F("Signatur {0}", "Signature {0}", _signatures.Count + 1);
        var text = $"Viele Grüße\n{SettingsService.AuthorName}";
        _document.Accounts.Save(new MailSignature(Guid.NewGuid().ToString("N"), name, MailHtml.TextAsHtml(text), text));
        Load();
        _list.SelectedIndex = _signatures.ToList().FindIndex(s => s.Name == name);
    }

    /// <summary>The edited text is kept (the HTML made from it line by line).</summary>
    public void SaveText()
    {
        if (Selected is { } signature && (_editor.Text ?? "") != signature.Text)
        {
            var text = (_editor.Text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal);
            _document.Accounts.Save(signature with { Text = text, Html = MailHtml.TextAsHtml(text) });
            _signatures = _document.Accounts.Signatures;
        }
    }

    private void BuildDefaults()
    {
        _defaults.Children.Clear();
        var options = new List<string> { T("(keine)", "(none)") };
        options.AddRange(_signatures.Select(s => s.Name));
        foreach (var account in _document.Accounts.Accounts)
        {
            ComboBox Choice(string? current, Func<MailAccount, string?, MailAccount> set, string label)
            {
                var box = new ComboBox { ItemsSource = options, MinWidth = 180, SelectedIndex = Math.Max(0, _signatures.ToList().FindIndex(s => s.Id == current) + 1) };
                AutomationProperties.SetName(box, $"{label} ({account.DisplayName})");
                box.SelectionChanged += (_, _) =>
                {
                    var id = box.SelectedIndex > 0 ? _signatures[box.SelectedIndex - 1].Id : null;
                    _document.Accounts.Save(set(_document.Accounts.Account(account.Id) ?? account, id));
                };
                return box;
            }

            var row = new MatSettingRow
            {
                Title = account.DisplayName,
                Description = T("Neue Nachrichten · Antworten und Weiterleitungen", "New messages · Replies and forwards"),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Children =
                    {
                        Choice(account.NewSignatureId, (a, id) => a with { NewSignatureId = id }, T("Neue Nachrichten", "New messages")),
                        Choice(account.ReplySignatureId, (a, id) => a with { ReplySignatureId = id }, T("Antworten", "Replies and forwards")),
                    },
                },
            };
            _defaults.Children.Add(row);
        }
    }
}
