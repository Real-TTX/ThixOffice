using MatCloud.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ThixContacts.Web.Hosting;

namespace ThixContacts.CloudModule.Tests;

/// <summary>
/// The adapter proves only the translation: MatCloud's actor becomes ThixContacts' (grants from MatCloud, the actor rides along), the items of the general
/// sync become the product's (MatCloud's "Web" = in the browser) and back, the module's members say ThixContacts.Web's facts and hand MatCloud's calls to
/// the contract's services, the routes land where they always were.
/// </summary>
public sealed class ContactsModuleTests
{
    private static readonly Actor Anna = new(1, IsAdmin: false);

    private static readonly Actor Calendar = new(1, IsAdmin: false, DeviceId: 7, DeviceName: "ANNA-MAC", App: "calendar") { ReadingGuestOf = ["contacts"] };

    [Fact]
    public void The_module_says_ThixContacts_facts()
    {
        ICloudModule module = new ContactsModule();
        Assert.Equal(("contacts", "/Contacts", "users", "Kontakte", "_ContactsMenu"), (module.AppId, module.Home, module.Icon, module.MenuTitle, module.MenuPartial));
        Assert.Equal(16L * 1024 * 1024, module.MaxRequestBodyBytes);
        Assert.True(module.UsesGeneralSync);
        Assert.Equal(["mail"], module.GuestApps);
        Assert.Equal(["calendar"], module.ReadingGuestApps);
        Assert.Empty(module.SyncCollections);
        Assert.Empty(module.DbContexts);
    }

    [Fact]
    public async Task MatClouds_actor_items_and_switch_become_the_products()
    {
        var cloud = new FakeCloud { Enabled = true };
        var sync = new FakeSync();
        var host = new MatCloudContactsHost(cloud, cloud, cloud, sync, cloud);

        var browser = host.BrowserActor(new DefaultHttpContext());
        Assert.Equal((1L, true, true, (string?)null, (object?)Anna), (browser.AccountId, browser.MayRead, browser.MayWrite, browser.Device, browser.Host));
        cloud.Device = Calendar;
        var device = host.DeviceActor(new DefaultHttpContext());
        Assert.Equal((true, false, "ANNA-MAC"), (device.MayRead, device.MayWrite, device.Device));

        var at = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(1));
        sync.Items = [new SyncEntry("contacts", "a", "{}", null, at, Source: "Web", Revision: 3), new SyncEntry("contacts", "b", "{}", null, at, Source: "ANNA-PC", Revision: 4),
            new SyncEntry("contacts", "c", "{}", null, at, Revision: 5), new SyncEntry("contacts", "gone", null, null, at, IsDeleted: true, Revision: 6)];
        var items = await host.ItemsAsync(1, "contacts", default);
        Assert.Equal([(true, null), (false, "ANNA-PC"), (false, (string?)null)], items.Select(i => (i.InBrowser, i.Device)));
        Assert.Equal((3L, new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc)), (items[0].Revision, items[0].UpdatedDate));
        Assert.Equal(("contacts", new Actor(1, false), "contacts"), sync.LastRead);
        Assert.Null(await host.ItemAsync(1, "contacts", "gone", default));
        Assert.Equal("b", (await host.ItemAsync(1, "contacts", "b", default))!.Key);

        var change = new ContactsChange("contact-groups", "g", "{}", null, false, DateTimeOffset.UnixEpoch);
        await host.PushAsync(browser, [change], default);
        Assert.Same(Anna, sync.Pushed!.Value.Actor);
        Assert.Equal("contacts", sync.Pushed.Value.App);
        Assert.Equal(new SyncEntry("contact-groups", "g", "{}", null, DateTimeOffset.UnixEpoch), sync.Pushed.Value.Changes.Single());
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.PushAsync(new ContactsActor(1, true, true), [change], default));

        Assert.Equal(42, await host.LatestAsync(1, default));
        Assert.Equal(43, await host.WaitAsync(browser, 42, TimeSpan.FromSeconds(1), default));

        Assert.Null(await host.SwitchedOffAsync(default));
        cloud.Enabled = false;
        Assert.Equal("contacts ist abgeschaltet.", await host.SwitchedOffAsync(default));
        Assert.Equal("_Layout", host.Layout);
    }

    [Fact]
    public async Task Erasure_and_usage_are_the_general_syncs_of_the_app()
    {
        var sync = new FakeSync();
        var services = new ServiceCollection().AddSingleton<IGeneralSync>(sync).BuildServiceProvider();
        ICloudModule module = new ContactsModule();

        await module.DeleteDataAsync(services, 9, default);
        Assert.Equal((9L, "contacts"), sync.Deleted);
        Assert.Equal(new AppUsage(2, 20, null), await module.UsageAsync(services, 9, default));
        Assert.Equal(new AppUsage(5, 50, null), await module.TotalUsageAsync(services, default));
        Assert.Equal(0, await module.MaintainAsync(services, default));
    }

    [Fact]
    public void The_services_and_routes_are_where_they_always_were()
    {
        var data = Directory.CreateTempSubdirectory("thixcontacts-module-").FullName;
        var builder = WebApplication.CreateBuilder();
        var cloud = new FakeCloud();
        builder.Services.AddSingleton<ICloudAccounts>(cloud);
        builder.Services.AddSingleton<IDeviceRoutes>(cloud);
        builder.Services.AddSingleton<ICloudAppSwitch>(cloud);
        builder.Services.AddSingleton<IModuleShell>(cloud);
        builder.Services.AddSingleton<IGeneralSync>(new FakeSync());
        builder.Services.AddSingleton<IModuleFiles>(new FakeFiles(data));
        new ContactsModule().AddServices(builder.Services);
        builder.Services.AddAuthorization();
        var app = builder.Build();

        using (var scope = app.Services.CreateScope())
        {
            Assert.IsType<MatCloudContactsHost>(scope.ServiceProvider.GetRequiredService<IContactsHost>());
        }

        Assert.Equal(Path.Combine(data, "contacts"), ContactsModule.DataDirectoryOf(app.Services));
        Assert.Contains(builder.Services, s => s.ServiceType.Name == "ContactPhotoStore");

        new ContactsModule().MapEndpoints(app);
        Assert.Equal(("contacts", true), cloud.Guarded);
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText).ToList();
        foreach (var route in new[] { "/api/v1/contacts/photos", "/api/v1/contacts/photos/{id}", "/live/contacts/revision", "/live/contacts/suggest", "/live/contacts/photo/{id}" })
        {
            Assert.Contains(route, routes);
        }
    }

    [Fact]
    public void The_adapter_references_nothing_of_MatCloud_but_the_contract()
    {
        var references = typeof(ContactsModule).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.Contains("ThixContacts.Web", references);
        Assert.All(references.Where(n => n.StartsWith("MatCloud", StringComparison.OrdinalIgnoreCase)), name => Assert.Equal("MatCloud.Modules", name));
        Assert.DoesNotContain(references, n => n.StartsWith("ThixOffice", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>MatCloud's host services as the adapter asks them.</summary>
    private sealed class FakeCloud : ICloudAccounts, IDeviceRoutes, ICloudAppSwitch, IModuleShell
    {
        public bool Enabled { get; set; } = true;

        public Actor Device { get; set; } = Calendar;

        public (string App, bool Guests)? Guarded { get; private set; }

        public Actor? Current => Anna;

        public string Layout => "_Layout";

        public string Language => "de";

        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public Actor ActorOf(HttpContext http) => Device;

        public RouteGroupBuilder ForApp(IEndpointRouteBuilder routes, string appId, bool guests = false)
        {
            Guarded = (appId, guests);
            return routes.MapGroup(string.Empty);
        }

        public Task<bool> IsEnabledAsync(string appId, CancellationToken ct = default) => Task.FromResult(Enabled);

        public string SwitchedOffText(string appId) => $"{appId} ist abgeschaltet.";

        public Task<string?> PublicUrlAsync(HttpContext? http, CancellationToken ct = default) => Task.FromResult<string?>(null);

        public Task<CloudAccount?> FindAsync(long id, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<long, CloudAccount>> FindManyAsync(IEnumerable<long> ids, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<CloudAccount?> FindBySignInNameAsync(string signInName, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<CloudAccount?> FindToShareWithAsync(string typed, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeFiles(string data) : IModuleFiles
    {
        public string DirectoryOf(string appId) => Path.Combine(data, appId);
    }

    private sealed class FakeSync : IGeneralSync
    {
        public IReadOnlyList<SyncEntry> Items { get; set; } = [];

        public (string App, Actor Actor, string Collection)? LastRead { get; private set; }

        public (Actor Actor, string App, IReadOnlyList<SyncEntry> Changes)? Pushed { get; private set; }

        public (long User, string App)? Deleted { get; private set; }

        public Task<IReadOnlyList<SyncEntry>> ItemsAsync(Actor actor, string appId, string collection, CancellationToken ct = default)
        {
            LastRead = (appId, actor, collection);
            return Task.FromResult(Items);
        }

        public Task<long> LatestAsync(long userId, string appId, CancellationToken ct = default) => Task.FromResult(42L);

        public Task<long> WaitAsync(Actor actor, string appId, long since, TimeSpan timeout, CancellationToken ct = default) => Task.FromResult(since + 1);

        public Task<IReadOnlyList<SyncWrite>> PushAsync(Actor actor, string appId, IReadOnlyList<SyncEntry> items, CancellationToken ct = default)
        {
            Pushed = (actor, appId, items);
            return Task.FromResult<IReadOnlyList<SyncWrite>>(items.Select(i => new SyncWrite(i.Collection, i.Key, 1, true)).ToList());
        }

        public Task<IReadOnlyList<SyncWrite>> ChangeAsync(Actor actor, string appId, Func<Task<IReadOnlyList<SyncEntry>>> change, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<AppUsage> UsageAsync(long userId, string appId, CancellationToken ct = default) => Task.FromResult(new AppUsage(2, 20, null));

        public Task<AppUsage> TotalUsageAsync(string appId, CancellationToken ct = default) => Task.FromResult(new AppUsage(5, 50, null));

        public Task DeleteAsync(long userId, string appId, CancellationToken ct = default)
        {
            Deleted = (userId, appId);
            return Task.CompletedTask;
        }
    }
}
