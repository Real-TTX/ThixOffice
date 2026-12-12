// A STAND-IN for MatCloud's module contract MatCloud.Modules 1.0, written from MatDesign docs/PRODUCT-MODULES.md (sections 1 and 1a) while the
// package is not published. It is compiled only while MatCloudModulesVersion is empty and never packed. When the package is published, this folder
// goes, the adapter takes the package and follows its real names; nothing here is MatCloud's code.
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatCloud.Modules;

/// <summary>The major of the contract a module was built for; MatCloud refuses to start with a module of another major.</summary>
public static class ModuleContract
{
    public const int Major = 1;
}

/// <summary>What an app keeps in MatCloud for one account: how many items, how much, when it changed last.</summary>
public sealed record AppUsage(long Items, long Bytes, DateTime? LastChange)
{
    public static readonly AppUsage None = new(0, 0, null);
}

/// <summary>Who acts: a person in the browser, or a device of an app (then <see cref="DeviceId"/> and <see cref="App"/> are set).</summary>
public sealed record Actor(long UserId, bool IsAdmin, long? DeviceId = null, string? DeviceName = null, string? App = null)
{
    public const string WebSource = "Web";

    /// <summary>The name what this actor writes is marked with: the device, or "Web".</summary>
    public string Source => DeviceName ?? WebSource;
}

/// <summary>An app module of MatCloud.</summary>
public interface ICloudModule
{
    /// <summary>The major of <see cref="ModuleContract"/> the module was built for.</summary>
    int ContractMajor => ModuleContract.Major;

    string AppId { get; }

    string Home { get; }

    string Icon { get; }

    string MenuTitle { get; }

    string MenuPartial { get; }

    long? MaxRequestBodyBytes { get; }

    bool UsesGeneralSync => false;

    IReadOnlyList<string> GuestApps => [];

    IReadOnlyList<string> ReadingGuestApps => [];

    void AddServices(IServiceCollection services);

    void MapEndpoints(IEndpointRouteBuilder routes);

    /// <summary>The hourly housekeeping: how many things it removed. <paramref name="services"/>: a scope of the host.</summary>
    Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct);

    /// <summary>Removes everything the account keeps in this app, for good.</summary>
    Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct);

    Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct);

    Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct);
}

/// <summary>The host's answers a module may ask for (scoped).</summary>
public interface ICloudHost
{
    /// <summary>The person signed in in the browser of the request.</summary>
    Actor BrowserActor(HttpContext http);

    /// <summary>The device of a request on a group made by <see cref="ForApp"/>.</summary>
    Actor DeviceActor(HttpContext http);

    /// <summary>Whether the actor may use the app's data: the browser, a device of the app, or a device of an app the module grants it to.</summary>
    bool MayUse(Actor actor, string app);

    /// <summary>Whether the actor may read it (also the devices of a reading grant).</summary>
    bool MayRead(Actor actor, string app);

    Task<bool> IsEnabledAsync(string app, CancellationToken ct);

    /// <summary>What a device is told while the app is switched off (German).</summary>
    string SwitchedOffText(string app);

    /// <summary>The group for the device routes of a module, guarded: a device of the app (and of its grants when <paramref name="guests"/>), the app on.</summary>
    RouteGroupBuilder ForApp(IEndpointRouteBuilder routes, string app, bool guests = false);

    /// <summary>The layout of the app pages.</summary>
    string PageLayout { get; }
}

/// <summary>An item of the general sync.</summary>
public sealed record SyncEntry(string Collection, string Key, string? Data, long Revision, DateTime UpdatedDate, string? Source);

/// <summary>A change of an item of the general sync (a delete leaves a tombstone).</summary>
public sealed record SyncChange(string Collection, string Key, string? Data, string? ContentHash, bool IsDeleted, DateTimeOffset UpdatedAt);

/// <summary>The general sync for the modules that are web clients of it (scoped).</summary>
public interface IGeneralSync
{
    /// <summary>The live items (no tombstones) of a collection of the app's data of the account.</summary>
    Task<IReadOnlyList<SyncEntry>> ItemsAsync(long userId, string app, string collection, CancellationToken ct);

    Task<SyncEntry?> ItemAsync(long userId, string app, string collection, string key, CancellationToken ct);

    /// <summary>Stores changes like a push of the actor (the last writer wins, the module reviews).</summary>
    Task PushAsync(Actor actor, string app, IReadOnlyList<SyncChange> changes, CancellationToken ct);

    Task<long> LatestAsync(long userId, string app, CancellationToken ct);

    Task<long> WaitAsync(Actor actor, string app, long since, TimeSpan timeout, CancellationToken ct);

    /// <summary>Every item of the app of the account goes, and its devices are told.</summary>
    Task DeleteAsync(long userId, string app, CancellationToken ct);

    Task<AppUsage> UsageAsync(long userId, string app, CancellationToken ct);

    Task<AppUsage> TotalUsageAsync(string app, CancellationToken ct);
}
