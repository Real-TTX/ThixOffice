using Microsoft.AspNetCore.Http;

namespace ThixContacts.Web.Hosting;

/// <summary>
/// The one seam between ThixContacts' web side and whoever hosts it (MatCloud's adapter <c>ThixContacts.CloudModule</c>, a fake in the tests). The
/// product asks it four things and nothing else – never the host's database, entities, statics or pages:
/// <list type="bullet">
/// <item><b>who acts</b>: the person of the browser or the device of a device route, as a <see cref="ContactsActor"/>;</item>
/// <item><b>the store</b>: the contacts and groups of an account are the items of a stream the host keeps (MatCloud: the general sync of app
/// <c>contacts</c>, which ThixContacts, ThixMail and ThixCalendar read and write too) – read them, change them as the actor, the latest revision, wait
/// for a newer one;</item>
/// <item><b>the switch</b>: whether the app is switched on;</item>
/// <item><b>the shell</b>: the layout the pages wear.</item>
/// </list>
/// Implemented once per host, registered as a scoped service (<see cref="ContactsWeb.AddContactsWeb"/> takes it). Where the module keeps its files
/// (the pictures, the CSV files of imports waiting for their columns) the host says once at the registration.
/// </summary>
public interface IContactsHost
{
    // ---- who acts ----

    /// <summary>The person signed in in the browser of this request (the pages and the routes under <c>/live/contacts</c>, which require a sign-in).</summary>
    ContactsActor BrowserActor(HttpContext http);

    /// <summary>The device of a request of the device route group the host guards (<see cref="ContactsWeb.MapDeviceRoutes"/>).</summary>
    ContactsActor DeviceActor(HttpContext http);

    // ---- the switch ----

    /// <summary>Null while the app is switched on; otherwise what a device is told (German, worded for the person).</summary>
    Task<string?> SwitchedOffAsync(CancellationToken ct);

    // ---- the store ----

    /// <summary>The live items (no tombstones) of one collection of the account's contacts.</summary>
    Task<IReadOnlyList<ContactsItem>> ItemsAsync(long accountId, string collection, CancellationToken ct);

    /// <summary>One live item, or null.</summary>
    Task<ContactsItem?> ItemAsync(long accountId, string collection, string key, CancellationToken ct);

    /// <summary>
    /// Stores changes as the actor did them (the host marks them with the actor as their source, gives each the next revision, and lets every device of
    /// the account see them). The last writer wins by <see cref="ContactsChange.UpdatedAt"/>, as for a device. At most <see cref="ContactsWeb.MaxBatchSize"/>
    /// changes per call.
    /// </summary>
    Task PushAsync(ContactsActor actor, IReadOnlyList<ContactsChange> changes, CancellationToken ct);

    /// <summary>The highest revision of the account's contacts (0 when there is none).</summary>
    Task<long> LatestAsync(long accountId, CancellationToken ct);

    /// <summary>The long poll: the latest revision as soon as it is not <paramref name="since"/> any more, at the latest after <paramref name="timeout"/>.</summary>
    Task<long> WaitAsync(ContactsActor actor, long since, TimeSpan timeout, CancellationToken ct);

    // ---- the shell ----

    /// <summary>The name of the layout the pages are drawn in (MatCloud: <c>_Layout</c>, which shows the menu partial and the messages).</summary>
    string Layout { get; }
}

/// <summary>
/// Who asks ThixContacts to do something, as the product knows them: the account, whether they may read and change the contacts (the host decides: the
/// browser of the account, a device of ThixContacts, or a device of an app the contacts are granted to), and the device's name.
/// <see cref="Host"/> is the host's own actor, opaque to the product and handed back to the host with every store call.
/// </summary>
public sealed record ContactsActor(long AccountId, bool MayRead, bool MayWrite, string? Device = null, object? Host = null)
{
    /// <summary>True for the browser of the account (no device).</summary>
    public bool IsBrowser => Device is null;
}

/// <summary>
/// A stored item of the contacts: collection, key, the JSON data, its revision, when it was changed (UTC), and where: in a browser
/// (<paramref name="InBrowser"/>), on a device (<paramref name="Device"/>, its name), or unknown (neither).
/// </summary>
public sealed record ContactsItem(string Collection, string Key, string? Data, long Revision, DateTime UpdatedDate, string? Device, bool InBrowser = false);

/// <summary>A change to store: the new data, or a delete (a tombstone every device sees).</summary>
public sealed record ContactsChange(string Collection, string Key, string? Data, string? ContentHash, bool IsDeleted, DateTimeOffset UpdatedAt);
