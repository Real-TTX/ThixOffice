using Microsoft.AspNetCore.Http;
using ThixContacts.Web.Hosting;

namespace ThixContacts.Web.Tests;

/// <summary>
/// A host in memory for the tests: the items of every account with the general sync's rules (each change takes the next revision, the newer change by
/// its time wins, a delete leaves a tombstone, a change is marked with the device or the browser), the switch of the app, and the actors.
/// The browser of a request is the account named in the header <see cref="UserHeader"/> (the test server's sign-in).
/// </summary>
internal sealed class FakeContactsHost : IContactsHost
{
    public const string UserHeader = "X-Test-User";

    private readonly Lock _lock = new();
    private readonly Dictionary<(long Account, string Collection, string Key), Stored> _items = [];
    private long _revision;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Enabled { get; set; } = true;

    public string Layout => "_TestLayout";

    public static ContactsActor Browser(long account) => new(account, MayRead: true, MayWrite: true);

    public static ContactsActor Device(long account, string name = "ANNA-PC", bool write = true) => new(account, MayRead: true, MayWrite: write, Device: name);

    public ContactsActor BrowserActor(HttpContext http)
        => long.TryParse(http.Request.Headers[UserHeader], out var account) ? Browser(account) : throw new InvalidOperationException("not signed in");

    public ContactsActor DeviceActor(HttpContext http) => Device(long.Parse(http.Request.Headers[UserHeader]!));

    public Task<string?> SwitchedOffAsync(CancellationToken ct) => Task.FromResult(Enabled ? null : "ThixContacts ist in dieser Cloud abgeschaltet.");

    public Task<IReadOnlyList<ContactsItem>> ItemsAsync(long accountId, string collection, CancellationToken ct)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<ContactsItem>>(_items.Where(i => i.Key.Account == accountId && i.Key.Collection == collection && !i.Value.IsDeleted)
                .Select(i => i.Value.Item).ToList());
        }
    }

    public Task<ContactsItem?> ItemAsync(long accountId, string collection, string key, CancellationToken ct)
    {
        lock (_lock)
        {
            return Task.FromResult(_items.TryGetValue((accountId, collection, key), out var stored) && !stored.IsDeleted ? stored.Item : null);
        }
    }

    public Task PushAsync(ContactsActor actor, IReadOnlyList<ContactsChange> changes, CancellationToken ct)
    {
        Assert.True(changes.Count <= ContactsWeb.MaxBatchSize, "more than a batch in one push");
        Assert.True(actor.MayWrite, "the business layer let a reading actor write");
        lock (_lock)
        {
            foreach (var change in changes)
            {
                var id = (actor.AccountId, change.Collection, change.Key);
                if (_items.TryGetValue(id, out var current) && current.Item.UpdatedDate > change.UpdatedAt.UtcDateTime)
                {
                    continue;
                }

                var item = new ContactsItem(change.Collection, change.Key, change.IsDeleted ? null : change.Data, ++_revision, change.UpdatedAt.UtcDateTime,
                    actor.Device, actor.IsBrowser);
                _items[id] = new Stored(item, change.IsDeleted);
            }

            var changed = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            changed.TrySetResult();
        }

        return Task.CompletedTask;
    }

    public Task<long> LatestAsync(long accountId, CancellationToken ct)
    {
        lock (_lock)
        {
            return Task.FromResult(_items.Where(i => i.Key.Account == accountId).Select(i => i.Value.Item.Revision).DefaultIfEmpty(0).Max());
        }
    }

    public async Task<long> WaitAsync(ContactsActor actor, long since, TimeSpan timeout, CancellationToken ct)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            Task changed;
            lock (_lock)
            {
                changed = _changed.Task;
            }

            var latest = await LatestAsync(actor.AccountId, ct);
            var left = until - DateTime.UtcNow;
            if (latest != since || left <= TimeSpan.Zero)
            {
                return latest;
            }

            await Task.WhenAny(changed, Task.Delay(left, ct));
        }
    }

    /// <summary>Every item of the account above <paramref name="since"/> with its tombstone state, oldest first (what a device would pull).</summary>
    public IReadOnlyList<(ContactsItem Item, bool IsDeleted)> Changes(long accountId, long since = 0)
    {
        lock (_lock)
        {
            return _items.Where(i => i.Key.Account == accountId && i.Value.Item.Revision > since).Select(i => (i.Value.Item, i.Value.IsDeleted))
                .OrderBy(i => i.Item.Revision).ToList();
        }
    }

    private sealed record Stored(ContactsItem Item, bool IsDeleted);
}
