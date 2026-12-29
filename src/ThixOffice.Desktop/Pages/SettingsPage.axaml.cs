using Avalonia.Controls;
using Avalonia.Interactivity;
using MatDesktop;
using ThixOffice.Core.Business;
using ThixOffice.Core.Infrastructure;
using ThixOffice.Core.Models;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Shell;

namespace ThixOffice.Desktop.Pages;

/// <summary>
/// The settings of the app on this computer, in tabs. Every control saves through <see cref="SettingsService"/> (or the
/// autostart / file type services); a refusal of the business layer is shown at its field or above the tabs. A
/// configuration locked by a policy shows its note and the controls stay off.
/// </summary>
public partial class SettingsPage : UserControl
{
    public const string GeneralTab = "general";
    public const string SaveTab = "save";
    public const string CloudTab = "cloud";
    public const string UpdatesTab = "updates";
    public const string AdvancedTab = "advanced";

    private readonly OfficeWindow? _window;
    private bool _isLoading;

    /// <summary>For the XAML previewer.</summary>
    public SettingsPage()
    {
        InitializeComponent();
    }

    public SettingsPage(OfficeWindow window)
        : this()
    {
        _window = window;
        RecoverChoice.ItemsSource = SettingsService.AutoRecoverChoices.Select(minutes => minutes switch
        {
            0 => T("Nie", "Never"),
            1 => T("Jede Minute", "Every minute"),
            _ => F("Alle {0} Minuten", "Every {0} minutes", minutes),
        }).ToList();
        RecentChoice.ItemsSource = SettingsService.RecentListSizeChoices.Select(count => F("{0} Dokumente", "{0} documents", count)).ToList();

        ThemeChoice.SelectionChanged += (_, _) => Change(settings => settings with { Theme = (ThemeChoice)Math.Max(0, ThemeChoice.SelectedIndex) });
        LanguageRow.LanguageChanged += (_, language) => Change(settings => settings with { Language = language });
        LanguageRow.RestartRequested += (_, _) => _ = OfficeApplication.Instance.RestartAsync();
        RibbonSwitch.IsCheckedChanged += (_, _) => OnRibbonChanged();
        AutostartSwitch.IsCheckedChanged += (_, _) => OnAutostartChanged();
        TrayRow.Description = TrayBehavior.Description;
        TraySwitch.IsCheckedChanged += (_, _) =>
        {
            Change(settings => settings with { MinimizeToTray = TraySwitch.IsChecked == true });
            AutostartRow.Description = AutostartDescription(AppInfo.ProductName, SettingsService.MinimizeToTray, OperatingSystem.IsMacOS());
        };
        BackupSwitch.IsCheckedChanged += (_, _) => Change(settings => settings with { KeepBackupCopy = BackupSwitch.IsChecked == true });
        RecoverChoice.SelectionChanged += (_, _) => Change(settings => settings with { AutoRecoverMinutes = SettingsService.AutoRecoverChoices[Math.Max(0, RecoverChoice.SelectedIndex)] });
        RecentChoice.SelectionChanged += (_, _) => Change(settings => settings with { RecentListSize = SettingsService.RecentListSizeChoices[Math.Max(0, RecentChoice.SelectedIndex)] });
        UserNameBox.LostFocus += (_, _) => ChangeText(UserNameBox, settings => settings.UserName, (settings, value) => settings with { UserName = value });
        UserInitialsBox.LostFocus += (_, _) => ChangeText(UserInitialsBox, settings => settings.UserInitials, (settings, value) => settings with { UserInitials = value });
        SpellingSwitch.IsCheckedChanged += (_, _) => Change(settings => settings with { CheckSpellingAsYouType = SpellingSwitch.IsChecked == true });
        CheckUpdatesSwitch.IsCheckedChanged += (_, _) => Change(settings => settings with { CheckForUpdates = CheckUpdatesSwitch.IsChecked == true });
        AutoInstallSwitch.IsCheckedChanged += (_, _) => Change(settings => settings with { InstallUpdatesAutomatically = AutoInstallSwitch.IsChecked == true });

        UpdateCoordinator.Changed += OnUpdateChanged;
        DetachedFromVisualTree += (_, _) => UpdateCoordinator.Changed -= OnUpdateChanged;
        AttachCloud();
        AddAppTabs(window);
        Load();
    }

    private readonly Dictionary<string, TabItem> _appTabs = new(StringComparer.Ordinal);

    /// <summary>The app's own tabs (ThixMail: Lesen, Verfassen, Signaturen, Benachrichtigungen) after Allgemein; made when the page is made.</summary>
    private void AddAppTabs(OfficeWindow window)
    {
        var index = Tabs.Items.IndexOf(GeneralTabItem) + 1;
        foreach (var tab in OfficeApplication.Instance?.CreateSettingsTabs(window) ?? [])
        {
            var item = new TabItem { Header = tab.Header, Content = new ScrollViewer { VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = tab.Create() } };
            _appTabs[tab.Id] = item;
            Tabs.Items.Insert(index++, item);
        }
    }

    /// <summary>The content of an app tab (tests), or null.</summary>
    public Control? AppTab(string id) => _appTabs.TryGetValue(id, out var item) ? (item.Content as ScrollViewer)?.Content as Control : null;

    /// <summary>Shows a tab (<see cref="GeneralTab"/> …, or an app tab's id).</summary>
    public void ShowTab(string tab) => Tabs.SelectedItem = tab switch
    {
        _ when _appTabs.TryGetValue(tab, out var app) => app,
        SaveTab when SaveTabItem.IsVisible => SaveTabItem,
        CloudTab when CloudTabItem.IsVisible => CloudTabItem,
        UpdatesTab => UpdatesTabItem,
        AdvancedTab => AdvancedTabItem,
        _ => GeneralTabItem,
    };

    /// <summary>The tab shown (tests).</summary>
    public string CurrentTab => _appTabs.FirstOrDefault(pair => pair.Value == Tabs.SelectedItem).Key
                                ?? (Tabs.SelectedItem == SaveTabItem ? SaveTab : Tabs.SelectedItem == CloudTabItem ? CloudTab : Tabs.SelectedItem == UpdatesTabItem ? UpdatesTab : Tabs.SelectedItem == AdvancedTabItem ? AdvancedTab : GeneralTab);

    private void Load()
    {
        _isLoading = true;
        var settings = SettingsService.Get();
        var definition = AppInfo.Definition;
        var locked = AccessPolicy.IsConfigurationLocked;

        if (locked)
        {
            PolicyNote.Show(T("Von Ihrer Organisation festgelegt: die Einstellungen sind gesperrt (Richtlinie LockConfiguration).", "Set by your organization: the settings are locked (policy LockConfiguration)."), InfoSeverity.Warning);
        }
        else
        {
            PolicyNote.Hide();
        }

        ThemeChoice.SelectedIndex = (int)settings.Theme;
        LanguageRow.Show(settings.Language);
        UserNameBox.Text = settings.UserName;
        UserNameBox.Watermark = UserIdentity.DisplayName;
        UserInitialsBox.Text = settings.UserInitials;
        UserInitialsBox.Watermark = SettingsService.InitialsOf(settings.UserName is { Length: > 0 } name ? name : UserIdentity.DisplayName);
        SpellingRow.IsVisible = OfficeApplication.Instance?.ChecksSpelling == true;
        SpellingSwitch.IsChecked = settings.CheckSpellingAsYouType;
        RibbonSwitch.IsChecked = settings.IsRibbonCollapsed;
        AutostartRow.IsVisible = AutostartService.IsSupported;
        AutostartRow.Description = AutostartDescription(definition.Name, SettingsService.MinimizeToTray, OperatingSystem.IsMacOS());
        AutostartSwitch.IsChecked = AutostartService.IsSupported && AutostartService.IsEnabled();
        TraySwitch.IsChecked = SettingsService.MinimizeToTray;

        // a workspace app saves nothing in files: no tab "Speichern"
        SaveTabItem.IsVisible = !definition.IsWorkspace;
        SaveFolderBox.Text = SettingsService.SaveFolder;
        ResetFolderButton.IsVisible = settings.DefaultSaveFolder.Length > 0;
        BackupSwitch.IsChecked = settings.KeepBackupCopy;
        RecoverChoice.SelectedIndex = Math.Max(0, SettingsService.AutoRecoverChoices.ToList().IndexOf(settings.AutoRecoverMinutes));
        RecentChoice.SelectedIndex = IndexOfNearest(SettingsService.RecentListSizeChoices, settings.RecentListSize);

        // File types: Windows only (macOS reads them from the app bundle); hidden when an administrator turned them off.
        FileTypesRow.IsVisible = OperatingSystem.IsWindows() && !AccessPolicy.AreFileAssociationsDisabled && definition.SupportedTypes.Count > 0;
        var types = string.Join(", ", definition.SupportedTypes.Select(type => type.Extension));
        FileTypesRow.Description = FileAssociations.IsRegisteredForThisApp
            ? F("{0} steht unter „Öffnen mit“ für {1}. Welches Programm ein Typ standardmäßig öffnet, legen Sie in den Standard-Apps von Windows fest.", "{0} is listed under “Open with” for {1}. Which program opens a type by default is set in the Default apps of Windows.", definition.Name, types)
            : F("{0} ist für {1} noch nicht eingetragen (es wurde nicht installiert). „Erneut eintragen“ holt das nach.", "{0} is not registered for {1} yet (it was not installed). “Register again” does that.", definition.Name, types);

        foreach (var control in new Control[] { ThemeChoice, LanguageRow, UserNameBox, UserInitialsBox, SpellingSwitch, AutostartSwitch, TraySwitch, ChooseFolderButton, ResetFolderButton, BackupSwitch, RecoverChoice, RecentChoice, CheckUpdatesSwitch, AutoInstallSwitch })
        {
            control.IsEnabled = !locked;
        }

        CheckUpdatesSwitch.IsChecked = settings.CheckForUpdates;
        AutoInstallSwitch.IsChecked = settings.InstallUpdatesAutomatically;
        UpdateSwitches.IsVisible = !AppInfo.IsLocalBuild && !AccessPolicy.AreUpdatesDisabled;
        InstalledText.Text = AppInfo.Version;
        ChannelText.Text = ChannelName(AppInfo.Channel);

        DataFolderRow.Description = AppPaths.DataDirectory;
        PoliciesRow.Description = F("{0} – {1} (1 = an).", "{0} – {1} (1 = on).", AccessPolicy.Location, string.Join(", ", AccessPolicy.Names));
        LoadCloud();
        RefreshUpdate();
        _isLoading = false;
    }

    private static int IndexOfNearest(IReadOnlyList<int> choices, int value) =>
        choices.Select((choice, index) => (distance: Math.Abs(choice - value), index)).MinBy(pair => pair.distance).index;

    /// <summary>What a start at sign-in shows: with "Anwendung ins Tray minimieren" no window (the tray), else the app's window.</summary>
    internal static string AutostartDescription(string appName, bool minimizeToTray, bool isMacOS) => !minimizeToTray
        ? F("{0} startet beim Anmelden am Computer und öffnet sein Fenster.", "{0} starts when you sign in to the computer and opens its window.", appName)
        : isMacOS
            ? F("{0} startet beim Anmelden am Computer ohne Fenster in der Menüleiste.", "{0} starts when you sign in to the computer, without a window, in the menu bar.", appName)
            : F("{0} startet beim Anmelden am Computer ohne Fenster im Infobereich der Taskleiste.", "{0} starts when you sign in to the computer, without a window, in the notification area of the taskbar.", appName);

    internal static string ChannelName(string channel) => channel switch
    {
        "release" => "Release",
        "nightly" => "Nightly",
        _ => T("Lokaler Build", "Local build"),
    };

    private void Change(Func<AppSettings, AppSettings> change)
    {
        if (_isLoading)
        {
            return;
        }

        try
        {
            Message.Hide();
            FormErrors.ShowError(this, null, "");
            SettingsService.Update(change);
        }
        catch (BusinessException exception)
        {
            if (!FormErrors.ShowError(this, exception.Field, exception.Message))
            {
                Message.Show(exception.Message, InfoSeverity.Error);
            }

            Load();
        }
    }

    /// <summary>A text setting: saved when the field is left and its text differs.</summary>
    private void ChangeText(TextBox box, Func<AppSettings, string> current, Func<AppSettings, string, AppSettings> change)
    {
        var value = box.Text?.Trim() ?? "";
        if (_isLoading || value == current(SettingsService.Get()))
        {
            return;
        }

        Change(settings => change(settings, value));
        UserInitialsBox.Watermark = SettingsService.InitialsOf(SettingsService.AuthorName);
    }

    private void OnRibbonChanged()
    {
        if (_isLoading || _window is null)
        {
            return;
        }

        var collapsed = RibbonSwitch.IsChecked == true;
        SettingsService.Remember(settings => settings with { IsRibbonCollapsed = collapsed });
        foreach (var window in OfficeApplication.Instance.DocumentWindows)
        {
            window.Ribbon.IsCollapsed = collapsed;
        }
    }

    private void OnAutostartChanged()
    {
        if (_isLoading)
        {
            return;
        }

        try
        {
            if (AutostartSwitch.IsChecked == true)
            {
                AutostartService.Enable(OfficeApplication.Instance.ExecutablePath);
            }
            else
            {
                AutostartService.Disable();
            }
        }
        catch (BusinessException exception)
        {
            Message.Show(exception.Message, InfoSeverity.Error);
            Load();
        }
    }

    private async void OnChooseFolderClick(object? sender, RoutedEventArgs e)
    {
        if (_window is null)
        {
            return;
        }

        var folder = await OfficeApplication.FileDialogs.PickFolderAsync(_window, SettingsService.SaveFolder);
        if (folder is not null)
        {
            Change(settings => settings with { DefaultSaveFolder = folder });
            Load();
        }
    }

    private void OnResetFolderClick(object? sender, RoutedEventArgs e)
    {
        Change(settings => settings with { DefaultSaveFolder = "" });
        Load();
    }

    private void OnRepairTypesClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            FileAssociations.RepairForThisApp(OfficeApplication.Instance.ExecutablePath);
            Message.Show(T("Die Dateitypen wurden erneut eingetragen.", "The file types were registered again."), InfoSeverity.Success);
            Load();
        }
        catch (BusinessException exception)
        {
            Message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    private void OnDefaultAppsClick(object? sender, RoutedEventArgs e) =>
        Ui.OpenExternal($"ms-settings:defaultapps?registeredAppUser={AppInfo.ProductName}");

    // ===== Updates =====

    private void OnUpdateChanged(object? sender, EventArgs e) => Ui.Post(RefreshUpdate);

    private void RefreshUpdate()
    {
        LastCheckText.Text = UpdateService.LastCheck is { } last ? Ui.FormatDateTime(last) : "–";
        var result = UpdateService.LastResult;
        InstallUpdateButton.IsVisible = result is { IsUpdateAvailable: true, CanInstall: true } && UpdateService.CanUpdate; // else the message names the way
        CheckUpdateButton.IsVisible = UpdateService.CanUpdate;
        LauncherManagedCard.IsVisible = LauncherLink.IsManaged;
        if (AppInfo.IsLocalBuild)
        {
            UpdateMessage.Show(T("Lokaler Build – er bekommt keine Updates. Installierte Versionen aus GitHub aktualisieren sich selbst.", "Local build – it gets no updates. Installed versions from GitHub update themselves."), InfoSeverity.Info);
        }
        else if (AccessPolicy.AreUpdatesDisabled)
        {
            UpdateMessage.Show(T("Von Ihrer Organisation festgelegt: Updates sind deaktiviert (Richtlinie DisableUpdates).", "Set by your organization: updates are turned off (policy DisableUpdates)."), InfoSeverity.Warning);
        }
        else if (result is not null)
        {
            UpdateMessage.Show(UpdateService.Downloaded is { } downloaded && result.IsUpdateAvailable
                ? F("Version {0} ist geladen und wird beim Schließen installiert.", "Version {0} is downloaded and will be installed when you close the app.", downloaded.Manifest.Version)
                : result.Message, result.HasFailed ? InfoSeverity.Warning : result.IsUpdateAvailable ? InfoSeverity.Success : InfoSeverity.Info);
        }
        else
        {
            UpdateMessage.Hide();
        }
    }

    private async void OnCheckUpdateClick(object? sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        try
        {
            await UpdateCoordinator.CheckAsync();
        }
        catch (BusinessException exception)
        {
            UpdateMessage.Show(exception.Message, InfoSeverity.Error);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
            RefreshUpdate();
        }
    }

    private async void OnInstallUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (UpdateService.LastResult is not { Manifest: { } manifest })
        {
            return;
        }

        InstallUpdateButton.IsEnabled = false;
        UpdateProgress.IsVisible = true;
        try
        {
            await UpdateCoordinator.InstallNowAsync(manifest, new Progress<double>(value => UpdateProgress.Value = value));
        }
        catch (Exception exception) when (exception is BusinessException or HttpRequestException or IOException)
        {
            UpdateMessage.Show(exception.Message, InfoSeverity.Error);
        }
        finally
        {
            InstallUpdateButton.IsEnabled = true;
            UpdateProgress.IsVisible = false;
        }
    }

    /// <summary>An app MatLauncher keeps up to date: its page in the launcher (MatLauncher docs/MANAGED-APPS.md).</summary>
    private void OnShowInLauncherClick(object? sender, RoutedEventArgs e) => LauncherLink.ShowInLauncher();

    private void OnReleasePageClick(object? sender, RoutedEventArgs e) => Ui.OpenExternal(UpdateService.ReleasePageUrl(AppInfo.Channel == "local" ? "release" : AppInfo.Channel));

    private void OnOpenDataFolderClick(object? sender, RoutedEventArgs e) => Ui.OpenExternal(AppPaths.DataDirectory);

    private void OnOpenLogFolderClick(object? sender, RoutedEventArgs e) => Ui.OpenExternal(AppPaths.LogDirectory);
}
