using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using MatDesktop;
using ThixOffice.Core.Business;
using ThixOffice.Core.Formats.OfficeCrypto;
using ThixOffice.Core.Infrastructure;
using ThixOffice.Core.Models;
using ThixOffice.Core.Platform;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Pages;
using ThixOffice.Desktop.Shell;

namespace ThixOffice.Desktop;

/// <summary>
/// "&lt;App&gt; --snapshot &lt;folder&gt;": draws the windows of an app into PNG files without a screen (Avalonia headless with
/// Skia, the real windows, theme and fonts of the machine), in light and dark – the pictures of the README and of the
/// reviews. It works in a temporary data folder (OfficeProgram sets it) with the app's sample document, a typical
/// installation (version 0.1.0 on the release channel, ANNA-PC, C:\Users\Anna\Dokumente) and a sample list of recent
/// documents: no real document, path, setting, registry value, network or update check shows up.
/// </summary>
public static class OfficeSnapshot
{
    public const string Argument = "--snapshot";

    /// <summary>"--language de|en": the language of the pictures (German without it).</summary>
    public const string LanguageArgument = "--language";

    public const string Version = "0.1.0";

    public const string Channel = "release";

    public const string MachineName = "ANNA-PC";

    private const string Documents = @"C:\Users\Anna\Dokumente";

    private static readonly string[] Themes = ["light", "dark"];

    private static readonly string[] WindowPictures =
    [
        "main", "main-ribbon-collapsed", "backstage-new", "backstage-open", "backstage-saveas", "backstage-settings",
        "backstage-settings-save", "backstage-settings-updates", "backstage-about", "dialog-save-changes", "dialog-password", "dialog-encrypt",
    ];

    /// <summary>The window pictures of a workspace app (no document flows: no Neu/Öffnen/Speichern unter, no tab Speichern, no unsaved question).</summary>
    private static readonly string[] WorkspacePictures = ["main", "main-ribbon-collapsed", "backstage-settings", "backstage-settings-updates", "backstage-about"];

    private static readonly string[] SetupPictures = ["setup-welcome", "setup-options", "setup-update", "setup-uninstall"];

    /// <summary>The pictures of MatCloud and MatDrive (an app with a cloud id): drawn against the sample cloud in memory.</summary>
    private static readonly string[] CloudPictures =
    [
        "backstage-open-signin", "backstage-open-drive", "backstage-saveas-drive", "backstage-settings-cloud", "main-drive-pending", "dialog-drive-conflict",
    ];

    /// <summary>Every file a snapshot writes, by app id: thixwrite-main-light.png …</summary>
    public static IReadOnlyList<string> FileNames(string appId) => FileNames(appId, [], hasCloud: false, isWorkspace: false);

    /// <summary>Every file a snapshot of <paramref name="app"/> writes, its own scenes (<see cref="OfficeApplication.SnapshotScenes"/>) included.</summary>
    public static IReadOnlyList<string> FileNames(OfficeApplication app) => FileNames(app.Definition.Id, app.SnapshotScenes, app.Definition.HasCloud, app.Definition.IsWorkspace);

    private static IReadOnlyList<string> FileNames(string appId, IEnumerable<string> scenes, bool hasCloud, bool isWorkspace) =>
        [.. (isWorkspace ? WorkspacePictures : WindowPictures).Concat(scenes)
            .Concat(hasCloud ? isWorkspace ? ["backstage-settings-cloud"] : CloudPictures : [])
            .Concat(SetupPictures).SelectMany(name => Themes.Select(theme => $"{appId}-{name}-{theme}.png"))];

    /// <summary>The command: sets Avalonia up headless, draws every picture into the folder, ends with 0 (all written) or 1.</summary>
    public static int Run<TApp>(string[] args)
        where TApp : OfficeApplication, new()
    {
        var index = Array.IndexOf(args, Argument);
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Usage: {AppInfo.ProductName} {Argument} <folder> [{LanguageArgument} de|en]");
            return 2;
        }

        var folder = Path.GetFullPath(args[index + 1]);
        AppBuilder.Configure<TApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();
        AvaloniaSynchronizationContext.InstallIfNeeded();
        var language = Array.IndexOf(args, LanguageArgument) is var at and >= 0 && at + 1 < args.Length ? MatLanguage.Normalize(args[at + 1]) ?? MatLanguage.German : MatLanguage.German;
        OfficeApplication.ApplyLanguage(language);

        int exitCode;
        try
        {
            var report = Render(OfficeApplication.Instance, folder);
            foreach (var file in report.Written)
            {
                Console.WriteLine($"written  {Path.Combine(folder, file)}");
            }

            foreach (var (file, reason) in report.Skipped)
            {
                Console.WriteLine($"skipped  {file}: {reason}");
            }

            exitCode = report.Written.Count + report.Skipped.Count == FileNames(OfficeApplication.Instance).Count ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Snapshot failed: {exception}");
            exitCode = 1;
        }

        try
        {
            Directory.Delete(AppPaths.DataDirectory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return exitCode;
    }

    /// <summary>
    /// Draws every picture into <paramref name="folder"/> (Avalonia must run headless and the data folder must be a fresh one:
    /// the command and the UI tests take care of both). Existing files of the same names are replaced.
    /// </summary>
    public static SnapshotReport Render(OfficeApplication app, string folder)
    {
        Directory.CreateDirectory(folder);
        var report = new SnapshotReport();
        var id = app.Definition.Id;
        var previousTheme = Application.Current!.RequestedThemeVariant;
        using (Isolate(app))
        {
            foreach (var theme in Themes)
            {
                Application.Current.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
                RenderWindow(app, folder, theme, report);
                RenderSetup(app, folder, theme, report);
            }
        }

        Application.Current.RequestedThemeVariant = previousTheme;
        return report;

        void RenderWindow(OfficeApplication application, string target, string theme, SnapshotReport written)
        {
            if (application.Definition.IsWorkspace)
            {
                RenderWorkspace(application, target, theme, written);
                return;
            }

            var window = application.ShowWindow(application.CreateSampleDocument(Path.Combine(Documents, application.SampleDocumentName + application.Definition.SaveType.Extension)));
            window.Width = 1180;
            window.Height = 760;
            Settle(window, waitLonger: true);
            Save(window, target, $"{id}-main-{theme}.png", written);

            window.Ribbon.IsCollapsed = true;
            Settle(window);
            Save(window, target, $"{id}-main-ribbon-collapsed-{theme}.png", written);
            window.Ribbon.IsCollapsed = false;
            Settle(window);

            foreach (var scene in application.SnapshotScenes)
            {
                var shown = application.ShowSnapshotScene(window, scene);
                Settle(shown, waitLonger: true);
                Save(shown, target, $"{id}-{scene}-{theme}.png", written);
                application.EndSnapshotScene(window, scene, shown);
                Settle(window);
            }

            foreach (var (page, name) in new[] { (OfficeWindow.NewPageId, "new"), (OfficeWindow.OpenPageId, "open"), (OfficeWindow.SaveAsPageId, "saveas") })
            {
                window.Backstage.Open(page);
                if (window.Backstage.CurrentPage is OpenPage open && open.Rows.Count > 1)
                {
                    open.Select(open.Rows[1].Path);
                }

                Settle(window);
                Save(window, target, $"{id}-backstage-{name}-{theme}.png", written);
            }

            foreach (var (tab, name) in new[] { (SettingsPage.GeneralTab, "settings"), (SettingsPage.SaveTab, "settings-save"), (SettingsPage.UpdatesTab, "settings-updates") })
            {
                window.ShowSettings(tab);
                Settle(window);
                Save(window, target, $"{id}-backstage-{name}-{theme}.png", written);
            }

            window.Backstage.Open(OfficeWindow.AboutPageId);
            (window.Backstage.CurrentPage as AboutPage)?.ShowMachine($"Microsoft Windows 10.0.26100 (win-x64), .NET 10.0.0", $@"C:\Users\Anna\AppData\Local\{application.Definition.Name}");
            Settle(window);
            Save(window, target, $"{id}-backstage-about-{theme}.png", written);
            window.Backstage.Close();
            if (application.Definition.HasCloud)
            {
                RenderCloud(application, window, target, theme, written);
            }

            _ = SaveChangesDialog.AskAsync(window, window.Document.Title);
            Settle(window);
            var dialog = window.OwnedWindows.OfType<QuestionDialog>().Single();
            Settle(dialog);
            Save(dialog, target, $"{id}-dialog-save-changes-{theme}.png", written);
            dialog.Close();
            Settle(window);

            // the password of a protected file, after a wrong one
            var password = DocumentPasswordDialog.ForOpening(DocumentService.SuggestedFileName(window.Document), _ => throw new WrongPasswordException());
            _ = password.ShowAsync(window);
            Settle(password);
            password.PasswordBox.Text = "kennwort";
            Wait(password.TryAsync());
            Settle(password);
            Save(password, target, $"{id}-dialog-password-{theme}.png", written);
            password.Close();
            Settle(window);

            var encrypt = new EncryptDocumentDialog(window.Document);
            _ = encrypt.ShowAsync(window);
            Settle(encrypt);
            encrypt.PasswordBox.Text = "Geheim-2026";
            Settle(encrypt);
            Save(encrypt, target, $"{id}-dialog-encrypt-{theme}.png", written);
            encrypt.Close();
            Settle(window);

            window.CloseKeepingRecovery();
            DocumentService.DiscardRecovery(window.Document);
            Settle(window);
        }
    }

    /// <summary>
    /// The one window of a workspace app with its sample data (<see cref="OfficeApplication.CreateWorkspaceSample"/>): the window, collapsed
    /// ribbon, the app's scenes, Einstellungen (Allgemein, Updates, and Cloud signed in at the sample cloud), Info.
    /// </summary>
    private static void RenderWorkspace(OfficeApplication app, string folder, string theme, SnapshotReport report)
    {
        var id = app.Definition.Id;
        var window = app.ShowWindow(app.CreateWorkspaceSample());
        window.Width = 1180;
        window.Height = 760;
        Settle(window, waitLonger: true);
        Save(window, folder, $"{id}-main-{theme}.png", report);

        window.Ribbon.IsCollapsed = true;
        Settle(window);
        Save(window, folder, $"{id}-main-ribbon-collapsed-{theme}.png", report);
        window.Ribbon.IsCollapsed = false;
        Settle(window);

        foreach (var scene in app.SnapshotScenes)
        {
            var shown = app.ShowSnapshotScene(window, scene);
            Settle(shown, waitLonger: true);
            Save(shown, folder, $"{id}-{scene}-{theme}.png", report);
            app.EndSnapshotScene(window, scene, shown);
            Settle(window);
        }

        foreach (var (tab, name) in new[] { (SettingsPage.GeneralTab, "settings"), (SettingsPage.UpdatesTab, "settings-updates") })
        {
            window.ShowSettings(tab);
            Settle(window);
            Save(window, folder, $"{id}-backstage-{name}-{theme}.png", report);
        }

        window.Backstage.Open(OfficeWindow.AboutPageId);
        (window.Backstage.CurrentPage as AboutPage)?.ShowMachine($"Microsoft Windows 10.0.26100 (win-x64), .NET 10.0.0", $@"C:\Users\Anna\AppData\Local\{app.Definition.Name}");
        Settle(window);
        Save(window, folder, $"{id}-backstage-about-{theme}.png", report);
        window.Backstage.Close();

        if (app.Definition.HasCloud)
        {
            SettingsService.UpdateCloud(_ => new CloudSettings { ServerUrl = SampleCloud.ServerUrl, UserName = SampleCloud.UserName, DeviceName = MachineName });
            Wait(Task.Run(() => CloudService.ConnectAsync(SampleCloud.ServerUrl, SampleCloud.UserName, SampleCloud.Password, MachineName)));
            window.ShowSettings(SettingsPage.CloudTab);
            Settle(window, waitLonger: true);
            Save(window, folder, $"{id}-backstage-settings-cloud-{theme}.png", report);
            window.Backstage.Close();
            Wait(Task.Run(CloudService.DisconnectAsync));
            SettingsService.UpdateCloud(_ => new CloudSettings());
            CloudService.ShowStatusForSnapshot(null);
        }

        app.EndWorkspaceSample(window);
        window.CloseKeepingRecovery();
        Settle(window);
    }

    /// <summary>
    /// MatCloud and MatDrive against the sample cloud in memory: the sign-in in the place MatDrive (not signed in yet), then signed in
    /// the place MatDrive of Öffnen and of Speichern unter, Einstellungen › Cloud, a document whose save waits for its upload (the title
    /// bar says "Nicht hochgeladen") and the question after a conflict.
    /// </summary>
    private static void RenderCloud(OfficeApplication app, OfficeWindow window, string folder, string theme, SnapshotReport report)
    {
        var id = app.Definition.Id;
        SettingsService.UpdateCloud(_ => new CloudSettings { ServerUrl = SampleCloud.ServerUrl, UserName = SampleCloud.UserName, DeviceName = MachineName });
        CloudService.ShowStatusForSnapshot(null);
        window.Backstage.Open(OfficeWindow.OpenPageId);
        ((OpenPage)window.Backstage.CurrentPage!).ShowPlace(DocumentPlace.Drive);
        Settle(window);
        Save(window, folder, $"{id}-backstage-open-signin-{theme}.png", report);

        Wait(Task.Run(() => CloudService.ConnectAsync(SampleCloud.ServerUrl, SampleCloud.UserName, SampleCloud.Password, MachineName)));
        window.Backstage.Open(OfficeWindow.OpenPageId);
        var open = (OpenPage)window.Backstage.CurrentPage!;
        open.ShowPlace(DocumentPlace.Drive);
        Wait(open.Drive!.LoadTask);
        open.Drive.Select("Quartalsbericht" + app.Definition.SaveType.Extension);
        Settle(window, waitLonger: true);
        Save(window, folder, $"{id}-backstage-open-drive-{theme}.png", report);

        window.Backstage.Open(OfficeWindow.SaveAsPageId);
        var saveAs = (SaveAsPage)window.Backstage.CurrentPage!;
        saveAs.ShowPlace(DocumentPlace.Drive);
        Wait(saveAs.Drive!.LoadTask);
        Settle(window, waitLonger: true);
        Save(window, folder, $"{id}-backstage-saveas-drive-{theme}.png", report);

        window.ShowSettings(SettingsPage.CloudTab);
        Settle(window, waitLonger: true);
        Save(window, folder, $"{id}-backstage-settings-cloud-{theme}.png", report);
        window.Backstage.Close();

        var document = window.Document;
        var name = document.Title;
        document.SetDrive(new DriveOrigin { ServerUrl = SampleCloud.ServerUrl, UserName = SampleCloud.UserName, ItemId = 4711, Name = name, Location = "/Projekte", IsUploadPending = true }, DriveSyncState.NotUploaded);
        CloudService.ShowStatusForSnapshot(new CloudStatus(CloudState.Offline, T("Offline – die MatCloud ist nicht erreichbar", "Offline – MatCloud can’t be reached")));
        window.ShowMessage(F("„{0}“ ist auf diesem Computer gespeichert, aber noch nicht in MatDrive: Die MatCloud ist nicht erreichbar. Es wird hochgeladen, sobald sie wieder erreichbar ist.", "“{0}” is saved on this computer but not in MatDrive yet: MatCloud can’t be reached. It will be uploaded as soon as it can be reached again.", name), InfoSeverity.Warning, isClosable: true);
        Settle(window, waitLonger: true);
        Save(window, folder, $"{id}-main-drive-pending-{theme}.png", report);
        window.ShowMessage(null);

        _ = DriveDialogs.AskConflictAsync(window, name, F("„{0}“ wurde in MatDrive inzwischen geändert (von „LAPTOP-BERT“).", "“{0}” has changed in MatDrive in the meantime (by “LAPTOP-BERT”).", name));
        Settle(window);
        var dialog = window.OwnedWindows.OfType<QuestionDialog>().Single();
        Settle(dialog);
        Save(dialog, folder, $"{id}-dialog-drive-conflict-{theme}.png", report);
        dialog.Close();
        Settle(window);

        document.SetDrive(null, DriveSyncState.Uploaded);
        Wait(Task.Run(CloudService.DisconnectAsync));
        SettingsService.UpdateCloud(_ => new CloudSettings());
        CloudService.ShowStatusForSnapshot(null);
        Settle(window);
    }

    /// <summary>Waits for a task while the dispatcher runs (its continuations need the UI thread).</summary>
    private static void Wait(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!task.IsCompleted && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        task.GetAwaiter().GetResult();
    }

    private static void RenderSetup(OfficeApplication app, string folder, string theme, SnapshotReport report)
    {
        foreach (var name in SetupPictures)
        {
            var file = $"{app.Definition.Id}-{name}-{theme}.png";
            if (!OperatingSystem.IsWindows())
            {
                report.Skipped.Add((file, "the setup assistant exists on Windows only (macOS: the app bundle and the dmg)"));
                continue;
            }

            var programFolder = $@"C:\Users\Anna\AppData\Local\Programs\{app.Definition.Name}";
            var window = OfficeSetup.Create(app, name == "setup-uninstall", name == "setup-update", name == "setup-update" ? "0.1.4-20261112" : Version, programFolder, _ => Task.CompletedTask);
            window.Show();
            Settle(window);
            if (name == "setup-options")
            {
                window.GoTo(MatSetupStepKind.Options);
                Settle(window);
            }

            Save(window, folder, file, report);
            window.Close();
            Settle(window);
        }
    }

    /// <summary>Lets the dispatcher, the layout and the render timer run.</summary>
    internal static void Settle(TopLevel topLevel, bool waitLonger = false)
    {
        for (var round = 0; round < (waitLonger ? 30 : 8); round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(waitLonger ? 30 : 15);
        }

        Dispatcher.UIThread.RunJobs();
        topLevel.UpdateLayout();
    }

    /// <summary>The tests' look at each picture before it is saved (LanguageTests: the texts of every window and dialog in English).</summary>
    internal static Action<TopLevel, string>? InspectForTests { get; set; }

    private static void Save(TopLevel topLevel, string folder, string name, SnapshotReport report)
    {
        InspectForTests?.Invoke(topLevel, name);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = topLevel.CaptureRenderedFrame() ?? throw new InvalidOperationException($"{name}: no frame was rendered");
        frame.Save(Path.Combine(folder, name));
        report.Written.Add(name);
    }

    /// <summary>The spelling check of the pictures: German and English, every word known but the typing error of the spelling scene.</summary>
    public static Core.Spelling.MemorySpellingProvider SnapshotSpelling { get; } = new(
        new Core.Spelling.MemorySpellChecker("de-DE", unknown: new Dictionary<string, string[]> { ["Versandkostn"] = ["Versandkosten", "Versandkostens", "Versandkasten"] }),
        new Core.Spelling.MemorySpellChecker("en-US"));

    /// <summary>Pins version and computer, a typical documents folder and a sample "Zuletzt verwendet"; keeps the policies out.</summary>
    private static IDisposable Isolate(OfficeApplication app)
    {
        var extension = app.Definition.SaveType.Extension;
        AppInfo.Pin(Version, Channel, buildNumber: 0, MachineName);
        AccessPolicy.UsePolicyReaderForTests(_ => false);
        PrintService.System = new Core.Platform.SamplePrinterSystem(); // no printer of this machine in a picture
        var cloud = SampleCloud.WithSampleDrive();
        CloudService.HandlerForTests = () => cloud; // a cloud in memory: no account, no network in a picture
        TokenStore.UseMemoryForTests(true);
        var missing = Path.Combine(Documents, "Archiv", "Entwurf alt" + extension);
        FileSystemProbe.UseForSnapshots(path => path != missing, folder => folder.StartsWith(Documents, StringComparison.OrdinalIgnoreCase), Documents);
        UserIdentity.UseForSnapshots("Anna Berger");
        // the setting Sprache is the one the pictures are drawn in (the row shows it chosen, without "Jetzt neu starten")
        SettingsService.Update(settings => settings with { Language = MatLanguage.Setting });
        Core.Spelling.SpellingService.UseForTests(SnapshotSpelling); // the same words underlined on every machine
        var now = DateTimeOffset.Now;
        RecentDocuments.Add(missing, now.AddDays(-40));
        RecentDocuments.Add(Path.Combine(Documents, "Rechnungen", "Mahnung Kunde 0815" + extension), now.AddDays(-9));
        RecentDocuments.Add(Path.Combine(Documents, "Vereinsfest Einladung" + extension), now.AddDays(-2));
        RecentDocuments.Add(Path.Combine(Documents, "Angebot Müller GmbH" + extension), now.AddDays(-1).AddHours(-3));
        RecentDocuments.Add(Path.Combine(Documents, app.SampleDocumentName + extension), now.AddMinutes(-12));
        RecentDocuments.Pin(Path.Combine(Documents, "Vereinsfest Einladung" + extension), pinned: true);
        if (app.Definition.HasCloud)
        {
            var workingCopy = Path.Combine(@"C:UsersAnnaAppDataLocal", app.Definition.Name, "drive", "4f1c2a9b0d3e7f61", "103", "Quartalsbericht" + extension);
            RecentDocuments.AddDrive(workingCopy, new DriveOrigin { ServerUrl = SampleCloud.ServerUrl, UserName = SampleCloud.UserName, ItemId = 103, Name = "Quartalsbericht" + extension, Location = "/" }, now.AddHours(-5));
        }
        app.KeepsRunningWithoutWindows = true;
        return new Restore(() =>
        {
            app.KeepsRunningWithoutWindows = false;
            FileSystemProbe.UseForSnapshots(null, null, null);
            UserIdentity.UseForSnapshots(null);
            Core.Spelling.SpellingService.UseForTests(null);
            AccessPolicy.UsePolicyReaderForTests(null);
            PrintService.System = null!;
            TokenStore.UseMemoryForTests(false);
            CloudService.ResetForTests();
            AppInfo.Pin(null);
        });
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}

/// <summary>What a snapshot wrote (file names) and what it left out, with the reason.</summary>
public sealed class SnapshotReport
{
    public List<string> Written { get; } = [];

    public List<(string File, string Reason)> Skipped { get; } = [];
}
