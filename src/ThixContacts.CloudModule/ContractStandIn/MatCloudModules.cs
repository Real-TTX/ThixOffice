// A STAND-IN for MatCloud's module SDK MatCloud.Modules 1.0 while its package is not published: the same public surface as MatCloud dev 4f9cb66
// (src/MatCloud.Modules: Actor.cs, GeneralSync.cs, HostServices.cs, ICloudModule.cs), declarations only. It is compiled only while
// MatCloudModulesVersion is empty and never packed (ThixContacts.CloudModule.csproj refuses it). When the package is published this folder goes and the
// adapter takes the package; the adapter's code does not change.
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatCloud.Modules;

public sealed record Actor(long UserId, bool IsAdmin, long? DeviceId = null, string? DeviceName = null, string? App = null)
{
    public string Source => DeviceName ?? WebSource;

    public const string WebSource = "Web";

    public IReadOnlyCollection<string> GuestOf { get; init; } = [];

    public IReadOnlyCollection<string> ReadingGuestOf { get; init; } = [];

    public bool MayUse(string app) => DeviceId is null || App == app || GuestOf.Contains(app, StringComparer.Ordinal);

    public bool IsOwnApp(string app) => DeviceId is null || App == app;

    public bool MayRead(string app) => MayUse(app) || ReadingGuestOf.Contains(app, StringComparer.Ordinal);
}

public sealed record Outcome<T>(T? Value, string? Error, string? Field = null, bool NotFound = false)
{
    public bool Ok => Error is null && !NotFound;

    public static Outcome<T> Success(T value) => new(value, null);

    public static Outcome<T> Fail(string error, string? field = null) => new(default, error, field);

    public static Outcome<T> Missing() => new(default, null, null, true);
}

public sealed record Outcome(string? Error, string? Field = null, bool NotFound = false)
{
    public bool Ok => Error is null && !NotFound;

    public static Outcome Success() => new((string?)null);

    public static Outcome Fail(string error, string? field = null) => new(error, field);

    public static Outcome Missing() => new(null, null, true);
}

public sealed class NotAllowedException(string message) : Exception(message);

public sealed record SyncEntry(string Collection, string Key, string? Data, string? ContentHash, DateTimeOffset UpdatedAt, bool IsDeleted = false,
    string? Source = null, long Revision = 0);

public sealed record SyncWrite(string Collection, string Key, long Revision, bool Applied, SyncEntry? Current = null);

public interface IGeneralSync
{
    Task<IReadOnlyList<SyncEntry>> ItemsAsync(Actor actor, string appId, string collection, CancellationToken ct = default);

    Task<long> LatestAsync(long userId, string appId, CancellationToken ct = default);

    Task<long> WaitAsync(Actor actor, string appId, long since, TimeSpan timeout, CancellationToken ct = default);

    Task<IReadOnlyList<SyncWrite>> PushAsync(Actor actor, string appId, IReadOnlyList<SyncEntry> items, CancellationToken ct = default);

    Task<IReadOnlyList<SyncWrite>> ChangeAsync(Actor actor, string appId, Func<Task<IReadOnlyList<SyncEntry>>> change, CancellationToken ct = default);

    Task<AppUsage> UsageAsync(long userId, string appId, CancellationToken ct = default);

    Task<AppUsage> TotalUsageAsync(string appId, CancellationToken ct = default);

    Task DeleteAsync(long userId, string appId, CancellationToken ct = default);
}

public sealed record CloudAccount(long Id, string SignInName, string DisplayName, bool IsAdmin, bool IsActive);

public interface ICloudAccounts
{
    Actor? Current { get; }

    Task<CloudAccount?> FindAsync(long id, CancellationToken ct = default);

    Task<IReadOnlyDictionary<long, CloudAccount>> FindManyAsync(IEnumerable<long> ids, CancellationToken ct = default);

    Task<CloudAccount?> FindBySignInNameAsync(string signInName, CancellationToken ct = default);

    Task<CloudAccount?> FindToShareWithAsync(string typed, CancellationToken ct = default);
}

public interface ICloudAppSwitch
{
    Task<bool> IsEnabledAsync(string appId, CancellationToken ct = default);

    string SwitchedOffText(string appId);
}

public interface IDeviceRoutes
{
    RouteGroupBuilder ForApp(IEndpointRouteBuilder routes, string appId, bool guests = false);

    Actor ActorOf(HttpContext http);
}

public interface IRevisionSignals
{
    string Stream(string appId, long userId);

    Task Next(string stream);

    void Notify(string stream);

    Task<long> WaitAsync(string stream, long since, Func<Task<long>> latest, TimeSpan timeout, CancellationToken ct);
}

public interface IModuleShell
{
    string Layout { get; }

    string Language { get; }

    TimeZoneInfo TimeZone { get; }

    Task<string?> PublicUrlAsync(HttpContext? http, CancellationToken ct = default);
}

public static class AppPage
{
    public const string Title = "Title";

    public const string Sub = "PageSub";

    public const string Crumbs = "Crumbs";

    public const string Width = "Width";

    public const string Class = "PageClass";

    public const string OwnHead = "OwnHead";
}

public interface IModuleDatabase
{
    string ConnectionString { get; }
}

public interface ICloudModule
{
    string AppId { get; }

    string Home { get; }

    string Icon { get; }

    string MenuTitle { get; }

    string MenuPartial { get; }

    long? MaxRequestBodyBytes => null;

    bool UsesGeneralSync => false;

    IReadOnlyList<string> SyncCollections => [];

    IReadOnlyList<string> GuestApps => [];

    IReadOnlyList<string> ReadingGuestApps => [];

    SyncEntry? ReviewSyncChange(SyncEntry current, SyncEntry incoming) => incoming;

    IReadOnlyList<Type> DbContexts => [];

    void AddServices(IServiceCollection services);

    void ConfigurePages(PageConventionCollection conventions)
    {
    }

    void MapEndpoints(IEndpointRouteBuilder routes);

    Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct);

    Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct);

    Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct);

    Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct);
}

public sealed record AppUsage(long Items, long Bytes, DateTime? LastChange)
{
    public static readonly AppUsage None = new(0, 0, null);
}

public static class ModuleSdk
{
    public const int Major = 1;

    public const string AssemblyName = "MatCloud.Modules";
}
