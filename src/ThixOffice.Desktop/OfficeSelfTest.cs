using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using Avalonia.Threading;
using ThixOffice.Core.Business;
using ThixOffice.Core.Formats.OfficeCrypto;
using ThixOffice.Core.Infrastructure;
using ThixOffice.Core.Models;
using ThixOffice.Desktop.Shell;

namespace ThixOffice.Desktop;

/// <summary>
/// "&lt;App&gt;.exe --self-test &lt;report file&gt;": the published program checks itself – everything trimming or single-file
/// packaging could break silently: the JSON of the settings, of "Zuletzt verwendet" and of the update manifest, saving and
/// opening a document (atomic save, recovery file), the protection of secrets (DPAPI), the embedded document icon, Windows
/// shortcuts (COM), the MatCloud contract, and the document window with every backstage page and the setup window. It runs
/// in a fresh temporary data folder (OfficeProgram sets it), never touches the user's documents, writes a report and ends
/// with exit code 0 (all passed) or 1. CI runs it on every Windows build.
/// </summary>
public static class OfficeSelfTest
{
    public const string Argument = "--self-test";

    public static async Task<int> RunAsync(OfficeApplication app, string reportPath)
    {
        // the checks look for German texts, whatever the system speaks
        OfficeApplication.ApplyLanguage(MatDesktop.MatLanguage.German);
        app.KeepsRunningWithoutWindows = true;
        var definition = app.Definition;
        var report = new StringBuilder($"{definition.Name} {AppInfo.Version} self test, data folder {AppPaths.DataDirectory}{Environment.NewLine}");
        var failures = 0;

        async Task Check(string name, Func<Task<string>> check)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var note = await check();
                report.AppendLine($"ok    {name} ({watch.ElapsedMilliseconds} ms){(note.Length > 0 ? " – " + note : "")}");
            }
            catch (Exception exception)
            {
                failures++;
                report.AppendLine($"FAIL  {name}: {exception}");
            }
        }

        await Check("settings (JSON)", () =>
        {
            SettingsService.Update(settings => settings with { Theme = ThemeChoice.Dark, KeepBackupCopy = true, RecentListSize = 10 });
            SettingsService.ResetCache();
            var read = SettingsService.Get();
            Ensure(read is { Theme: ThemeChoice.Dark, KeepBackupCopy: true, RecentListSize: 10 }, "settings did not survive a save");
            SettingsService.Update(_ => new AppSettings());
            return Task.FromResult("");
        });

        var folder = Path.Combine(AppPaths.DataDirectory, "Dokumente");
        Directory.CreateDirectory(folder);
        if (!definition.IsWorkspace)
        {
            await CheckDocumentsAsync();
        }

        if (!definition.IsWorkspace && definition.SaveType.CanEncrypt)
        {
            await CheckPasswordAsync();
        }

        async Task CheckPasswordAsync() => await Check("password protection (encrypt, refuse, open with the password)", () =>
        {
            const string password = "Selbsttest-Kennwort 2026";
            var document = app.CreateDocument(DocumentService.NextUntitledName());
            document.SetPassword(password);
            var path = DocumentService.SaveAs(document, Path.Combine(folder, "Geschützt"));
            using (var file = File.OpenRead(path))
            {
                Ensure(OfficeEncryption.Detect(file) == EncryptedFileKind.OfficeAgile, "the file was not written encrypted");
                var package = OfficeEncryption.Decrypt(file, password);
                Ensure(package.Length > 4 && package[0] == (byte)'P' && package[1] == (byte)'K', "the encrypted package is no ZIP");
            }

            Ensure(Refuses<PasswordRequiredException>(() => DocumentService.Open(path, app.CreateDocument)), "opened without the password");
            Ensure(Refuses<WrongPasswordException>(() => DocumentService.Open(path, app.CreateDocument, "falsch")), "opened with a wrong password");
            var reopened = DocumentService.Open(path, app.CreateDocument, password);
            Ensure(reopened.HasPassword && reopened.FilePath == path && !reopened.IsDirty, "the protected document did not open with its password");
            return Task.FromResult(Path.GetExtension(path));

            static bool Refuses<TException>(Action open)
                where TException : Exception
            {
                try
                {
                    open();
                    return false;
                }
                catch (TException)
                {
                    return true;
                }
            }
        });

        async Task CheckDocumentsAsync() => await Check("documents (atomic save, open, recent list, recovery)", () =>
        {
            var document = app.CreateDocument(DocumentService.NextUntitledName());
            var path = DocumentService.SaveAs(document, Path.Combine(folder, "Selbsttest"));
            var reopened = DocumentService.Open(path, app.CreateDocument);
            Ensure(reopened.FilePath == path && !reopened.IsDirty, "the saved document did not open again");
            DocumentService.SaveAs(reopened, path);
            RecentDocuments.ResetCache();
            Ensure(RecentDocuments.List().Any(item => item.Document.Path == path && item.Exists), "recent list not written or read");
            DocumentFiles.WriteRecovery(new RecoveryInfo(Guid.NewGuid(), "Selbsttest", null, definition.SaveType.Extension, DateTimeOffset.Now), stream => stream.WriteByte(42));
            Ensure(DocumentService.RecoveredDocuments().Count == 1, "recovery file not written or read");
            foreach (var info in DocumentService.RecoveredDocuments())
            {
                DocumentService.DiscardRecovery(info);
            }

            return Task.FromResult(Path.GetExtension(path));
        });

        await Check("update manifest (JSON)", async () =>
        {
            var package = $$"""{"file":"{{definition.SetupFileName}}","sha256":"AB"}""";
            var json = $$"""{"version":"0.1.9-20261118","channel":"release","buildNumber":9,"setup":"{{definition.SetupFileName}}","sha256":"AB","publishedAt":"2026-11-18T12:00:00Z","installer":{"desktopShortcut":{"default":false},"fileTypes":[]},"packages":{"win-x64":{{package}} } }""";
            var manifest = await new StringContent(json, Encoding.UTF8, "application/json").ReadFromJsonAsync<UpdateManifest>();
            Ensure(manifest is { BuildNumber: 9 } && UpdateService.PackageFor(manifest, "win-x64")?.File == definition.SetupFileName, "manifest not read");
            return UpdateService.ManifestFileName;
        });

        await Check("install options (installer.json, arguments)", () =>
        {
            var config = InstallerOptions.Config;
            Ensure(config is { DesktopShortcut: not null, AutomaticUpdates: not null }, "installer.json not read");
            Ensure(config.FileTypes.Count > 0 && config.FileTypes.All(type => definition.SupportedTypeOf("x" + type.Extension) is not null),
                "installer.json offers a type the app does not open");
            var first = config.FileTypes[0].Extension;
            var request = InstallerOptions.Parse([InstallerOptions.QuietArgument, "--desktop-shortcut=yes", "--automatic-updates=no", $"--file-types={first}", InstallerOptions.StartArgument]);
            Ensure(request is { Action: SetupAction.Install, Start: true, Choices: { DesktopShortcut: true, AutomaticUpdates: false } } && request.Choices.FileTypes?.SequenceEqual([first]) == true,
                "arguments not read");
            var refused = false;
            try
            {
                InstallerOptions.Parse([InstallerOptions.QuietArgument, "--desktop-shortcut=vielleicht"]);
            }
            catch (BusinessException)
            {
                refused = true;
            }

            Ensure(refused, "a wrong value was taken");
            return Task.FromResult(string.Join(", ", config.FileTypes.Select(type => type.Extension)));
        });

        await Check("tray icon (in colour, for the menu bar of macOS)", () =>
        {
            using var mark = app.TrayMark(template: true);
            Ensure(mark.PixelSize == new Avalonia.PixelSize(44, 44) && app.TrayMark(template: false) == app.Logo, "a mark of the tray icon is wrong");
            return Task.FromResult("");
        });

        await Check("cloud contract (JSON)", () =>
        {
            const string json = """{"items":[{"collection":"documents","key":"k1","data":"{}","updatedAt":"2026-11-18T12:00:00Z","revision":3}],"latest":3,"hasMore":false}""";
            var changes = System.Text.Json.JsonSerializer.Deserialize<MatCloud.Contract.SyncChangeSet>(json, MatCloud.Contract.CloudContract.Json);
            Ensure(changes is { Latest: 3, Items.Count: 1 }, "change set not read");
            return Task.FromResult("");
        });

        if (OperatingSystem.IsWindows())
        {
            await Check("token protection (DPAPI), shortcut (COM), document icon", () =>
            {
                Ensure(TokenStore.Read("self-test", TokenStore.Save("self-test", "token-123")) == "token-123", "the token was not protected and read back");
                var link = Path.Combine(AppPaths.DataDirectory, $"{definition.Name}.lnk");
                Core.Platform.Windows.ShellLink.Write(link, app.ExecutablePath, AppPaths.DataDirectory, "Selbsttest", app.ExecutablePath);
                Ensure(File.Exists(link) && new FileInfo(link).Length > 0, "no .lnk written");
                using var icon = app.GetType().Assembly.GetManifestResourceStream($"{definition.Id}-document.ico");
                Ensure(icon is { Length: > 0 }, "the document icon is not embedded");
                return Task.FromResult("");
            });
        }

        await Check(definition.IsWorkspace ? "main window, backstage, search" : "document window, backstage, search", async () =>
        {
            var window = app.NewDocumentWindow();
            await Settle();
            var searched = definition.IsWorkspace ? Core.Commands.CommonCommandIds.Settings : Core.Commands.CommonCommandIds.Save;
            Ensure(window.Commands.Search(definition.IsWorkspace ? "einstellungen" : "speichern").Any(command => command.Id == searched), "the command search does not find its command");
            string[] pages = definition.IsWorkspace
                ? [.. window.Backstage.PageIds, OfficeWindow.SettingsPageId, OfficeWindow.AboutPageId]
                : [OfficeWindow.NewPageId, OfficeWindow.OpenPageId, OfficeWindow.SaveAsPageId, OfficeWindow.SettingsPageId, OfficeWindow.AboutPageId];
            foreach (var page in pages.Distinct())
            {
                window.Backstage.Open(page);
                await Settle();
                Ensure(window.Backstage.CurrentPageId == page && window.Backstage.CurrentPage is not null, $"backstage page {page} not shown");
            }

            foreach (var tab in definition.IsWorkspace ? [Pages.SettingsPage.UpdatesTab, Pages.SettingsPage.AdvancedTab] : new[] { Pages.SettingsPage.SaveTab, Pages.SettingsPage.UpdatesTab, Pages.SettingsPage.AdvancedTab })
            {
                window.ShowSettings(tab);
                await Settle();
            }

            window.Backstage.Close();
            if (OperatingSystem.IsWindows())
            {
                var setup = OfficeSetup.Create(app, isUninstall: false, isUpdate: false, null, InstallService.ProgramFolder, _ => Task.CompletedTask);
                setup.Show();
                await Settle();
                setup.Close();
            }

            ProblemReports.WriteHang(TimeSpan.FromSeconds(9), withDump: false);
            Dialogs.ProblemReportDialog.ShowUnseen()?.Close();
            window.Close();
            await Settle();
            return "";
        });

        if (definition.HasCloud && !definition.IsWorkspace)
        {
            await Check("MatCloud and MatDrive (a cloud in memory)", () => CheckCloudAsync(app, folder));
        }

        foreach (var (name, check) in app.SelfTestChecks())
        {
            await Check(name, check);
        }

        report.AppendLine(failures == 0 ? "PASSED" : $"FAILED ({failures})");
        await File.WriteAllTextAsync(reportPath, report.ToString(), Encoding.UTF8);

        // The temporary data folder goes again (unless the report was written into it).
        if (!Path.GetFullPath(reportPath).StartsWith(Path.GetFullPath(AppPaths.DataDirectory), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.Delete(AppPaths.DataDirectory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// Signs in at a MatCloud in memory (the JSON of the contract, the token protected for real), saves the app's sample document into
    /// MatDrive, opens it again in a window, saves a new version with If-Match, meets a version saved in between and overwrites it,
    /// saves while offline (kept in the working copy) and uploads it afterwards, signs out.
    /// </summary>
    private static async Task<string> CheckCloudAsync(OfficeApplication app, string folder)
    {
        var cloud = Core.Platform.SampleCloud.WithSampleDrive();
        Core.Business.CloudService.HandlerForTests = () => cloud;
        try
        {
            await CloudService.ConnectAsync(Core.Platform.SampleCloud.ServerUrl, Core.Platform.SampleCloud.UserName, Core.Platform.SampleCloud.Password, "SELBSTTEST");
            Ensure(CloudService.IsConnected && await CloudService.RefreshAccountAsync() is { UserName: Core.Platform.SampleCloud.UserName }, "not signed in");
            var listing = await DriveService.ListAsync(null);
            Ensure(listing.Items.Count > 0, "the Drive lists nothing");

            var document = app.CreateSampleDocument(Path.Combine(folder, "Selbsttest-Drive" + app.Definition.SaveType.Extension));
            var saved = await DriveService.SaveAsAsync(document, listing.Items.First(item => item.Kind == MatCloud.Contract.Drive.DriveItemKind.Folder).Id, "Selbsttest");
            Ensure(saved.IsUploaded && document.Drive is not null, $"save as into MatDrive: {saved.Message}");
            var itemId = document.Drive!.ItemId;
            var workingCopy = await File.ReadAllBytesAsync(document.FilePath!);
            Ensure(cloud.ContentOf(itemId).SequenceEqual(workingCopy), "the Drive has other bytes than the working copy");

            var window = await app.OpenFromDriveAsync(itemId);
            Ensure(window is { Document.IsInDrive: true, Document.IsDirty: false }, "the MatDrive document did not open in a window");
            await Settle();
            var opened = window!.Document;
            Ensure((await DriveService.SaveAsync(opened)).IsUploaded, "saving a new version failed");

            cloud.SaveElsewhere(itemId, cloud.ContentOf(itemId));
            var conflict = await DriveService.SaveAsync(opened);
            Ensure(conflict.Outcome == DriveSaveOutcome.ChangedMeanwhile, "a version saved in between was not noticed");
            Ensure((await DriveService.OverwriteAsync(opened, conflict.Current)).IsUploaded, "overwrite failed");

            cloud.IsOffline = true;
            Ensure((await DriveService.SaveAsync(opened)).Outcome == DriveSaveOutcome.NotUploaded && DriveService.PendingUploads().Count == 1, "offline save not kept");
            cloud.IsOffline = false;
            Ensure((await DriveService.UploadAsync(opened)).IsUploaded && DriveService.PendingUploads().Count == 0, "the waiting upload did not go up");
            window.Close();
            await Settle();
            return $"{listing.Total} items, {cloud.Requests.Count} requests";
        }
        finally
        {
            await CloudService.DisconnectAsync();
            CloudService.HandlerForTests = null;
        }
    }

    private static void Ensure(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>Lets the dispatcher and the layout run (the real platform, a real window).</summary>
    private static async Task Settle()
    {
        for (var round = 0; round < 5; round++)
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            await Task.Delay(40);
        }
    }
}
