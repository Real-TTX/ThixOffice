namespace ThixOffice.Core.Models;

/// <summary>"Erscheinungsbild": Wie das System, Hell, Dunkel (DESK-02).</summary>
public enum ThemeChoice
{
    System = 0,
    Light = 1,
    Dark = 2,
}

/// <summary>
/// The settings of an app on this computer (settings.json in its data folder). Only <see cref="Business.SettingsService"/>
/// writes them. The autostart is no value in here: the entry itself (Run key / LaunchAgent) is the truth, and it is off
/// unless the user turns it on (an editor does not start with the computer by default).
/// </summary>
public sealed record AppSettings
{
    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    /// <summary>"Benutzername" – the author of comments (empty: the user's name from the system).</summary>
    public string UserName { get; init; } = "";

    /// <summary>"Initialen" (empty: from the name).</summary>
    public string UserInitials { get; init; } = "";

    /// <summary>"Rechtschreibung während der Eingabe überprüfen" (red wavy lines under unknown words).</summary>
    public bool CheckSpellingAsYouType { get; init; } = true;

    // ===== Updates =====

    public bool CheckForUpdates { get; init; } = true;

    /// <summary>Install new versions without asking – when the app closes, never under the user's hands.</summary>
    public bool InstallUpdatesAutomatically { get; init; } = true;

    // ===== Documents =====

    /// <summary>How many documents "Zuletzt verwendet" keeps (pinned ones are not counted).</summary>
    public int RecentListSize { get; init; } = 25;

    /// <summary>Where "Speichern unter" starts; empty = the documents folder of the user.</summary>
    public string DefaultSaveFolder { get; init; } = "";

    /// <summary>Keep the previous version as "&lt;name&gt;.bak" next to the document when saving.</summary>
    public bool KeepBackupCopy { get; init; }

    /// <summary>How often unsaved changes are written to a recovery file (minutes, 0 = never).</summary>
    public int AutoRecoverMinutes { get; init; } = 5;

    // ===== ThixCloud =====

    /// <summary>The sign-in at ThixCloud (only CloudService changes it).</summary>
    public CloudSettings Cloud { get; init; } = new();

    // ===== Remembered by the app =====

    /// <summary>The ribbon shows only its tabs (Strg+F1).</summary>
    public bool IsRibbonCollapsed { get; init; }

    /// <summary>The normal size of a document window (device-independent pixels; also while it is maximised: the size it goes back to).</summary>
    public double WindowWidth { get; init; } = 1180;

    public double WindowHeight { get; init; } = 760;

    /// <summary>
    /// Where the document window moved last was: its top left corner in the units of the desktop (MatDesktop's MatWindowPlacement), null when none was
    /// ever placed (it starts centred). At the start MatDesktop checks it against the screens connected now.
    /// </summary>
    public int? WindowX { get; init; }

    public int? WindowY { get; init; }

    /// <summary>How that window was shown: Normal, Maximized or FullScreen (MatWindowMode; the first window of a start is shown so again).</summary>
    public string WindowMode { get; init; } = "Normal";

    /// <summary>
    /// Small choices an app remembers by itself between sessions, by key (ThixShow: the screen of the show, Referentenansicht,
    /// Wiederholen). Each app has its own settings file, so keys need no prefix.
    /// </summary>
    public IReadOnlyDictionary<string, string> AppValues { get; init; } = new Dictionary<string, string>();
}
