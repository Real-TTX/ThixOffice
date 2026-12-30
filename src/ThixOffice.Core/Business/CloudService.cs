using System.Net;
using System.Text.Json;
using MatCloud.Contract;
using ThixOffice.Core.Infrastructure;
using ThixOffice.Core.Models;

namespace ThixOffice.Core.Business;

/// <summary>What the connection to MatCloud is right now.</summary>
public enum CloudState
{
    /// <summary>Not signed in.</summary>
    Off,

    /// <summary>An administrator switched the cloud off for this app (policy DisableCloud).</summary>
    Disabled,

    /// <summary>A sign-in is running.</summary>
    Connecting,

    /// <summary>Signed in, the cloud answered last time.</summary>
    Online,

    /// <summary>Signed in, but the cloud could not be reached last time (documents wait in their working copies).</summary>
    Offline,

    /// <summary>The cloud ended the sign-in (the device was removed, 401): sign in again.</summary>
    SignedOut,

    /// <summary>The administration of the cloud switched the app or MatDrive off (403).</summary>
    Forbidden,
}

/// <summary>The state of the connection and its words for people (the Cloud tab, the title bar).</summary>
public sealed record CloudStatus(CloudState State, string Message);

/// <summary>
/// The connection of an office app to MatCloud, the same for every app of the suite: the app signs in as its
/// <see cref="OfficeAppDefinition.CloudAppId"/> (ThixWrite = <c>write</c>) and reaches the Drive of its account through
/// <see cref="DriveService"/>. Signing in – in the browser with a code (first), with user name and password (second), or with the
/// sign-in MatLauncher left when it installed the app (redeemed silently at the start) – and out, the account, the state.
/// A device the cloud removed (401) is signed out here too; an app or Drive the administration switched off (403) is shown as
/// such. The device token is kept protected (<see cref="TokenStore"/>, one entry per app); a password is used once and never
/// stored. Nothing here logs a token or a password. Every entry checks the policy DisableCloud first.
/// </summary>
public static class CloudService
{
    /// <summary>The cloud a sign-in starts with while none was used yet; a MatCloud of one's own is typed over it.</summary>
    public const string DefaultServerUrl = "https://matcloud.info";

    private static string NotConnected => T("Nicht angemeldet", "Not signed in");

    private static CloudStatus? _status;

    /// <summary>Raised when <see cref="Status"/> changes (any thread).</summary>
    public static event EventHandler<CloudStatus>? StatusChanged;

    /// <summary>The state of the connection; at the start Online when signed in (the first call tells).</summary>
    public static CloudStatus Status => _status ??= InitialStatus();

    /// <summary>The app has a cloud and no policy switches it off: the places, the Cloud tab and the sign-in are offered.</summary>
    public static bool IsAvailable => AppInfo.Definition.HasCloud && !AccessPolicy.IsCloudDisabled;

    /// <summary>True when this app is signed in at MatCloud.</summary>
    public static bool IsConnected => AppInfo.Definition.HasCloud && Settings.IsConnected;

    /// <summary>
    /// True when the app works on the data of an account: signed in, or the cloud ended the sign-in and the person has not signed out yet
    /// (<see cref="CloudSettings.IsSignedOutByCloud"/>; the state is <see cref="CloudState.SignedOut"/> even after a restart).
    /// </summary>
    public static bool HasAccount => AppInfo.Definition.HasCloud && !AccessPolicy.IsCloudDisabled && Settings.HasAccount;

    /// <summary>The sign-in as it is stored (address, account, device).</summary>
    public static CloudSettings Settings => SettingsService.Get().Cloud;

    /// <summary>How the app introduces itself to the cloud: "ThixWrite/0.1.42-20261119 (Windows)".</summary>
    public static string UserAgent => $"{AppInfo.ProductName}/{AppInfo.Version} ({AppInfo.PlatformName})";

    /// <summary>Tests (and the self test, the snapshots) talk to a cloud in memory.</summary>
    internal static Func<HttpMessageHandler>? HandlerForTests { get; set; }

    /// <summary>True when this app is signed in at <paramref name="serverUrl"/> as <paramref name="userName"/> (a recent MatDrive document can open).</summary>
    public static bool IsSignedInTo(string serverUrl, string userName)
    {
        if (!AppInfo.IsInitialized || !IsConnected)
        {
            return false;
        }

        var cloud = Settings;
        return string.Equals(cloud.ServerUrl, serverUrl, StringComparison.OrdinalIgnoreCase) && string.Equals(cloud.UserName, userName, StringComparison.OrdinalIgnoreCase);
    }

    // ===== Signing in and out =====

    /// <summary>
    /// The sign-in in the browser (every account, also one of MatIdentity): the cloud gives a code, the UI shows it
    /// (<paramref name="onCode"/>) and opens the page (<paramref name="openAddress"/>); the app waits until the person confirms it
    /// there. False when it was cancelled.
    /// </summary>
    public static async Task<bool> ConnectInBrowserAsync(string serverUrl, string deviceName, Action<DeviceLinkStart> onCode, Action<string> openAddress,
        CancellationToken cancellationToken = default)
    {
        var app = EnsureAllowed();
        var url = NormalizeServerUrl(serverUrl);
        var device = CheckDeviceName(deviceName);
        SetStatus(new CloudStatus(CloudState.Connecting, T("Warte auf die Bestätigung im Browser …", "Waiting for the confirmation in the browser …")));
        DeviceLoginResponse login;
        try
        {
            using var client = CreateClient(url, null);
            var start = await client.StartLinkAsync(new DeviceLinkRequest(device, AppInfo.PlatformName, AppInfo.Version, app), cancellationToken);
            onCode(start);
            openAddress(start.VerificationUrl);
            login = await client.WaitForLinkAsync(start, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetStatus(InitialStatus());
            return false;
        }
        catch (Exception exception) when (IsCloudFailure(exception, cancellationToken))
        {
            SetStatus(InitialStatus());
            throw ExplainSignIn(exception, url);
        }

        await DisconnectIfConnectedAsync();
        SignedIn(url, login);
        return true;
    }

    /// <summary>Signs in with the user name and password of a local account of the cloud (the password is used once).</summary>
    public static async Task ConnectAsync(string serverUrl, string userName, string password, string deviceName, CancellationToken cancellationToken = default)
    {
        var app = EnsureAllowed();
        var url = NormalizeServerUrl(serverUrl);
        var device = CheckDeviceName(deviceName);
        if (string.IsNullOrWhiteSpace(userName))
        {
            throw new BusinessException(T("Bitte geben Sie Ihren Benutzernamen an.", "Please enter your user name."), nameof(CloudSettings.UserName));
        }

        if (string.IsNullOrEmpty(password))
        {
            throw new BusinessException(T("Bitte geben Sie Ihr Passwort an.", "Please enter your password."), "Password");
        }

        SetStatus(new CloudStatus(CloudState.Connecting, T("Verbinde …", "Connecting …")));
        DeviceLoginResponse login;
        try
        {
            using var client = CreateClient(url, null);
            login = await client.LoginAsync(new DeviceLoginRequest(userName.Trim(), password, device, AppInfo.PlatformName, AppInfo.Version, app), cancellationToken);
        }
        catch (Exception exception) when (IsCloudFailure(exception, cancellationToken))
        {
            SetStatus(InitialStatus());
            throw exception is CloudException { IsUnauthorized: true }
                ? new BusinessException(T("Benutzername oder Passwort stimmen nicht.", "The user name or password is incorrect."), "Password")
                : ExplainSignIn(exception, url);
        }
        catch (OperationCanceledException)
        {
            SetStatus(InitialStatus());
            throw;
        }

        await DisconnectIfConnectedAsync();
        SignedIn(url, login);
    }

    /// <summary>
    /// At the start: the sign-in MatLauncher left when it installed the app (<see cref="CloudHandoff"/>). While the app is not signed
    /// in, it fetches its own token with it – no browser. The hand-over is removed when it was used or had expired, and kept when
    /// the cloud did not answer (the next start tries again). Returns the account it signed in with, or null. Never throws.
    /// </summary>
    public static async Task<string?> ConnectFromLauncherAsync(CancellationToken cancellationToken = default)
    {
        if (AppInfo.Definition.CloudAppId is not { } app)
        {
            return null;
        }

        if (IsConnected || AccessPolicy.IsCloudDisabled)
        {
            CloudHandoff.Remove(app);
            return null;
        }

        if (CloudHandoff.Find(app) is not { } handoff)
        {
            return null;
        }

        string url;
        DeviceLoginResponse? login;
        try
        {
            url = NormalizeServerUrl(handoff.ServerUrl);
            using var client = CreateClient(url, null);
            login = await client.RedeemHandoffAsync(handoff, cancellationToken);
        }
        catch (BusinessException)
        {
            CloudHandoff.Remove(app);
            return null;
        }
        catch (Exception exception) when (exception is CloudException or HttpRequestException or TaskCanceledException or JsonException)
        {
            Log.Warning($"The sign-in of MatLauncher could not be fetched ({exception.GetType().Name}); trying again at the next start");
            return null;
        }

        CloudHandoff.Remove(app);
        if (login is null || IsConnected)
        {
            Log.Info("The sign-in of MatLauncher was used or had expired");
            return null;
        }

        SignedIn(url, login);
        Log.Info("Connected with the sign-in of MatLauncher");
        return login.Account.DisplayName.Length > 0 ? login.Account.DisplayName : login.Account.UserName;
    }

    /// <summary>Signs this app out (the cloud forgets the device); the documents and their working copies stay on this computer.</summary>
    public static async Task DisconnectAsync()
    {
        var cloud = Settings;
        if (cloud.IsConnected && await Task.Run(() => ReadToken(cloud)) is { } token)
        {
            try
            {
                using var client = CreateClient(cloud.ServerUrl, token);
                await client.LogoutAsync(CancellationToken.None);
            }
            catch (Exception exception) when (IsCloudFailure(exception, CancellationToken.None))
            {
                Log.Warning($"Logout at the cloud failed ({exception.GetType().Name}); signing out locally");
            }
        }

        Forget(cloud);
        SetStatus(InitialStatus());
    }

    /// <summary>The account as the cloud knows it now (and the state: Online, Offline, SignedOut, Forbidden). Null when it cannot be asked.</summary>
    public static async Task<AccountInfo?> RefreshAccountAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected || AccessPolicy.IsCloudDisabled)
        {
            return null;
        }

        try
        {
            using var client = await CreateClientAsync(cancellationToken);
            var account = await client.GetAccountAsync(cancellationToken);
            ReportOnline();
            if (account.DisplayName != Settings.DisplayName || account.DeviceName != Settings.DeviceName)
            {
                SettingsService.UpdateCloud(current => current with { DisplayName = account.DisplayName, DeviceName = account.DeviceName });
            }

            return account;
        }
        catch (Exception exception) when (IsCloudFailure(exception, cancellationToken))
        {
            _ = Explain(exception);
            return null;
        }
    }

    /// <summary>The address as it is stored: http(s), "https://" added when missing, no trailing slash.</summary>
    public static string NormalizeServerUrl(string? serverUrl)
    {
        if (string.IsNullOrWhiteSpace(serverUrl))
        {
            throw new BusinessException(T("Bitte geben Sie die Adresse der MatCloud an.", "Please enter the address of MatCloud."), nameof(CloudSettings.ServerUrl));
        }

        try
        {
            return MatCloudClient.NormalizeServerUrl(serverUrl);
        }
        catch (UriFormatException)
        {
            throw new BusinessException(T("Das ist keine gültige Adresse (z. B. https://matcloud.info).", "That is not a valid address (e.g. https://matcloud.info)."), nameof(CloudSettings.ServerUrl));
        }
    }

    // ===== For DriveService =====

    /// <summary>A client with the device token; refused (policy, not signed in) as a <see cref="BusinessException"/>.</summary>
    internal static MatCloudClient CreateClient()
    {
        EnsureAllowed();
        var cloud = Settings;
        var token = ReadToken(cloud);
        if (token is null && cloud.IsConnected && TokenStore.IsLocked(AccountKey(cloud)))
        {
            SetStatus(new CloudStatus(CloudState.Offline, T("Schlüsselbund gesperrt – zum Entsperren die App neu starten", "Keyring locked – restart the app to unlock it")));
            throw new BusinessException(F("Der Schlüsselbund ist gesperrt. Starten Sie {0} neu und geben Sie sein Kennwort ein.", "The keyring is locked. Restart {0} and enter its password.", AppInfo.ProductName));
        }

        if (token is null)
        {
            throw new BusinessException(F("{0} ist nicht bei MatCloud angemeldet. Bitte melden Sie sich an (Datei › Einstellungen › Cloud).", "{0} is not signed in to MatCloud. Please sign in (File › Settings › Cloud).", AppInfo.ProductName));
        }

        return CreateClient(cloud.ServerUrl, token);
    }

    /// <summary>The same for the thread of the window, and until <paramref name="cancellationToken"/>: on Linux the desktop may ask for the password of its keyring meanwhile.</summary>
    internal static Task<MatCloudClient> CreateClientAsync(CancellationToken cancellationToken) => Task.Run(CreateClient, cancellationToken).WaitAsync(cancellationToken);

    /// <summary>The cloud answered: the state is Online again.</summary>
    internal static void ReportOnline()
    {
        if (Status.State != CloudState.Online && IsConnected)
        {
            SetStatus(new CloudStatus(CloudState.Online, OnlineText()));
        }
    }

    /// <summary>
    /// A failure of the cloud in the words of the person, and what it means for the state: 401 signs out, 403 is "switched off by
    /// the administration", no answer is Offline. 404, 409, 413, 507 and a bad value keep the state.
    /// </summary>
    internal static BusinessException Explain(Exception exception)
    {
        switch (exception)
        {
            case BusinessException business:
                return business;
            case CloudException { IsUnauthorized: true }:
                SignedOutByCloud();
                return new BusinessException(T("Die MatCloud hat die Anmeldung beendet (das Gerät wurde dort entfernt). Bitte melden Sie sich erneut an.", "MatCloud ended the sign-in (the device was removed there). Please sign in again."));
            case CloudException { IsForbidden: true }:
                var forbidden = AppInfo.Definition.IsWorkspace
                    ? F("{0} ist von der Verwaltung der MatCloud abgeschaltet.", "{0} was turned off by the administration of MatCloud.", AppInfo.ProductName)
                    : F("MatDrive ist für {0} von der Verwaltung der MatCloud abgeschaltet.", "MatDrive was turned off for {0} by the administration of MatCloud.", AppInfo.ProductName);
                SetStatus(new CloudStatus(CloudState.Forbidden, forbidden));
                return new BusinessException(forbidden);
            case CloudException { StatusCode: HttpStatusCode.NotFound }:
                ReportOnline();
                return new BusinessException(T("Diese Datei oder diesen Ordner gibt es in MatDrive nicht mehr (gelöscht oder im Papierkorb).", "This file or folder no longer exists in MatDrive (deleted or in the trash)."));
            case CloudException { StatusCode: HttpStatusCode.RequestEntityTooLarge }:
                ReportOnline();
                return new BusinessException(T("Die Datei ist zu groß für MatDrive.", "The file is too large for MatDrive."));
            case CloudException { StatusCode: HttpStatusCode.InsufficientStorage }:
                ReportOnline();
                return new BusinessException(T("Ihr Speicherplatz in MatDrive ist voll. Leeren Sie den Papierkorb oder löschen Sie Dateien, die Sie nicht mehr brauchen.", "Your storage in MatDrive is full. Empty the trash or delete files you no longer need."));
            case CloudException { StatusCode: HttpStatusCode.BadRequest } cloud:
                ReportOnline();
                return new BusinessException(cloud.Message, cloud.Field?.ToLowerInvariant() == "name" ? "FileName" : cloud.Field);
            case CloudException { StatusCode: HttpStatusCode.TooManyRequests } cloud:
                return new BusinessException(cloud.Message);
            case CloudException { StatusCode: >= HttpStatusCode.InternalServerError }:
                SetOffline();
                return new BusinessException(T("Die MatCloud hat einen Fehler gemeldet. Bitte versuchen Sie es später noch einmal.", "MatCloud reported an error. Please try again later."));
            case CloudException cloud:
                return new BusinessException(cloud.Message, cloud.Field);
            default:
                SetOffline();
                return new BusinessException(T("Die MatCloud ist nicht erreichbar. Prüfen Sie die Internetverbindung und versuchen Sie es noch einmal.", "MatCloud can’t be reached. Check the internet connection and try again."));
        }
    }

    /// <summary>The cloud answered with an error, could not be reached or took too long (and nobody cancelled on purpose).</summary>
    internal static bool IsCloudFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is CloudException or HttpRequestException or JsonException or UriFormatException or IOException
        || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    /// <summary>The failure leaves a save waiting (no network, a server error, signed out, switched off) rather than refusing it for good.</summary>
    internal static bool IsTransient(Exception exception) =>
        exception is HttpRequestException or IOException or OperationCanceledException or JsonException
        || exception is CloudException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or (>= HttpStatusCode.InternalServerError and not HttpStatusCode.InsufficientStorage) };

    /// <summary>Snapshots show a state; null forgets it.</summary>
    internal static void ShowStatusForSnapshot(CloudStatus? status) => SetStatus(status ?? InitialStatus());

    /// <summary>Tests start without a remembered state.</summary>
    internal static void ResetForTests()
    {
        _status = null;
        HandlerForTests = null;
    }

    // ===== Helpers =====

    private static string EnsureAllowed()
    {
        var app = AppInfo.Definition.CloudAppId ?? throw new BusinessException(F("{0} verbindet sich nicht mit der MatCloud.", "{0} doesn’t connect to MatCloud.", AppInfo.ProductName));
        AccessPolicy.EnsureCloudAllowed();
        return app;
    }

    private static CloudStatus InitialStatus()
    {
        if (!AppInfo.Definition.HasCloud || AccessPolicy.IsCloudDisabled)
        {
            return new CloudStatus(CloudState.Disabled, T("Durch Richtlinie deaktiviert", "Turned off by policy"));
        }

        if (Settings.IsConnected)
        {
            return new CloudStatus(CloudState.Online, OnlineText());
        }

        return Settings.HasAccount ? SignedOutStatus : new CloudStatus(CloudState.Off, NotConnected);
    }

    private static string OnlineText() => F("Angemeldet als {0}", "Signed in as {0}", Settings.AccountText);

    private static void SetOffline()
    {
        if (IsConnected)
        {
            SetStatus(new CloudStatus(CloudState.Offline, T("Offline – die MatCloud ist nicht erreichbar", "Offline – MatCloud can’t be reached")));
        }
    }

    private static void SignedIn(string url, DeviceLoginResponse login)
    {
        var cloud = new CloudSettings
        {
            ServerUrl = url,
            UserName = login.Account.UserName,
            DisplayName = login.Account.DisplayName,
            DeviceName = login.Account.DeviceName,
            DeviceId = login.DeviceId,
        };
        var protectedToken = TokenStore.Save(AccountKey(cloud), login.Token);
        SettingsService.UpdateCloud(_ => cloud with { ProtectedToken = protectedToken });
        Log.Info($"Connected to MatCloud as device {login.DeviceId}");
        SetStatus(new CloudStatus(CloudState.Online, OnlineText()));
    }

    private static void SignedOutByCloud()
    {
        var cloud = Settings;
        if (!cloud.IsConnected)
        {
            return;
        }

        Log.Warning("MatCloud ended the sign-in (401)");
        Forget(cloud, signedOutByCloud: true);
        SetStatus(SignedOutStatus);
    }

    private static CloudStatus SignedOutStatus => new(CloudState.SignedOut, T("Abgemeldet – die MatCloud hat die Anmeldung beendet. Bitte melden Sie sich erneut an.", "Signed out – MatCloud ended the sign-in. Please sign in again."));

    private static async Task DisconnectIfConnectedAsync()
    {
        if (IsConnected)
        {
            await DisconnectAsync();
        }
    }

    private static string CheckDeviceName(string? deviceName)
    {
        var name = string.IsNullOrWhiteSpace(deviceName) ? AppInfo.MachineName : deviceName.Trim();
        if (name.Length > CloudContract.MaxDeviceNameLength)
        {
            throw new BusinessException(F("Der Gerätename ist zu lang (höchstens {0} Zeichen).", "The device name is too long (at most {0} characters).", CloudContract.MaxDeviceNameLength), nameof(CloudSettings.DeviceName));
        }

        return name;
    }

    /// <summary>The message of the cloud at its field (user name, password, device name), or "not reachable" at the address.</summary>
    private static BusinessException ExplainSignIn(Exception exception, string url)
    {
        if (exception is not CloudException cloud)
        {
            return new BusinessException(F("Die MatCloud ist unter {0} nicht erreichbar.", "MatCloud can’t be reached at {0}.", url), nameof(CloudSettings.ServerUrl));
        }

        var field = cloud.Field?.ToLowerInvariant() switch
        {
            "username" => nameof(CloudSettings.UserName),
            "password" => "Password",
            "devicename" => nameof(CloudSettings.DeviceName),
            _ => cloud.StatusCode == HttpStatusCode.NotFound ? nameof(CloudSettings.ServerUrl) : null,
        };
        return new BusinessException(cloud.Message, field);
    }

    private static MatCloudClient CreateClient(string serverUrl, string? token) => new(serverUrl, token, UserAgent, HandlerForTests?.Invoke());

    /// <summary>
    /// Forgets the token; the address, the user name and the device name stay for the next sign-in. <paramref name="signedOutByCloud"/>: the cloud
    /// ended it (the account's data stays the app's until the person signs out); otherwise the person signed out on purpose.
    /// </summary>
    private static void Forget(CloudSettings cloud, bool signedOutByCloud = false)
    {
        if (cloud.ServerUrl.Length > 0)
        {
            TokenStore.Delete(AccountKey(cloud));
        }

        SettingsService.UpdateCloud(current => new CloudSettings
        {
            ServerUrl = current.ServerUrl,
            UserName = current.UserName,
            DisplayName = signedOutByCloud ? current.DisplayName : "",
            DeviceName = current.DeviceName,
            IsSignedOutByCloud = signedOutByCloud,
        });
    }

    private static string? ReadToken(CloudSettings cloud) => cloud.IsConnected ? TokenStore.Read(AccountKey(cloud), cloud.ProtectedToken) : null;

    /// <summary>cloud-user@server: the Keychain entry of the app (the service is the app's bundle id, so every app has its own).</summary>
    private static string AccountKey(CloudSettings cloud) => $"cloud-{cloud.UserName}@{cloud.ServerUrl}";

    private static void SetStatus(CloudStatus status)
    {
        if (status == _status)
        {
            return;
        }

        _status = status;
        StatusChanged?.Invoke(null, status);
    }
}
