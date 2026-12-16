using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixMail.Core;
using ThixMail.Core.Model;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Dialogs;

namespace ThixMail.Pages;

/// <summary>
/// Einstellungen › Regeln: the rules in their order (a disabled one says so), below them Neue Regel · Bearbeiten · Nach oben · Nach unten · Regeln jetzt
/// anwenden · gap · Löschen. The rules run on new mail in a Posteingang; "Regeln jetzt anwenden" runs them on the Posteingang of every account (one undo step).
/// </summary>
public sealed class RulesPanel : UserControl
{
    private readonly Window _owner;
    private readonly MailDocument _document;
    private readonly ListBox _list = new() { MaxHeight = 320, MinHeight = 80 };
    private readonly InfoBar _message = new();
    private IReadOnlyList<MailRule> _rules = [];

    public RulesPanel(Window owner, MailDocument document)
    {
        _owner = owner;
        _document = document;
        AutomationProperties.SetName(_list, T("Regeln", "Rules"));
        _list.DoubleTapped += async (_, _) => await EditAsync();
        NewButton = new Button { Content = new IconLabel { Icon = "plus", Text = T("Neue Regel", "New rule") } }.Themed("MatButton.Primary");
        NewButton.Click += async (_, _) => await NewAsync();
        EditButton = new Button { Content = new IconLabel { Icon = "edit", Text = T("Bearbeiten", "Edit") } };
        EditButton.Click += async (_, _) => await EditAsync();
        UpButton = new Button { Content = new IconLabel { Icon = "arrow-up", Text = T("Nach oben", "Move up") } };
        UpButton.Click += (_, _) => MoveSelected(-1);
        DownButton = new Button { Content = new IconLabel { Icon = "arrow-down", Text = T("Nach unten", "Move down") } };
        DownButton.Click += (_, _) => MoveSelected(1);
        RunButton = new Button { Content = new IconLabel { Icon = "play", Text = T("Regeln jetzt anwenden", "Run rules now") } };
        RunButton.Click += (_, _) => RunNow();
        DeleteButton = new Button { Content = new IconLabel { Icon = "trash", Text = T("Löschen", "Delete") } }.Themed("MatButton.Danger");
        ActionBar.SetSeparated(DeleteButton, true);
        DeleteButton.Click += async (_, _) => await DeleteAsync();
        _list.SelectionChanged += (_, _) => UpdateButtons();
        var hint = new TextBlock
        {
            Text = T("Regeln laufen auf diesem Computer, sobald neue Nachrichten im Posteingang ankommen – in der Reihenfolge der Liste. " +
                   "Verschiebt oder löscht eine Regel eine Nachricht, laufen danach keine weiteren.",
                   "Rules run on this computer as soon as new messages arrive in the Inbox – in the order of the list. " +
                   "When a rule moves or deletes a message, no further rules run."),
            TextWrapping = TextWrapping.Wrap,
            FontSize = MatTokens.Type.FsSm,
        };
        hint.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        Content = new StackPanel
        {
            MaxWidth = 760,
            HorizontalAlignment = HorizontalAlignment.Left,
            Spacing = 10,
            Margin = new Thickness(0, 0, 16, 0),
            Children = { hint, _message, _list, new ActionBar { Children = { NewButton, EditButton, UpButton, DownButton, RunButton, DeleteButton } } },
        };
        Load();
    }

    public ListBox List => _list;

    public InfoBar Message => _message;

    public Button NewButton { get; }

    public Button EditButton { get; }

    public Button UpButton { get; }

    public Button DownButton { get; }

    public Button RunButton { get; }

    public Button DeleteButton { get; }

    /// <summary>The dialog while it is open (tests).</summary>
    public RuleDialog? OpenDialog { get; private set; }

    private MailRule? Selected => _list.SelectedIndex >= 0 && _list.SelectedIndex < _rules.Count ? _rules[_list.SelectedIndex] : null;

    private void Load(string? select = null)
    {
        var selected = select ?? Selected?.Id;
        _rules = _document.Accounts.Rules;
        _list.ItemsSource = _rules.Select(r => new RuleRow(r, _document)).ToList();
        _list.SelectedIndex = Math.Max(_rules.ToList().FindIndex(r => r.Id == selected), _rules.Count > 0 ? 0 : -1);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var index = _list.SelectedIndex;
        EditButton.IsEnabled = DeleteButton.IsEnabled = Selected is not null;
        UpButton.IsEnabled = index > 0;
        DownButton.IsEnabled = index >= 0 && index < _rules.Count - 1;
        RunButton.IsEnabled = _rules.Any(r => r.IsEnabled);
    }

    public async Task NewAsync(MailRule? template = null)
    {
        var dialog = new RuleDialog(_document, template ?? new MailRule { Order = _rules.Count == 0 ? 0 : _rules.Max(r => r.Order) + 1 }, isNew: true);
        OpenDialog = dialog;
        if (await dialog.ShowAsync(_owner) && dialog.Saved is { } saved)
        {
            Load(saved.Id);
        }

        OpenDialog = null;
    }

    public async Task EditAsync()
    {
        if (Selected is not { } rule)
        {
            return;
        }

        var dialog = new RuleDialog(_document, rule, isNew: false);
        OpenDialog = dialog;
        if (await dialog.ShowAsync(_owner))
        {
            Load(rule.Id);
        }

        OpenDialog = null;
    }

    private void MoveSelected(int direction)
    {
        var index = _list.SelectedIndex;
        var other = index + direction;
        if (Selected is not { } rule || other < 0 || other >= _rules.Count)
        {
            return;
        }

        // renumber in the new order (orders may have gaps or ties)
        var ordered = _rules.ToList();
        ordered.RemoveAt(index);
        ordered.Insert(other, rule);
        for (var position = 0; position < ordered.Count; position++)
        {
            if (ordered[position].Order != position)
            {
                _document.Accounts.Save(ordered[position] with { Order = position });
            }
        }

        Load(rule.Id);
    }

    /// <summary>"Regeln jetzt anwenden": on the Posteingang of every account (one undoable step).</summary>
    public void RunNow()
    {
        var changed = 0;
        foreach (var account in _document.Accounts.Accounts)
        {
            if (_document.Store.FolderByRole(account.Id, FolderRole.Inbox) is { } inbox)
            {
                changed += _document.Session.ApplyRulesNow(inbox.Id);
            }
        }

        _message.Show(changed == 0 ? T("Keine Nachricht im Posteingang passt zu einer Regel.", "No message in the Inbox matches a rule.") : changed == 1 ? T("Eine Nachricht wurde nach den Regeln geändert (Rückgängig: Strg+Z).", "One message was changed by the rules (Undo: Ctrl+Z).")
            : F("{0} Nachrichten wurden nach den Regeln geändert (Rückgängig: Strg+Z).", "{0} messages were changed by the rules (Undo: Ctrl+Z).", changed), InfoSeverity.Success, isClosable: true);
    }

    private async Task DeleteAsync()
    {
        if (Selected is { } rule && await QuestionDialog.ConfirmAsync(_owner, T("Regel löschen?", "Delete rule?"), F("Die Regel „{0}“ wird gelöscht. Nachrichten, die sie schon geändert hat, bleiben, wie sie sind.", "The rule “{0}” is deleted. Messages it has already changed stay as they are.", rule.Name), T("Löschen", "Delete"), isDestructive: true))
        {
            _document.Accounts.RemoveRule(rule.Id);
            Load();
        }
    }

    private sealed class RuleRow : StackPanel
    {
        public RuleRow(MailRule rule, MailDocument document)
        {
            Margin = new Thickness(0, 3);
            var name = new TextBlock { Text = rule.IsEnabled ? rule.Name : F("{0} (ausgeschaltet)", "{0} (off)", rule.Name), FontWeight = FontWeight.SemiBold };
            var detail = new TextBlock { Text = Describe(rule, document), FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis };
            detail.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            if (!rule.IsEnabled)
            {
                name.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            }

            Children.Add(name);
            Children.Add(detail);
            AutomationProperties.SetName(this, name.Text);
        }
    }

    /// <summary>"Wenn Absender enthält „Shop“ und Anlage → In „Rechnungen“ verschieben, als gelesen markieren".</summary>
    public static string Describe(MailRule rule, MailDocument document)
    {
        var conditions = new List<string>();
        if (rule.FromContains is { } from)
        {
            conditions.Add(F("Absender enthält „{0}“", "sender contains “{0}”", from));
        }

        if (rule.ToContains is { } to)
        {
            conditions.Add(F("Empfänger enthält „{0}“", "recipient contains “{0}”", to));
        }

        if (rule.SubjectContains is { } subject)
        {
            conditions.Add(F("Betreff enthält „{0}“", "subject contains “{0}”", subject));
        }

        if (rule.HasAttachment)
        {
            conditions.Add(T("mit Anlage", "has an attachment"));
        }

        var actions = new List<string>();
        if (rule.MoveToFolder is { } path && rule.AccountId is { } accountId)
        {
            var folder = document.Store.Folders(accountId).FirstOrDefault(f => f.Path == path);
            actions.Add(folder is null ? F("In „{0}“ verschieben (Ordner fehlt)", "Move to “{0}” (folder missing)", path) : F("In „{0}“ verschieben", "Move to “{0}”", folder.DisplayName));
        }

        if (rule.Delete)
        {
            actions.Add(T("löschen", "delete"));
        }

        if (rule.MarkRead)
        {
            actions.Add(T("als gelesen markieren", "mark as read"));
        }

        if (rule.Category is { } category)
        {
            actions.Add(F("Kategorie „{0}“", "category “{0}”", category));
        }

        if (rule.Flag)
        {
            actions.Add(T("kennzeichnen", "flag"));
        }

        var account = rule.AccountId is null ? T("Alle Konten", "All accounts") : document.Accounts.Account(rule.AccountId)?.DisplayName ?? T("Konto fehlt", "Account missing");
        return F("{0} · Wenn {1} → {2}", "{0} · If {1} → {2}", account, string.Join(T(" und ", " and "), conditions), string.Join(", ", actions));
    }
}

/// <summary>Neue Regel / Regel bearbeiten: Name, Konto, "Wenn" (Absender, Empfänger, Betreff enthält; mit Anlage) and "Dann" (verschieben, gelesen, Kategorie, kennzeichnen, löschen, keine weiteren).</summary>
public sealed class RuleDialog : OfficeDialog
{
    private readonly MailDocument _document;
    private readonly MailRule _rule;
    private readonly MatFormField _nameField;
    private readonly MatFormField _accountField;
    private readonly MatFormField _conditionsField;
    private readonly MatFormField _actionsField;
    private readonly MatFormField _folderField;
    private readonly MatFormField _categoryField;
    private IReadOnlyList<MailAccount> _accounts = [];
    private IReadOnlyList<MailFolder> _folders = [];

    public RuleDialog(MailDocument document, MailRule rule, bool isNew)
        : base(isNew ? T("Neue Regel", "New Rule") : T("Regel bearbeiten", "Edit Rule"), 520)
    {
        _document = document;
        _rule = rule;
        _accounts = document.Accounts.Accounts;
        NameBox = Box(T("Name der Regel", "Name of the rule"), rule.Name);
        AccountBox = new ComboBox { ItemsSource = new[] { T("Alle Konten", "All accounts") }.Concat(_accounts.Select(a => a.DisplayName)).ToList(), MinWidth = 240 };
        AccountBox.SelectedIndex = rule.AccountId is null ? 0 : Math.Max(0, _accounts.ToList().FindIndex(a => a.Id == rule.AccountId) + 1);
        AutomationProperties.SetName(AccountBox, T("Konto", "Account"));
        FromBox = Box(T("Absender enthält", "Sender contains"), rule.FromContains ?? "");
        ToBox = Box(T("Empfänger enthält", "Recipient contains"), rule.ToContains ?? "");
        SubjectBox = Box(T("Betreff enthält", "Subject contains"), rule.SubjectContains ?? "");
        AttachmentBox = new CheckBox { Content = T("Die Nachricht hat eine Anlage", "The message has an attachment"), IsChecked = rule.HasAttachment };
        MoveBox = new CheckBox { Content = T("In Ordner verschieben", "Move to folder"), IsChecked = rule.MoveToFolder is not null };
        FolderBox = new ComboBox { MinWidth = 240 };
        AutomationProperties.SetName(FolderBox, T("Zielordner", "Destination folder"));
        ReadBox = new CheckBox { Content = T("Als gelesen markieren", "Mark as read"), IsChecked = rule.MarkRead };
        CategorizeBox = new CheckBox { Content = T("Kategorisieren", "Categorize"), IsChecked = rule.Category is not null };
        CategoryBox = Box(T("Kategorie", "Category"), rule.Category ?? document.Accounts.Categories.FirstOrDefault()?.Name ?? "");
        FlagBox = new CheckBox { Content = T("Zur Nachverfolgung kennzeichnen", "Flag for follow-up"), IsChecked = rule.Flag };
        DeleteBox = new CheckBox { Content = T("Löschen (in „Gelöschte Elemente“)", "Delete (to “Deleted Items”)"), IsChecked = rule.Delete };
        StopBox = new CheckBox { Content = T("Keine weiteren Regeln anwenden", "Stop processing more rules"), IsChecked = rule.StopProcessing };
        EnabledBox = new CheckBox { Content = T("Regel ist eingeschaltet", "Rule is on"), IsChecked = rule.IsEnabled };

        _nameField = Field(T("Name", "Name"), NameBox);
        _accountField = Field(T("Gilt für", "Applies to"), AccountBox);
        _folderField = Field(T("Zielordner", "Destination folder"), FolderBox);
        _categoryField = Field(T("Kategorie", "Category"), CategoryBox);
        _conditionsField = Field(T("Wenn", "If"), new StackPanel { Spacing = 8, Children = { Field(T("Absender enthält", "Sender contains"), FromBox), Field(T("Empfänger (An oder Cc) enthält", "Recipient (To or Cc) contains"), ToBox), Field(T("Betreff enthält", "Subject contains"), SubjectBox), AttachmentBox } });
        _actionsField = Field(T("Dann", "Then"), new StackPanel { Spacing = 6, Children = { MoveBox, _folderField, ReadBox, CategorizeBox, _categoryField, FlagBox, DeleteBox, StopBox } });
        AccountBox.SelectionChanged += (_, _) => FillFolders(null);
        MoveBox.IsCheckedChanged += (_, _) => UpdateVisibility();
        CategorizeBox.IsCheckedChanged += (_, _) => UpdateVisibility();
        FillFolders(rule.MoveToFolder);
        UpdateVisibility();
        SetBody(new ScrollViewer
        {
            MaxHeight = 620,
            Content = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 12, 0), Children = { _nameField, _accountField, _conditionsField, _actionsField, EnabledBox } },
        });
    }

    public TextBox NameBox { get; }
    public ComboBox AccountBox { get; }
    public TextBox FromBox { get; }
    public TextBox ToBox { get; }
    public TextBox SubjectBox { get; }
    public CheckBox AttachmentBox { get; }
    public CheckBox MoveBox { get; }
    public ComboBox FolderBox { get; }
    public CheckBox ReadBox { get; }
    public CheckBox CategorizeBox { get; }
    public TextBox CategoryBox { get; }
    public CheckBox FlagBox { get; }
    public CheckBox DeleteBox { get; }
    public CheckBox StopBox { get; }
    public CheckBox EnabledBox { get; }

    /// <summary>The rule as saved (null until OK).</summary>
    public MailRule? Saved { get; private set; }

    /// <summary>The error shown at a field (tests).</summary>
    public string? ErrorText => new[] { _nameField, _accountField, _conditionsField, _actionsField, _folderField, _categoryField }.Select(f => f.Error).FirstOrDefault(e => e is not null);

    private static TextBox Box(string name, string text)
    {
        var box = new TextBox { Text = text };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private string? AccountId => AccountBox.SelectedIndex > 0 ? _accounts[AccountBox.SelectedIndex - 1].Id : null;

    private void FillFolders(string? select)
    {
        var current = select ?? (FolderBox.SelectedIndex >= 0 && FolderBox.SelectedIndex < _folders.Count ? _folders[FolderBox.SelectedIndex].Path : null);
        _folders = AccountId is { } id ? [.. _document.Store.Folders(id).Where(f => f.IsSelectable).OrderBy(f => f.RoleOrder).ThenBy(f => f.Path, StringComparer.CurrentCultureIgnoreCase)] : [];
        FolderBox.ItemsSource = _folders.Select(f => f.Role == FolderRole.None ? f.Path.Replace(f.Delimiter, '/') : f.DisplayName).ToList();
        FolderBox.SelectedIndex = _folders.ToList().FindIndex(f => f.Path == current);
        FolderBox.IsEnabled = _folders.Count > 0;
        FolderBox.PlaceholderText = _folders.Count == 0 ? T("Erst ein Konto wählen", "Choose an account first") : T("Ordner wählen", "Choose a folder");
    }

    private void UpdateVisibility()
    {
        _folderField.IsVisible = MoveBox.IsChecked == true;
        _categoryField.IsVisible = CategorizeBox.IsChecked == true;
    }

    protected override bool Apply()
    {
        foreach (var field in new[] { _nameField, _accountField, _conditionsField, _actionsField, _folderField, _categoryField })
        {
            field.Error = null;
        }

        var rule = _rule with
        {
            Name = NameBox.Text ?? "",
            AccountId = AccountId,
            FromContains = FromBox.Text,
            ToContains = ToBox.Text,
            SubjectContains = SubjectBox.Text,
            HasAttachment = AttachmentBox.IsChecked == true,
            MoveToFolder = MoveBox.IsChecked == true ? FolderBox.SelectedIndex >= 0 && FolderBox.SelectedIndex < _folders.Count ? _folders[FolderBox.SelectedIndex].Path : "" : null,
            MarkRead = ReadBox.IsChecked == true,
            Category = CategorizeBox.IsChecked == true ? CategoryBox.Text : null,
            Flag = FlagBox.IsChecked == true,
            Delete = DeleteBox.IsChecked == true,
            StopProcessing = StopBox.IsChecked == true,
            IsEnabled = EnabledBox.IsChecked == true,
        };
        if (MoveBox.IsChecked == true && rule.MoveToFolder is "")
        {
            (AccountId is null ? _accountField : _folderField).Error = AccountId is null
                ? T("Eine Regel, die verschiebt, gilt für ein Konto: Bitte wählen Sie das Konto.", "A rule that moves applies to one account: please choose the account.")
                : T("Bitte wählen Sie den Zielordner.", "Please choose the destination folder.");
            return false;
        }

        try
        {
            Saved = MailRules.Validate(rule, _document.Store);
            _document.Accounts.Save(Saved);
            return true;
        }
        catch (BusinessException exception)
        {
            (exception.Field switch
            {
                nameof(MailRule.Name) => _nameField,
                nameof(MailRule.AccountId) => _accountField,
                "Conditions" => _conditionsField,
                nameof(MailRule.MoveToFolder) => _folderField,
                nameof(MailRule.Category) => _categoryField,
                _ => _actionsField,
            }).Error = exception.Message;
            return false;
        }
    }
}
