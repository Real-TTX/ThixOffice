using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ThixContacts.Web.Api;
using ThixContacts.Web.Business;

namespace ThixContacts.Web.Hosting;

/// <summary>
/// What a host needs to put ThixContacts' web side in: its facts (the app, the address of its pages, its menu, its grants), its services and its routes.
/// The host registers its <see cref="IContactsHost"/> itself (scoped), then calls <see cref="AddContactsWeb"/>, <see cref="MapDeviceRoutes"/> and
/// <see cref="MapPageRoutes"/>; the Razor pages of this assembly come with the host's MVC (an application part). Everything else of the product is internal.
/// </summary>
public static class ContactsWeb
{
    /// <summary>The app of the contacts (the id of the contract, the stream of the items).</summary>
    public const string AppId = "contacts";

    /// <summary>The address of the pages (every page of this assembly starts with it).</summary>
    public const string Home = "/Contacts";

    /// <summary>The icon of the menu and the tile (MatUi's sprite).</summary>
    public const string Icon = "users";

    /// <summary>The title of the menu.</summary>
    public const string MenuTitle = "Kontakte";

    /// <summary>The partial (in this assembly's <c>Pages/Shared</c>) that draws the entries of the menu; its model is whether it is the menu shown.</summary>
    public const string MenuPartial = "_ContactsMenu";

    /// <summary>The largest body of a request: a picture of a contact, or a vCard file with pictures uploaded in the browser.</summary>
    public const long MaxRequestBodyBytes = 16L * 1024 * 1024;

    /// <summary>The most changes in one <see cref="IContactsHost.PushAsync"/> (the general sync's batch).</summary>
    public const int MaxBatchSize = 200;

    /// <summary>The collections of the items: the contacts and the groups.</summary>
    public static IReadOnlyList<string> Collections { get; } = [ContactsContract.Contacts, ContactsContract.Groups];

    /// <summary>The apps whose devices may read AND change the contacts of their account besides ThixContacts' own (ThixMail).</summary>
    public static IReadOnlyList<string> GuestApps => ContactsContract.GuestApps;

    /// <summary>The apps whose devices may only read them (ThixCalendar).</summary>
    public static IReadOnlyList<string> ReadingGuestApps => ContactsContract.ReadingGuestApps;

    /// <summary>
    /// The services: the store of the pictures (<c>{dataDirectory}/photos/&lt;account&gt;/ab/&lt;sha256&gt;</c>, imports waiting for their columns in
    /// <c>{dataDirectory}/imports</c>) and its hourly housekeeping. MatCloud gives <c>{DataDirectory}/contacts</c>, where the pictures always were.
    /// </summary>
    public static IServiceCollection AddContactsWeb(this IServiceCollection services, Func<IServiceProvider, string> dataDirectory)
    {
        services.AddSingleton(provider => new ContactPhotoStore(Path.Combine(dataDirectory(provider), "photos")));
        services.AddHostedService<ContactPhotoWorker>();
        return services;
    }

    /// <summary>
    /// The device routes, on a group at the root that the host guards (MatCloud: <c>DeviceEndpoints.ForApp(…, guests: true)</c> – only a device of the
    /// app or of a granted app, only while the app is on, a reading guest only GET): <c>POST /api/v1/contacts/photos</c> and
    /// <c>GET /api/v1/contacts/photos/{id}</c>. The contacts themselves travel in the host's sync.
    /// </summary>
    public static void MapDeviceRoutes(RouteGroupBuilder devices) => ContactsEndpoints.MapDevices(devices);

    /// <summary>What the pages fetch, behind the sign-in of the browser: <c>/live/contacts/revision</c>, <c>/suggest</c>, <c>/photo/{id}</c>.</summary>
    public static void MapPageRoutes(IEndpointRouteBuilder routes) => ContactsEndpoints.MapPages(routes);
}
