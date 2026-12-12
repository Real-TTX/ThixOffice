using System.Security.Cryptography;
using System.Text;
using ThixContacts.Web.Hosting;

namespace ThixContacts.Web.Business;

/// <summary>A contact as the pages show it: its key, its data, the revision it has (a change made elsewhere since the page opened is noticed) and who wrote it last.</summary>
internal sealed record ContactEntry(string Key, ContactData Data, long Revision, DateTime UpdatedDate, string? Device, bool InBrowser = false)
{
    public string Name => Data.NameToShow();

    /// <summary>"im Browser" or "auf ANNA-PC" (empty when unknown).</summary>
    public string Where => InBrowser ? "im Browser" : Device is null ? string.Empty : "auf " + Device;
}

/// <summary>A group with the members that exist (keys of contacts that are gone do not count).</summary>
internal sealed record GroupEntry(string Key, ContactGroupData Data, long Revision, IReadOnlyList<string> Members)
{
    public string Name => Data.Name;
}

/// <summary>The query of the list: search, one group or category or the favourites, the order, a page.</summary>
internal sealed record ContactQuery(string? Search = null, string? Group = null, string? Category = null, bool FavoritesOnly = false,
    ContactSort Sort = ContactSort.GivenName, bool Descending = false, int Offset = 0, int Limit = 50);

/// <summary>A page of the list: the contacts of the page, how many match, how many there are, the groups and categories (the filters) and the revision.</summary>
internal sealed record ContactPage(IReadOnlyList<ContactEntry> Items, int Matching, int Total, IReadOnlyList<GroupEntry> Groups, IReadOnlyList<string> Categories, long Latest);

/// <summary>What an import did: how many contacts came, how many were left out as duplicates, how many rows were not contacts.</summary>
internal sealed record ImportResult(int Imported, int Skipped);

/// <summary>
/// The contacts of ThixContacts in the browser – the business layer of the pages and of the device routes. ThixContacts keeps every contact as an item of
/// its stream (app <c>contacts</c>, collection <see cref="ContactsContract.Contacts"/>, key = a GUID, data = <see cref="ContactData"/>) and every group in
/// <see cref="ContactsContract.Groups"/>; the host keeps the stream (MatCloud: the general sync) and these functions read and write the same items through
/// <see cref="IContactsHost"/>, so every device (and ThixMail) sees a change of the browser at once and the rules are the same (the last change wins).
/// Every function checks the actor first: allowed to read or to change (the host decided who is), and the app switched on.
/// </summary>
internal static class ContactBook
{
    public const string App = CloudApps.Contacts;

    // ---- reading ----

    public static async Task<ContactPage> ListAsync(IContactsHost host, ContactsActor actor, ContactQuery query, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: false, ct);
        var contacts = await LoadAsync(host, actor.AccountId, ct);
        var groups = Groups(await LoadGroupsAsync(host, actor.AccountId, ct), contacts);
        IEnumerable<ContactEntry> filtered = contacts;
        if (query.FavoritesOnly)
        {
            filtered = filtered.Where(c => c.Data.IsFavorite);
        }

        if (!string.IsNullOrEmpty(query.Group))
        {
            var members = groups.FirstOrDefault(g => g.Key == query.Group)?.Members.ToHashSet() ?? [];
            filtered = filtered.Where(c => members.Contains(c.Key));
        }

        if (!string.IsNullOrEmpty(query.Category))
        {
            filtered = filtered.Where(c => c.Data.Categories.Contains(query.Category, StringComparer.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            filtered = filtered.Where(c => ContactRules.Matches(c.Data, query.Search));
        }

        var sorted = query.Descending
            ? filtered.OrderByDescending(c => ContactRules.SortKey(c.Data, query.Sort), StringComparer.Ordinal)
            : filtered.OrderBy(c => ContactRules.SortKey(c.Data, query.Sort), StringComparer.Ordinal);
        var all = sorted.ThenBy(c => c.Key, StringComparer.Ordinal).ToList();
        var page = all.Skip(Math.Max(0, query.Offset)).Take(Math.Max(1, query.Limit)).ToList();
        return new ContactPage(page, all.Count, contacts.Count, groups, Categories(contacts), await host.LatestAsync(actor.AccountId, ct));
    }

    /// <summary>Every contact of the account (export, duplicates, the members of a group).</summary>
    public static async Task<IReadOnlyList<ContactEntry>> AllAsync(IContactsHost host, ContactsActor actor, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: false, ct);
        return await LoadAsync(host, actor.AccountId, ct);
    }

    public static async Task<Outcome<ContactEntry>> GetAsync(IContactsHost host, ContactsActor actor, string? key, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: false, ct);
        var row = string.IsNullOrEmpty(key) ? null : await host.ItemAsync(actor.AccountId, ContactsContract.Contacts, key, ct);
        return row is not null && ToEntry(row) is { } entry ? Outcome<ContactEntry>.Success(entry) : Outcome<ContactEntry>.Missing();
    }

    public static async Task<IReadOnlyList<GroupEntry>> GroupsAsync(IContactsHost host, ContactsActor actor, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: false, ct);
        return Groups(await LoadGroupsAsync(host, actor.AccountId, ct), await LoadAsync(host, actor.AccountId, ct));
    }

    public static async Task<IReadOnlyList<string>> CategoriesAsync(IContactsHost host, ContactsActor actor, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: false, ct);
        return Categories(await LoadAsync(host, actor.AccountId, ct));
    }

    /// <summary>The latest revision of the contacts (the live list waits for a higher one).</summary>
    public static async Task<long> WaitAsync(IContactsHost host, ContactsActor actor, long since, TimeSpan timeout, CancellationToken ct)
    {
        await RequireAsync(host, actor, write: false, ct);
        return await host.WaitAsync(actor, since, timeout, ct);
    }

    /// <summary>The sets of duplicates of the account, each as its contacts.</summary>
    public static async Task<IReadOnlyList<IReadOnlyList<ContactEntry>>> DuplicatesAsync(IContactsHost host, ContactsActor actor, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: false, ct);
        var contacts = (await LoadAsync(host, actor.AccountId, ct)).OrderBy(c => ContactRules.SortKey(c.Data, ContactSort.GivenName), StringComparer.Ordinal).ToList();
        var byKey = contacts.ToDictionary(c => c.Key);
        return ContactDuplicates.Find(contacts.Select(c => (c.Key, c.Data)).ToList())
            .Select(set => (IReadOnlyList<ContactEntry>)set.Select(k => byKey[k]).ToList()).ToList();
    }

    // ---- writing ----

    /// <summary>
    /// Creates a contact (<paramref name="key"/> null) or changes one. The data is cleaned and checked (<see cref="ContactRules"/>); a picture must have been
    /// kept before (<see cref="ContactPhotos"/>). <paramref name="baseRevision"/>: the revision the page opened; when another device changed the contact since,
    /// nothing is saved.
    /// </summary>
    public static async Task<Outcome<string>> SaveAsync(IContactsHost host, ContactsActor actor, ContactPhotoStore photos, string? key, ContactData data, long? baseRevision = null,
        CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: true, ct);
        var contact = ContactRules.Normalize(data);
        if (ContactRules.Validate(contact).FirstOrDefault() is { } problem)
        {
            return Outcome<string>.Fail(problem.Message, problem.Field);
        }

        if (contact.PhotoId.Length > 0 && !photos.Exists(actor.AccountId, contact.PhotoId))
        {
            return Outcome<string>.Fail("Das Bild fehlt in der Cloud. Bitte noch einmal hochladen.", nameof(ContactData.PhotoId));
        }

        if (!string.IsNullOrEmpty(key))
        {
            var existing = await GetAsync(host, actor, key, ct);
            if (!existing.Ok)
            {
                return Outcome<string>.Missing();
            }

            if (baseRevision is { } revision && revision != existing.Value!.Revision)
            {
                return Outcome<string>.Fail("Der Kontakt wurde inzwischen auf einem anderen Gerät geändert. Deine Eingaben sind noch da: Speichern ersetzt die Änderung.", "Revision");
            }

            // what a newer app wrote stays
            contact = contact with { Extra = existing.Value!.Data.Extra };
        }

        key = string.IsNullOrEmpty(key) ? Guid.NewGuid().ToString() : key;
        await PushAsync(host, actor, [ContactItem(key, contact)], ct);
        return Outcome<string>.Success(key);
    }

    /// <summary>Deletes contacts on every device (tombstones); answers how many there were.</summary>
    public static async Task<int> DeleteAsync(IContactsHost host, ContactsActor actor, IReadOnlyCollection<string> keys, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: true, ct);
        var existing = (await LoadAsync(host, actor.AccountId, ct)).Select(c => c.Key).ToHashSet();
        var items = keys.Distinct().Where(existing.Contains)
            .Select(k => Tombstone(ContactsContract.Contacts, k)).ToList();
        await PushAsync(host, actor, items, ct);
        return items.Count;
    }

    public static async Task<Outcome> SetFavoriteAsync(IContactsHost host, ContactsActor actor, string? key, bool favorite, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: true, ct);
        var found = await GetAsync(host, actor, key, ct);
        if (!found.Ok)
        {
            return Outcome.Missing();
        }

        await PushAsync(host, actor, [ContactItem(found.Value!.Key, found.Value.Data with { IsFavorite = favorite })], ct);
        return Outcome.Success();
    }

    /// <summary>"Kategorisieren": adds a category to contacts (<paramref name="add"/>) or takes it away from them.</summary>
    public static async Task<Outcome<int>> CategorizeAsync(IContactsHost host, ContactsActor actor, IReadOnlyCollection<string> keys, string? category, bool add, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: true, ct);
        var name = (category ?? string.Empty).Trim();
        if (ContactRules.CategoryProblem(name) is { } problem)
        {
            return Outcome<int>.Fail(problem, "Category");
        }

        var items = new List<ContactsChange>();
        foreach (var contact in (await LoadAsync(host, actor.AccountId, ct)).Where(c => keys.Contains(c.Key)))
        {
            var has = contact.Data.Categories.Contains(name, StringComparer.OrdinalIgnoreCase);
            if (has == add)
            {
                continue;
            }

            var categories = add ? contact.Data.Categories.Append(name).ToList() : contact.Data.Categories.Where(c => !c.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            items.Add(ContactItem(contact.Key, contact.Data with { Categories = categories }));
        }

        await PushAsync(host, actor, items, ct);
        return Outcome<int>.Success(items.Count);
    }

    // ---- groups ----

    /// <summary>A new group or a new name; the name must not be taken by another group.</summary>
    public static async Task<Outcome<string>> SaveGroupAsync(IContactsHost host, ContactsActor actor, string? key, string? name, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: true, ct);
        var clean = (name ?? string.Empty).Trim();
        if (ContactRules.CategoryProblem(clean) is { } problem)
        {
            return Outcome<string>.Fail(problem, "Name");
        }

        var groups = await LoadGroupsAsync(host, actor.AccountId, ct);
        if (groups.Any(g => g.Key != key && g.Data.Name.Equals(clean, StringComparison.OrdinalIgnoreCase)))
        {
            return Outcome<string>.Fail("Eine Gruppe mit diesem Namen gibt es schon.", "Name");
        }

        GroupEntry? existing = null;
        if (!string.IsNullOrEmpty(key))
        {
            existing = groups.FirstOrDefault(g => g.Key == key);
            if (existing is null)
            {
                return Outcome<string>.Missing();
            }
        }

        key = existing?.Key ?? Guid.NewGuid().ToString();
        await PushAsync(host, actor, [GroupItem(key, (existing?.Data ?? new ContactGroupData()) with { Name = clean })], ct);
        return Outcome<string>.Success(key);
    }

    public static async Task<Outcome> DeleteGroupAsync(IContactsHost host, ContactsActor actor, string? key, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: true, ct);
        if ((await LoadGroupsAsync(host, actor.AccountId, ct)).All(g => g.Key != key))
        {
            return Outcome.Missing();
        }

        await PushAsync(host, actor, [Tombstone(ContactsContract.Groups, key!)], ct);
        return Outcome.Success();
    }

    /// <summary>Adds contacts to a group (<paramref name="add"/>) or takes them out; answers how many changed.</summary>
    public static async Task<Outcome<int>> SetMembersAsync(IContactsHost host, ContactsActor actor, string? groupKey, IReadOnlyCollection<string> contactKeys, bool add, CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: true, ct);
        var group = (await LoadGroupsAsync(host, actor.AccountId, ct)).FirstOrDefault(g => g.Key == groupKey);
        if (group is null)
        {
            return Outcome<int>.Missing();
        }

        var existing = (await LoadAsync(host, actor.AccountId, ct)).Select(c => c.Key).ToHashSet();
        var members = group.Data.Members.ToList();
        var changed = 0;
        foreach (var key in contactKeys.Distinct())
        {
            if (add && existing.Contains(key) && !members.Contains(key))
            {
                members.Add(key);
                changed++;
            }
            else if (!add && members.Remove(key))
            {
                changed++;
            }
        }

        if (members.Count > ContactsContract.MaxGroupMembers)
        {
            return Outcome<int>.Fail($"Eine Gruppe hat höchstens {ContactsContract.MaxGroupMembers} Mitglieder.", "Members");
        }

        if (changed > 0)
        {
            await PushAsync(host, actor, [GroupItem(group.Key, group.Data with { Members = members })], ct);
        }

        return Outcome<int>.Success(changed);
    }

    // ---- duplicates ----

    /// <summary>
    /// Merges contacts into the first of <paramref name="keys"/> (<see cref="ContactDuplicates.Merge"/>; <paramref name="choices"/> names per field the key whose
    /// value is taken): the merged contact keeps the first key, the others are deleted, and the groups name the first instead of them.
    /// </summary>
    public static async Task<Outcome<string>> MergeAsync(IContactsHost host, ContactsActor actor, IReadOnlyList<string> keys, IReadOnlyDictionary<string, string>? choices = null,
        CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: true, ct);
        var all = (await LoadAsync(host, actor.AccountId, ct)).ToDictionary(c => c.Key);
        var contacts = keys.Distinct().Where(all.ContainsKey).Select(k => all[k]).ToList();
        if (contacts.Count < 2)
        {
            return Outcome<string>.Fail("Bitte mindestens zwei Kontakte zum Zusammenführen wählen.", "Keys");
        }

        var byIndex = choices?.Where(c => contacts.Any(x => x.Key == c.Value))
            .ToDictionary(c => c.Key, c => contacts.FindIndex(x => x.Key == c.Value));
        var merged = ContactDuplicates.Merge(contacts.Select(c => c.Data).ToList(), byIndex);
        var primary = contacts[0].Key;
        var others = contacts.Skip(1).Select(c => c.Key).ToHashSet();
        var items = new List<ContactsChange> { ContactItem(primary, merged) };
        items.AddRange(others.Select(k => Tombstone(ContactsContract.Contacts, k)));
        foreach (var group in await LoadGroupsAsync(host, actor.AccountId, ct))
        {
            if (!group.Data.Members.Any(others.Contains))
            {
                continue;
            }

            var members = group.Data.Members.Select(m => others.Contains(m) ? primary : m).Distinct().ToList();
            items.Add(GroupItem(group.Key, group.Data with { Members = members }));
        }

        await PushAsync(host, actor, items, ct);
        return Outcome<string>.Success(primary);
    }

    // ---- import and export ----

    /// <summary>
    /// Keeps contacts read from a file (vCard, CSV) with their pictures; <paramref name="skipDuplicates"/> leaves out a contact that would be a duplicate of
    /// one the account has (or of one imported before it).
    /// </summary>
    public static async Task<ImportResult> ImportAsync(IContactsHost host, ContactsActor actor, ContactPhotoStore photos, IReadOnlyList<ImportedContact> contacts, bool skipDuplicates,
        CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: true, ct);
        var known = new HashSet<string>(StringComparer.Ordinal);
        if (skipDuplicates)
        {
            foreach (var key in (await LoadAsync(host, actor.AccountId, ct)).SelectMany(c => ContactDuplicates.Keys(c.Data)))
            {
                known.Add(key);
            }
        }

        var items = new List<ContactsChange>();
        var skipped = 0;
        foreach (var imported in contacts)
        {
            var contact = ContactRules.Normalize(imported.Data);
            if (ContactRules.Validate(contact).Count > 0)
            {
                // a value the rules refuse (an e-mail without @) goes, the contact stays
                contact = Repair(contact);
                if (ContactRules.Validate(contact).Count > 0)
                {
                    skipped++;
                    continue;
                }
            }

            var keys = ContactDuplicates.Keys(contact).ToList();
            if (skipDuplicates && keys.Any(known.Contains))
            {
                skipped++;
                continue;
            }

            foreach (var key in keys)
            {
                known.Add(key);
            }

            if (imported.Photo is { Length: > 0 and <= ContactsContract.MaxPhotoBytes } photo && VCard.ImageTypeOf(photo) is not null)
            {
                contact = contact with { PhotoId = await photos.KeepAsync(actor.AccountId, photo, ct) };
            }
            else
            {
                contact = contact with { PhotoId = string.Empty };
            }

            items.Add(ContactItem(Guid.NewGuid().ToString(), contact));
        }

        foreach (var batch in items.Chunk(ContactsWeb.MaxBatchSize))
        {
            await PushAsync(host, actor, batch, ct);
        }

        return new ImportResult(items.Count, skipped);
    }

    /// <summary>The contacts to write into a file (with their pictures): the keys given, or all when none are given; in the order of the list.</summary>
    public static async Task<IReadOnlyList<ExportedContact>> ExportAsync(IContactsHost host, ContactsActor actor, ContactPhotoStore photos, IReadOnlyCollection<string>? keys,
        CancellationToken ct = default)
    {
        await RequireAsync(host, actor, write: false, ct);
        var contacts = (await LoadAsync(host, actor.AccountId, ct))
            .Where(c => keys is null || keys.Count == 0 || keys.Contains(c.Key))
            .OrderBy(c => ContactRules.SortKey(c.Data, ContactSort.FamilyName), StringComparer.Ordinal);
        var result = new List<ExportedContact>();
        foreach (var contact in contacts)
        {
            var photo = contact.Data.PhotoId.Length > 0 ? await photos.ReadAsync(actor.AccountId, contact.Data.PhotoId, ct) : null;
            result.Add(new ExportedContact(contact.Key, contact.Data, photo));
        }

        return result;
    }

    // ---- helpers ----

    /// <summary>Leaves out the values the rules refuse (imports: a broken e-mail address should not cost the whole contact).</summary>
    internal static ContactData Repair(ContactData contact) => contact with
    {
        Emails = contact.Emails.Where(e => ContactRules.IsEmail(e.Value) && e.Value.Length <= ContactsContract.MaxValueLength).Take(ContactsContract.MaxValues).ToList(),
        Phones = contact.Phones.Where(p => ContactRules.IsPhone(p.Value) && p.Value.Length <= ContactsContract.MaxValueLength).Take(ContactsContract.MaxValues).ToList(),
        Urls = contact.Urls.Where(u => ContactRules.IsUrl(u.Value) && u.Value.Length <= ContactsContract.MaxValueLength).Take(ContactsContract.MaxValues).ToList(),
        Addresses = contact.Addresses.Take(ContactsContract.MaxValues).ToList(),
        Categories = contact.Categories.Where(c => ContactRules.CategoryProblem(c) is null).Take(ContactsContract.MaxValues).ToList(),
        Birthday = ContactsContract.IsValidDate(contact.Birthday) ? contact.Birthday : string.Empty,
        Anniversary = ContactsContract.IsValidDate(contact.Anniversary) ? contact.Anniversary : string.Empty,
        Notes = contact.Notes.Length > ContactsContract.MaxNotesLength ? contact.Notes[..ContactsContract.MaxNotesLength] : contact.Notes,
        Prefix = Cut(contact.Prefix),
        GivenName = Cut(contact.GivenName),
        MiddleName = Cut(contact.MiddleName),
        FamilyName = Cut(contact.FamilyName),
        Suffix = Cut(contact.Suffix),
        Nickname = Cut(contact.Nickname),
        DisplayName = Cut(contact.DisplayName),
        Company = Cut(contact.Company),
        Department = Cut(contact.Department),
        JobTitle = Cut(contact.JobTitle),
    };

    private static string Cut(string text) => text.Length > ContactsContract.MaxNameLength ? text[..ContactsContract.MaxNameLength] : text;

    /// <summary>The browser of the account, or a device of ThixContacts or of an app the contacts are granted to (reading or writing); the app must be switched on.</summary>
    internal static async Task RequireAsync(IContactsHost host, ContactsActor actor, bool write, CancellationToken ct)
    {
        if (!(write ? actor.MayWrite : actor.MayRead))
        {
            throw new NotAllowedException(write ? "Dieses Gerät darf die Kontakte nicht ändern." : "Dieses Gerät darf die Kontakte nicht lesen.");
        }

        if (await host.SwitchedOffAsync(ct) is { } off)
        {
            throw new NotAllowedException(off);
        }
    }

    private static async Task<List<ContactEntry>> LoadAsync(IContactsHost host, long accountId, CancellationToken ct)
        => (await host.ItemsAsync(accountId, ContactsContract.Contacts, ct)).Select(ToEntry).OfType<ContactEntry>().ToList();

    private static async Task<List<GroupEntry>> LoadGroupsAsync(IContactsHost host, long accountId, CancellationToken ct)
        => (await host.ItemsAsync(accountId, ContactsContract.Groups, ct))
            .Select(r => ContactsContract.ReadGroup(r.Data) is { } g
                ? new GroupEntry(r.Key, g with { Name = g.Name ?? string.Empty, Members = g.Members ?? [] }, r.Revision, g.Members ?? [])
                : null)
            .OfType<GroupEntry>()
            .OrderBy(g => ContactRules.Fold(g.Data.Name), StringComparer.Ordinal)
            .ToList();

    /// <summary>The groups with the members that exist.</summary>
    private static IReadOnlyList<GroupEntry> Groups(List<GroupEntry> groups, IReadOnlyList<ContactEntry> contacts)
    {
        var keys = contacts.Select(c => c.Key).ToHashSet();
        return groups.Select(g => g with { Members = g.Data.Members.Where(keys.Contains).Distinct().ToList() }).ToList();
    }

    private static IReadOnlyList<string> Categories(IEnumerable<ContactEntry> contacts)
        => contacts.SelectMany(c => c.Data.Categories).GroupBy(c => c.ToLowerInvariant()).Select(g => g.First())
            .OrderBy(ContactRules.Fold, StringComparer.Ordinal).ToList();

    internal static ContactEntry? ToEntry(ContactsItem row)
        => ContactsContract.ReadContact(row.Data) is { } data
            ? new ContactEntry(row.Key, ContactRules.Normalize(data), row.Revision, row.UpdatedDate, row.Device, row.InBrowser) // (a device may have sent null lists)
            : null;

    private static ContactsChange ContactItem(string key, ContactData contact)
    {
        var data = ContactsContract.Serialize(contact);
        return new ContactsChange(ContactsContract.Contacts, key, data, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data))), false, DateTimeOffset.UtcNow);
    }

    private static ContactsChange GroupItem(string key, ContactGroupData group)
        => new(ContactsContract.Groups, key, ContactsContract.Serialize(group), null, false, DateTimeOffset.UtcNow);

    private static ContactsChange Tombstone(string collection, string key) => new(collection, key, null, null, true, DateTimeOffset.UtcNow);

    private static async Task PushAsync(IContactsHost host, ContactsActor actor, IReadOnlyList<ContactsChange> items, CancellationToken ct)
    {
        if (items.Count > 0)
        {
            await host.PushAsync(actor, items, ct);
        }
    }
}
