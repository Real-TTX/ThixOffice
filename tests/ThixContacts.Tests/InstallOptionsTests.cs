using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using ThixContacts.Core;
using ThixOffice.Core.Business;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Pages;
using static ThixContacts.Tests.TestData;

namespace ThixContacts.Tests;

/// <summary>
/// ThixContacts' install options (SETUP-08: its installer.json, what the setup assistant and ThixLauncher ask) and "Anwendung ins Tray minimieren":
/// off by default – an ordinary program, closing its window ends it.
/// </summary>
public sealed class InstallOptionsTests
{
    [AvaloniaFact]
    public void The_installer_json_offers_the_start_at_sign_in_and_the_tray_both_off()
    {
        using var data = new TestData();
        var config = InstallerOptions.Config;

        Assert.False(config.Autostart?.Default);
        Assert.False(config.MinimizeToTray?.Default);
        Assert.False(ThixContactsApp.Definition.MinimizeToTrayDefault); // the setting's default is the same
        Assert.True(config.AutomaticUpdates?.Default);
        Assert.Equal([".vcf"], config.FileTypes.Select(type => type.Extension));
        Assert.Equal(["--desktop-shortcut=no", "--autostart=no", "--automatic-updates=yes", "--minimize-to-tray=no", "--file-types=none"],
            InstallerOptions.ToArguments(InstallerOptions.Defaults));

        if (!OperatingSystem.IsWindows())
        {
            return; // the setup assistant exists on Windows only
        }

        var setup = OfficeSetup.Options(ThixContactsApp.Definition).ToList();
        Assert.Contains(setup, option => option is { Key: "autostart", IsOn: false });
        Assert.Contains(setup, option => option is { Key: "tray", Title: "Anwendung ins Tray minimieren", IsOn: false });
        var answers = OfficeSetup.Choices(setup.ToDictionary(option => option.Key, option => option.IsOn));
        Assert.Equal(((bool?)false, (bool?)false), (answers.Autostart, answers.MinimizeToTray));
    }

    [AvaloniaFact]
    public async Task Anwendung_ins_Tray_minimieren_turned_on_hides_ThixContacts_into_the_tray_and_off_again_closing_ends_it()
    {
        using var data = new TestData();
        var icon = new TrayIcon();
        TrayIcon.SetIcons(Application.Current!, [icon]);
        var exits = 0;
        void CountExit(object? sender, EventArgs e) => exits++;
        TestData.App.ExitRequested += CountExit;
        try
        {
            var window = await WindowAsync(sample: false);

            // off by default (an ordinary program): no icon
            Assert.False(SettingsService.MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.False(icon.IsVisible);
            window.ShowSettings(SettingsPage.GeneralTab);
            await SettleAsync();
            var page = Assert.IsType<SettingsPage>(window.Backstage.CurrentPage);
            Assert.False(page.TraySwitch.IsChecked);
            Assert.Contains("Schließen beendet ThixContacts", page.TrayRow.Description);

            // turned on: the icon is there, the X only hides the window and "ThixContacts öffnen" brings it back
            page.TraySwitch.IsChecked = true;
            await SettleAsync();
            Assert.True(SettingsService.MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.True(icon.IsVisible);
            window.TitleBar.CaptionButtons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // the X
            await SettleAsync();
            Assert.False(window.IsVisible);
            Assert.Same(window, Assert.Single(TestData.App.DocumentWindows));
            TestData.App.CreateTrayMenu().Build().Single(entry => entry.Role == MatDesktop.MatTrayRole.Open).Run!();
            await SettleAsync();
            Assert.True(window.IsVisible);
            Assert.Equal(0, exits);

            // off again: no icon, the X closes the window – the last one: ThixContacts ends – on macOS too
            page.TraySwitch.IsChecked = false;
            await SettleAsync();
            TrayBehavior.ApplyTrayIcon();
            Assert.False(icon.IsVisible);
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
