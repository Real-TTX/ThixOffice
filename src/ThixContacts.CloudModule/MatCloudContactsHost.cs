using MatCloud.Modules;
using Microsoft.AspNetCore.Http;
using ThixContacts.Web.Hosting;

namespace ThixContacts.CloudModule;

/// <summary>
/// ThixContacts.Web's seam answered by MatCloud – the whole translation, at the edge: MatCloud's <see cref="Actor"/> becomes a <see cref="ContactsActor"/>
/// (the account, whether the contact grants let it read or change, the device's name; the actor itself rides along for the store calls), the items of
/// the general sync of app <c>contacts</c> become <see cref="ContactsItem"/>s and back, the switch of the app and the layout of the pages are MatCloud's.
/// </summary>
internal sealed class MatCloudContactsHost(ICloudHost cloud, IGeneralSync sync) : IContactsHost
{
    private const string App = ContactsWeb.AppId;

    public ContactsActor BrowserActor(HttpContext http) => ToContacts(cloud.BrowserActor(http));

    public ContactsActor DeviceActor(HttpContext http) => ToContacts(cloud.DeviceActor(http));

    public async Task<string?> SwitchedOffAsync(CancellationToken ct) => await cloud.IsEnabledAsync(App, ct) ? null : cloud.SwitchedOffText(App);

    public async Task<IReadOnlyList<ContactsItem>> ItemsAsync(long accountId, string collection, CancellationToken ct)
        => (await sync.ItemsAsync(accountId, App, collection, ct)).Select(ToItem).ToList();

    public async Task<ContactsItem?> ItemAsync(long accountId, string collection, string key, CancellationToken ct)
        => await sync.ItemAsync(accountId, App, collection, key, ct) is { } entry ? ToItem(entry) : null;

    public Task PushAsync(ContactsActor actor, IReadOnlyList<ContactsChange> changes, CancellationToken ct)
        => sync.PushAsync(CloudActorOf(actor), App, changes.Select(c => new SyncChange(c.Collection, c.Key, c.Data, c.ContentHash, c.IsDeleted, c.UpdatedAt)).ToList(), ct);

    public Task<long> LatestAsync(long accountId, CancellationToken ct) => sync.LatestAsync(accountId, App, ct);

    public Task<long> WaitAsync(ContactsActor actor, long since, TimeSpan timeout, CancellationToken ct)
        => sync.WaitAsync(CloudActorOf(actor), App, since, timeout, ct);

    public string Layout => cloud.PageLayout;

    internal ContactsActor ToContacts(Actor actor)
        => new(actor.UserId, MayRead: cloud.MayRead(actor, App), MayWrite: cloud.MayUse(actor, App), Device: actor.DeviceId is null ? null : actor.Source, Host: actor);

    /// <summary>"Web" is what MatCloud marks a change of the browser with.</summary>
    internal static ContactsItem ToItem(SyncEntry entry)
        => new(entry.Collection, entry.Key, entry.Data, entry.Revision, entry.UpdatedDate,
            Device: entry.Source is null or Actor.WebSource ? null : entry.Source, InBrowser: entry.Source == Actor.WebSource);

    private static Actor CloudActorOf(ContactsActor actor)
        => actor.Host as Actor ?? throw new InvalidOperationException("The actor of the contacts did not come from MatCloud.");
}
