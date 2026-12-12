using ThixContacts.Web.Business;
using ThixContacts.Web.Hosting;

namespace ThixContacts.Web.Tests;

/// <summary>
/// The business layer of the contacts on the host's items (moved with the module from MatCloud's ContactsTests, now against <see cref="FakeContactsHost"/>
/// instead of a PostgreSQL): saving and the stale change, the list, groups, duplicates and merge, import and export with pictures, the housekeeping of
/// the pictures, and who may do what.
/// </summary>
public sealed class ContactBookTests
{
    private const long Anna = 1;

    private static ContactsActor Browser => FakeContactsHost.Browser(Anna);

    private static ContactPhotoStore Store() => new(Directory.CreateTempSubdirectory("thixcontacts-photos-").FullName);

    [Fact]
    public async Task A_contact_saved_in_the_browser_reaches_the_devices_and_a_stale_change_is_refused()
    {
        var host = new FakeContactsHost();
        var store = Store();

        var refused = await ContactBook.SaveAsync(host, Browser, store, null, new ContactData { Notes = "nichts" });
        Assert.Equal("GivenName", refused.Field);
        Assert.Equal("Emails[0]", (await ContactBook.SaveAsync(host, Browser, store, null,
            new ContactData { GivenName = "A", Emails = [new ContactValue("work", "kaputt")] })).Field);

        var saved = await ContactBook.SaveAsync(host, Browser, store, null, new ContactData
        {
            GivenName = " Anna ", FamilyName = "Müller", Emails = [new ContactValue("Work", "anna@x.de"), new ContactValue("home", " ")],
        });
        Assert.True(saved.Ok, saved.Error);

        var (item, _) = Assert.Single(host.Changes(Anna));
        Assert.Equal((ContactsContract.Contacts, saved.Value, true), (item.Collection, item.Key, item.InBrowser));
        var data = ContactsContract.ReadContact(item.Data)!;
        Assert.Equal(("Anna", "work"), (data.GivenName, data.Emails.Single().Label));

        // a device changes it; the page that opened the old revision is refused
        var entry = (await ContactBook.GetAsync(host, Browser, saved.Value)).Value!;
        Assert.Equal("im Browser", entry.Where);
        await host.PushAsync(FakeContactsHost.Device(Anna), [new ContactsChange(ContactsContract.Contacts, saved.Value!,
            ContactsContract.Serialize(data with { JobTitle = "Chefin" }), null, false, DateTimeOffset.UtcNow)], default);
        Assert.Equal("auf ANNA-PC", (await ContactBook.GetAsync(host, Browser, saved.Value)).Value!.Where);
        var stale = await ContactBook.SaveAsync(host, Browser, store, saved.Value, data with { Nickname = "Anni" }, entry.Revision);
        Assert.Equal("Revision", stale.Field);

        // favourite, category, delete = a tombstone
        Assert.True((await ContactBook.SetFavoriteAsync(host, Browser, saved.Value, true)).Ok);
        Assert.Equal(1, (await ContactBook.CategorizeAsync(host, Browser, [saved.Value!], "Kunde", true)).Value);
        var listed = await ContactBook.ListAsync(host, Browser, new ContactQuery(FavoritesOnly: true, Category: "kunde"));
        Assert.Equal("Chefin", listed.Items.Single().Data.JobTitle);
        Assert.Equal(["Kunde"], listed.Categories);
        Assert.Equal(1, await ContactBook.DeleteAsync(host, Browser, [saved.Value!, "unknown"]));
        Assert.True(host.Changes(Anna).Single().IsDeleted);
    }

    [Fact]
    public async Task The_list_searches_filters_sorts_and_pages()
    {
        var host = new FakeContactsHost();
        var store = Store();
        foreach (var (given, family, company) in new[] { ("Zoe", "Adler", "Zeta"), ("Ärne", "Berg", "Alpha"), ("Bert", "Zander", ""), ("Carl", "Müller", "Beta") })
        {
            Assert.True((await ContactBook.SaveAsync(host, Browser, store, null, new ContactData { GivenName = given, FamilyName = family, Company = company })).Ok);
        }

        async Task<string[]> Names(ContactQuery query) => (await ContactBook.ListAsync(host, Browser, query)).Items.Select(c => c.Data.GivenName).ToArray();
        Assert.Equal(["Ärne", "Bert", "Carl", "Zoe"], await Names(new ContactQuery()));
        Assert.Equal(["Zoe", "Ärne", "Carl", "Bert"], await Names(new ContactQuery(Sort: ContactSort.FamilyName)));
        Assert.Equal(["Ärne", "Bert", "Carl", "Zoe"], await Names(new ContactQuery(Sort: ContactSort.Company, Descending: false)));
        Assert.Equal(["Zoe", "Carl", "Bert", "Ärne"], await Names(new ContactQuery(Sort: ContactSort.Company, Descending: true)));
        Assert.Equal(["Carl"], await Names(new ContactQuery("muller")));
        Assert.Equal(["Bert", "Carl"], await Names(new ContactQuery(Offset: 1, Limit: 2)));

        var group = await ContactBook.SaveGroupAsync(host, Browser, null, "Team");
        Assert.Equal("Name", (await ContactBook.SaveGroupAsync(host, Browser, null, "team")).Field);
        var all = await ContactBook.AllAsync(host, Browser);
        Assert.Equal(2, (await ContactBook.SetMembersAsync(host, Browser, group.Value, all.Take(2).Select(c => c.Key).Append("gone").ToList(), true)).Value);
        Assert.Equal(2, (await ContactBook.ListAsync(host, Browser, new ContactQuery(Group: group.Value))).Matching);
        Assert.Equal(2, (await ContactBook.GroupsAsync(host, Browser)).Single().Members.Count);
    }

    [Fact]
    public async Task Duplicates_are_merged_into_one_contact_that_keeps_its_groups()
    {
        var host = new FakeContactsHost();
        var store = Store();
        var first = (await ContactBook.SaveAsync(host, Browser, store, null, new ContactData { GivenName = "Max", FamilyName = "Muster", Emails = [new ContactValue("work", "max@x.de")] })).Value!;
        var second = (await ContactBook.SaveAsync(host, Browser, store, null, new ContactData { GivenName = "Maximilian", Emails = [new ContactValue("home", "MAX@x.de")], JobTitle = "Koch" })).Value!;
        await ContactBook.SaveAsync(host, Browser, store, null, new ContactData { GivenName = "Erika" });
        var group = (await ContactBook.SaveGroupAsync(host, Browser, null, "Küche")).Value!;
        await ContactBook.SetMembersAsync(host, Browser, group, [second], true);

        var sets = await ContactBook.DuplicatesAsync(host, Browser);
        Assert.Equal(new[] { first, second }.Order(), Assert.Single(sets).Select(c => c.Key).Order());

        var merged = await ContactBook.MergeAsync(host, Browser, [first, second], new Dictionary<string, string> { ["name"] = second });
        Assert.Equal(first, merged.Value);
        var contact = (await ContactBook.GetAsync(host, Browser, first)).Value!.Data;
        Assert.Equal(("Maximilian", "Koch", 1), (contact.GivenName, contact.JobTitle, contact.Emails.Count));
        Assert.True((await ContactBook.GetAsync(host, Browser, second)).NotFound);
        Assert.Equal([first], (await ContactBook.GroupsAsync(host, Browser)).Single().Members);
        Assert.Empty(await ContactBook.DuplicatesAsync(host, Browser));
    }

    [Fact]
    public async Task A_vcard_with_pictures_is_imported_without_duplicates_and_exported_again()
    {
        var host = new FakeContactsHost();
        var store = Store();
        var file = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "outlook-3.0.vcf"));
        var result = await ContactBook.ImportAsync(host, Browser, store, VCard.Read(file), skipDuplicates: true);
        Assert.Equal(new ImportResult(2, 0), result);
        Assert.Equal(new ImportResult(0, 2), await ContactBook.ImportAsync(host, Browser, store, VCard.Read(file), skipDuplicates: true));

        var exported = await ContactBook.ExportAsync(host, Browser, store, null);
        var anne = exported.Single(c => c.Data.GivenName == "Anna");
        Assert.NotNull(anne.Photo);
        Assert.True(store.Exists(Anna, anne.Data.PhotoId));
        var again = VCard.Read(VCard.Write(exported));
        Assert.Equal(anne.Data.PhotoId, again.Single(c => c.Data.GivenName == "Anna").Data.PhotoId);

        // a picture nobody names goes after a day; the ones that are named stay
        var unused = await store.KeepAsync(Anna, [0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0, 1], CancellationToken.None);
        File.SetLastWriteTimeUtc(store.PathOf(Anna, unused), DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(store.PathOf(Anna, anne.Data.PhotoId), DateTime.UtcNow.AddDays(-2));
        Assert.Equal(1, await ContactHousekeeping.MaintainAsync(host, store, CancellationToken.None));
        Assert.False(store.Exists(Anna, unused));
        Assert.True(store.Exists(Anna, anne.Data.PhotoId));
    }

    [Fact]
    public async Task A_reading_device_reads_but_never_writes_and_a_switched_off_app_refuses_everyone()
    {
        var host = new FakeContactsHost();
        var store = Store();
        var key = (await ContactBook.SaveAsync(host, Browser, store, null, new ContactData { GivenName = "Anna" })).Value!;

        var calendar = FakeContactsHost.Device(Anna, "ANNA-MAC", write: false);
        Assert.Equal("Anna", (await ContactBook.GetAsync(host, calendar, key)).Value!.Data.GivenName);
        var refused = await Assert.ThrowsAsync<NotAllowedException>(() => ContactBook.DeleteAsync(host, calendar, [key]));
        Assert.Equal("Dieses Gerät darf die Kontakte nicht ändern.", refused.Message);
        await Assert.ThrowsAsync<NotAllowedException>(() => ContactPhotos.UploadAsync(host, calendar, store, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        await Assert.ThrowsAsync<NotAllowedException>(() => ContactBook.ListAsync(host, new ContactsActor(Anna, MayRead: false, MayWrite: false, "WRITE-PC"), new ContactQuery()));

        host.Enabled = false;
        var off = await Assert.ThrowsAsync<NotAllowedException>(() => ContactBook.ListAsync(host, Browser, new ContactQuery()));
        Assert.Equal("ThixContacts ist in dieser Cloud abgeschaltet.", off.Message);
    }
}
