using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using ThixOffice.Core.Business;
using ThixOffice.Core.Infrastructure;

namespace ThixOffice.Desktop;

/// <summary>
/// "Anwendung ins Tray minimieren" (<see cref="Core.Models.AppSettings.MinimizeToTray"/>, the app's installer.json, Einstellungen › Allgemein), the same
/// in every app of the suite. On: the icon in the tray (macOS: the menu bar); closing the window of a workspace app only hides it, a document app keeps
/// running after its last window; a start in the background (at sign-in, after a quiet install with "--start") shows no window; on macOS the Dock shows
/// the app only while one of its windows is open. Off: no tray icon, the app ends with its last window – on macOS too, there an ordinary app in the
/// Dock –, every start shows a window.
/// </summary>
public static class TrayBehavior
{
    /// <summary>The words of the option – the same in Einstellungen, the setup and MatLauncher's install dialog.</summary>
    public static string Title => T("Anwendung ins Tray minimieren", "Minimize to tray");

    private static bool? _inDock;

    /// <summary>The setting as it applies (the user's choice, else the app's default).</summary>
    public static bool MinimizeToTray => SettingsService.MinimizeToTray;

    /// <summary>What the option does on this system.</summary>
    public static string Description => DescriptionFor(AppInfo.ProductName, OperatingSystem.IsMacOS());

    /// <summary>What the option does for <paramref name="appName"/> on macOS or on Windows.</summary>
    public static string DescriptionFor(string appName, bool isMacOS) => isMacOS
        ? F("Beim Schließen läuft {0} in der Menüleiste weiter, ohne Symbol im Dock – aus: Schließen beendet {0}", "When closed, {0} keeps running in the menu bar, without an icon in the Dock – off: closing quits {0}", appName)
        : F("Beim Schließen läuft {0} im Infobereich der Taskleiste weiter – aus: kein Symbol dort, Schließen beendet {0}", "When closed, {0} keeps running in the notification area of the taskbar – off: no icon there, closing quits {0}", appName);

    /// <summary>Shows or hides the tray icon as the setting says (at start and after every change in Einstellungen).</summary>
    public static void ApplyTrayIcon()
    {
        var visible = MinimizeToTray;
        if (Application.Current is { } application && Avalonia.Controls.TrayIcon.GetIcons(application) is { } icons)
        {
            foreach (var icon in icons)
            {
                icon.IsVisible = visible;
            }
        }
    }

    /// <summary>
    /// macOS: in the Dock while a window of the app is shown – or always, when the app does not live in the menu bar. Only in the running app: never in
    /// the headless tests or the snapshots (AppKit must not be called from a test host).
    /// </summary>
    public static void ApplyDock(bool windowShown)
    {
        if (!OperatingSystem.IsMacOS() || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime)
        {
            return;
        }

        var inDock = windowShown || !MinimizeToTray;
        if (_inDock == inDock)
        {
            return;
        }

        _inDock = inDock;
        Core.Platform.MacOS.MacDock.Show(inDock);
    }
}
