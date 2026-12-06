using Avalonia.Headless.XUnit;
using ThixData.Core;
using ThixOffice.Core.Business;
using ThixOffice.Desktop;

namespace ThixData.Tests;

/// <summary>ThixData's install options (SETUP-08: its installer.json, what the setup assistant and ThixLauncher ask).</summary>
public sealed class InstallOptionsTests
{
    [AvaloniaFact]
    public void The_installer_json_offers_every_type_ThixData_opens_and_accdb_by_default()
    {
        using var data = new TestData();
        var config = InstallerOptions.Config;

        Assert.NotNull(config.DesktopShortcut);
        Assert.False(config.DesktopShortcut.Default);
        Assert.True(config.AutomaticUpdates?.Default);
        Assert.False(config.Autostart?.Default); // an editor does not start with the computer
        Assert.False(config.MinimizeToTray?.Default); // an ordinary program: closing its last window ends it
        Assert.Equal(ThixDataApp.Definition.MinimizeToTrayDefault, config.MinimizeToTray?.Default);
        Assert.Equal(
            ThixDataApp.Definition.SupportedTypes.Select(type => (type.Extension, type.Description)).Order(),
            config.FileTypes.Select(type => (type.Extension, type.Name)).Order());
        Assert.Equal([".accdb"], InstallerOptions.Defaults.FileTypes);
        Assert.Equal(".accdb", ThixDataApp.Definition.DefaultType.Extension);

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var setup = OfficeSetup.Options(ThixDataApp.Definition).ToList();
        Assert.Contains(setup, option => option is { Key: "type:.accdb", IsOn: true });
        Assert.Contains(setup, option => option is { Key: "autostart", IsOn: false });
        Assert.Contains(setup, option => option is { Key: "tray", Title: "Anwendung ins Tray minimieren", IsOn: false });
        Assert.Contains(setup, option => option is { Key: "type:.sqlite", IsOn: false });
    }
}
