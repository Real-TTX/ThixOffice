using MatCloud.Modules;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ThixContacts.Web.Hosting;

namespace ThixContacts.CloudModule;

/// <summary>
/// ThixContacts in MatCloud: the contacts and groups of an account in the browser (<c>/Contacts</c>). No tables of its own: ThixContacts keeps them in
/// the general sync (<see cref="UsesGeneralSync"/>, collections <c>contacts</c> and <c>contact-groups</c>), the module is a web client of the same items.
/// The pictures of contacts are kept in MatCloud's data folder, where they always were (<c>{DataDirectory}/contacts/photos</c>, routes
/// <c>/api/v1/contacts/photos</c>). The grants: ThixMail reads and writes the contacts of its account, ThixCalendar reads them.
/// Everything the module does is ThixContacts.Web's; this class only says it to MatCloud.
/// </summary>
public sealed class ContactsModule : ICloudModule
{
    public string AppId => ContactsWeb.AppId;

    public string Home => ContactsWeb.Home;

    public string Icon => ContactsWeb.Icon;

    public string MenuTitle => ContactsWeb.MenuTitle;

    public string MenuPartial => ContactsWeb.MenuPartial;

    public long? MaxRequestBodyBytes => ContactsWeb.MaxRequestBodyBytes;

    public bool UsesGeneralSync => true;

    public IReadOnlyList<string> GuestApps => ContactsWeb.GuestApps;

    public IReadOnlyList<string> ReadingGuestApps => ContactsWeb.ReadingGuestApps;

    public void AddServices(IServiceCollection services)
    {
        services.AddScoped<IContactsHost, MatCloudContactsHost>();
        services.AddContactsWeb(DataDirectoryOf);
    }

    public void MapEndpoints(IEndpointRouteBuilder routes)
    {
        using var scope = routes.ServiceProvider.CreateScope();
        var cloud = scope.ServiceProvider.GetRequiredService<ICloudHost>();
        ContactsWeb.MapDeviceRoutes(cloud.ForApp(routes, AppId, guests: true));
        ContactsWeb.MapPageRoutes(routes);
    }

    /// <summary>The pictures have their own hourly housekeeping (ThixContacts.Web's worker); nothing else to do.</summary>
    public Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct) => Task.FromResult(0);

    /// <summary>The items go; the pictures follow with the next housekeeping (no contact names them any more).</summary>
    public Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct)
        => services.GetRequiredService<IGeneralSync>().DeleteAsync(userId, AppId, ct);

    public Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct)
        => services.GetRequiredService<IGeneralSync>().UsageAsync(userId, AppId, ct);

    public Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct)
        => services.GetRequiredService<IGeneralSync>().TotalUsageAsync(AppId, ct);

    /// <summary>MatCloud's data folder (<c>DataDirectory</c>, <c>/data</c> in the image) + <c>contacts</c>: where the pictures always were.</summary>
    internal static string DataDirectoryOf(IServiceProvider services)
        => Path.Combine(Path.GetFullPath(services.GetRequiredService<IConfiguration>()["DataDirectory"] ?? "/data"), "contacts");
}
