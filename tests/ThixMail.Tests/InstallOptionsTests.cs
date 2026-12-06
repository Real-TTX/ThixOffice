using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using MatDesktop;
using ThixMail.Core;
using ThixOffice.Core.Business;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Pages;
using static ThixMail.Tests.TestData;

namespace ThixMail.Tests;

/// <summary>
/// ThixMail's install options (SETUP-08: its installer.json, what the setup assistant and ThixLauncher ask) and "Anwendung ins Tray minimieren": on by
/// default – new mail must arrive with the window closed.
/// </summary>
public sealed class InstallOptionsTests
{
    [AvaloniaFact]
    public void The_installer_json_starts_ThixMail_at_sign_in_and_keeps_it_in_the_tray_by_default()
    {
        using var data = new TestData();
        var config = InstallerOptions.Config;

        Assert.True(config.Autostart?.Default);
        Assert.True(config.MinimizeToTray?.Default);
        Assert.True(ThixMailApp.Definition.MinimizeToTrayDefault); // the setting's default is the same
        Assert.True(config.AutomaticUpdates?.Default);
        Assert.Equal([".eml"], config.FileTypes.Select(type => type.Extension));
        Assert.Empty(InstallerOptions.Defaults.FileTypes!);
        Assert.Equal(["--desktop-shortcut=no", "--autostart=yes", "--automatic-updates=yes", "--minimize-to-tray=yes", "--file-types=none"],
            InstallerOptions.ToArguments(InstallerOptions.Defaults));

        if (!OperatingSystem.IsWindows())
        {
            return; // the setup assistant exists on Windows only
        }

        // The setup assistant asks the same, each as its default.
        var setup = OfficeSetup.Options(ThixMailApp.Definition).ToList();
        Assert.Contains(setup, option => option is { Key: "autostart", IsOn: true });
        var tray = Assert.Single(setup, option => option.Key == "tray");
        Assert.Equal(("Anwendung ins Tray minimieren", true), (tray.Title, tray.IsOn));
        Assert.Equal("Beim Schließen läuft ThixMail im Infobereich der Taskleiste weiter – aus: kein Symbol dort, Schließen beendet ThixMail", tray.Description);
        var answers = OfficeSetup.Choices(setup.ToDictionary(option => option.Key, option => option.IsOn));
        Assert.Equal(((bool?)false, (bool?)true, (bool?)true, (bool?)true), (answers.DesktopShortcut, answers.Autostart, answers.AutomaticUpdates, answers.MinimizeToTray));
    }

    [AvaloniaFact]
    public async Task Anwendung_ins_Tray_minimieren_turned_off_takes_the_tray_icon_away_and_closing_ends_ThixMail()
    {
        using var data = new TestData();
        var icon = new TrayIcon();
        TrayIcon.SetIcons(Application.Current!, [icon]);
        var exits = 0;
        void CountExit(object? sender, EventArgs e) => exits++;
        TestData.App.ExitRequested += CountExit;
        try
        {
            var window = await data.WindowAsync(sample: false);

            // on by default (new mail must arrive): the icon is there, the X only hides the window – ThixMail keeps fetching mail
            Assert.Null(SettingsService.Get().MinimizeToTray);
            Assert.True(SettingsService.MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.True(icon.IsVisible);
            window.TitleBar.CaptionButtons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // the X
            await SettleAsync();
            Assert.False(window.IsVisible);
            Assert.Same(window, Assert.Single(TestData.App.DocumentWindows));
            Assert.False(EditorOf(window).Document.IsClosed);

            // "ThixMail öffnen" in the tray shows it again (TRAY-01: "Beenden" is last), and closing hides it once more
            var menu = TestData.App.CreateTrayMenu().Build();
            Assert.Equal("ThixMail öffnen", menu.Single(entry => entry.Role == MatTrayRole.Open).Text);
            Assert.Equal("Beenden", menu[^1].Text);
            menu.Single(entry => entry.Role == MatTrayRole.Open).Run!();
            await SettleAsync();
            Assert.True(window.IsVisible);
            window.CloseToTrayOrExit();
            await SettleAsync();
            Assert.False(window.IsVisible);
            Assert.Equal(0, exits);

            // turned off in Einstellungen › Allgemein: no icon, the X ends ThixMail instead of hiding it into a tray that is not there
            TestData.App.NewDocumentWindow(); // a second start brings the hidden window back
            await SettleAsync();
            Assert.True(window.IsVisible);
            window.ShowSettings(SettingsPage.GeneralTab);
            await SettleAsync();
            var page = Assert.IsType<SettingsPage>(window.Backstage.CurrentPage);
            Assert.True(page.TraySwitch.IsChecked);
            Assert.Contains("Schließen beendet ThixMail", page.TrayRow.Description);
            Assert.Contains("ohne Fenster", page.AutostartRow.Description);
            page.TraySwitch.IsChecked = false;
            await SettleAsync();
            Assert.False(SettingsService.MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.False(icon.IsVisible);

            // on again: the icon comes back; off once more, and the X closes the window – the last one: ThixMail ends (on macOS too)
            page.TraySwitch.IsChecked = true;
            await SettleAsync();
            TrayBehavior.ApplyTrayIcon();
            Assert.True(icon.IsVisible);
            page.TraySwitch.IsChecked = false;
            await SettleAsync();
            window.TitleBar.CaptionButtons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await SettleAsync();
            Assert.Empty(TestData.App.DocumentWindows);
            Assert.Equal(1, exits);
        }
        finally
        {
            TestData.App.ExitRequested -= CountExit;
            TrayIcon.SetIcons(Application.Current!, []);
            icon.Dispose();
        }
    }
}
