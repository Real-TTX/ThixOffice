using MatCloud.Modules;
using Microsoft.AspNetCore.Http;
using ThixContacts.Web.Hosting;

namespace ThixContacts.CloudModule;

/// <summary>
/// ThixContacts.Web's seam answered by MatCloud's host services (MatCloud.Modules) – the whole translation, at the edge: MatCloud's <see cref="Actor"/>
/// becomes a <see cref="ContactsActor"/> (the account, whether the actor may read or change the contacts – <see cref="Actor.MayRead"/> and
/// <see cref="Actor.MayUse"/>, which know the grants the host filled in –, the device's name; the actor itself rides along for the store calls), the items
/// of the general sync of app <c>contacts</c> become <see cref="ContactsItem"/>s and back, the switch of the app and the layout are MatCloud's.
/// </summary>
internal sealed class MatCloudContactsHost(ICloudAccounts accounts, IDeviceRoutes devices, ICloudAppSwitch appSwitch, IGeneralSync sync, IModuleShell shell)
    : IContactsHost
{
    private const string App = ContactsWeb.AppId;

    public ContactsActor BrowserActor(HttpContext http)
        => ToContacts(accounts.Current ?? throw new InvalidOperationException("No one is signed in for this request."));

    public ContactsActor DeviceActor(HttpContext http) => ToContacts(devices.ActorOf(http));

    public async Task<string?> SwitchedOffAsync(CancellationToken ct) => await appSwitch.IsEnabledAsync(App, ct) ? null : appSwitch.SwitchedOffText(App);

    /// <summary>Read as the account's own browser (the housekeeping of the pictures reads without a request).</summary>
    public async Task<IReadOnlyList<ContactsItem>> ItemsAsync(long accountId, string collection, CancellationToken ct)
        => (await sync.ItemsAsync(new Actor(accountId, IsAdmin: false), App, collection, ct)).Where(e => !e.IsDeleted).Select(ToItem).ToList();

    public async Task<ContactsItem?> ItemAsync(long accountId, string collection, string key, CancellationToken ct)
        => (await ItemsAsync(accountId, collection, ct)).FirstOrDefault(i => i.Key == key);

    public async Task PushAsync(ContactsActor actor, IReadOnlyList<ContactsChange> changes, CancellationToken ct)
        => await sync.PushAsync(CloudActorOf(actor), App, changes.Select(c => new SyncEntry(c.Collection, c.Key, c.Data, c.ContentHash, c.UpdatedAt, c.IsDeleted)).ToList(), ct);

    public Task<long> LatestAsync(long accountId, CancellationToken ct) => sync.LatestAsync(accountId, App, ct);

    public Task<long> WaitAsync(ContactsActor actor, long since, TimeSpan timeout, CancellationToken ct)
        => sync.WaitAsync(CloudActorOf(actor), App, since, timeout, ct);

    public string Layout => shell.Layout;

    internal static ContactsActor ToContacts(Actor actor)
        => new(actor.UserId, MayRead: actor.MayRead(App), MayWrite: actor.MayUse(App), Device: actor.DeviceId is null ? null : actor.Source, Host: actor);

    /// <summary>"Web" is what MatCloud marks a change of the browser with; the time is the writer's (UTC).</summary>
    internal static ContactsItem ToItem(SyncEntry entry)
        => new(entry.Collection, entry.Key, entry.Data, entry.Revision, entry.UpdatedAt.UtcDateTime,
            Device: entry.Source is null or Actor.WebSource ? null : entry.Source, InBrowser: entry.Source == Actor.WebSource);

    private static Actor CloudActorOf(ContactsActor actor)
        => actor.Host as Actor ?? throw new InvalidOperationException("The actor of the contacts did not come from MatCloud.");
}
