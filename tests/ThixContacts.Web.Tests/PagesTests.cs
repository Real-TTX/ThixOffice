using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace ThixContacts.Web.Tests;

/// <summary>
/// The pages and routes of the contacts in a host of their own (<see cref="ContactsTestServer"/>): list, edit, import and export, the menu, the live
/// revision, the pictures of the devices, and a switched-off app. Moved from MatCloud's ContactsTests (the pages) – MatCloud's own test of the module in
/// MatCloud (sign-in, grants, guests) stays MatCloud's.
/// </summary>
public sealed class PagesTests
{
    /// <summary>The first bytes of a PNG (the pictures are checked by them).</summary>
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52, 1, 2, 3];

    [Fact]
    public async Task The_pages_list_edit_import_and_export_contacts()
    {
        await using var server = await ContactsTestServer.StartAsync();
        var browser = server.Client();

        var empty = await browser.GetStringAsync("/Contacts");
        Assert.Contains("Noch keine Kontakte", empty);
        Assert.Contains("data-test-layout", empty);
        Assert.Contains("Alle Kontakte", empty); // the menu partial
        Assert.Contains("/_content/ThixContacts.Web/css/contacts.css", empty); // the pages' own stylesheet comes with the top actions
        Assert.Contains("/_content/MatUi/css/matui-razor.css", empty); // and the one of MatUi's Razor helpers

        // a new contact through the form
        var created = await browser.PostAsync("/Contacts/Contact", Form(
            ("GivenName", "Anna"), ("FamilyName", "Müller"), ("EmailLabels", "work"), ("EmailValues", "anna@x.de"), ("PhoneLabels", "mobile"),
            ("PhoneValues", "0171 1"), ("Birthday", "1.5.1980"), ("Categories", "Kunde, Wichtig"), ("Notes", "Notiz")));
        Assert.True(created.StatusCode == HttpStatusCode.Redirect, created.StatusCode + " " + await created.Content.ReadAsStringAsync());
        var key = Regex.Match(created.Headers.Location!.OriginalString, "key=([^&]+)").Groups[1].Value;

        var page = await browser.GetStringAsync("/Contacts/Contact?key=" + key);
        Assert.Contains("mat-btn-row mat-btn-row--form", page); // MatUi's <mat-buttons>
        Assert.Contains("class=\"mat-label\" for=\"GivenName\"", page); // MatUi's <mat-field>
        Assert.Contains("01.05.1980", page);
        Assert.Contains("anna@x.de", page);
        Assert.Contains("/_content/ThixContacts.Web/js/contacts.js", page);

        // a wrong e-mail address is shown at its row
        var wrong = await browser.PostAsync("/Contacts/Contact", Form(("Key", key), ("GivenName", "Anna"), ("EmailLabels", "work"), ("EmailValues", "kaputt")));
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("ist keine E-Mail-Adresse", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()));

        // the list, the groups, the duplicates, the import page
        var list = await browser.GetStringAsync("/Contacts?q=müller");
        Assert.Contains("Anna Müller", WebUtility.HtmlDecode(list));
        foreach (var path in new[] { "/Contacts/Groups", "/Contacts/Duplicates", "/Contacts/Import" })
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(path)).StatusCode);
        }

        // export of everything as vCard
        var export = await browser.PostAsync("/Contacts?handler=Export", Form(("format", "vcf3")));
        var vcard = await export.Content.ReadAsStringAsync();
        Assert.Contains("FN:Anna Müller", vcard);
        Assert.Equal("text/vcard", export.Content.Headers.ContentType?.MediaType);

        // live: the long poll answers the revision; without a sign-in nothing
        var latest = await browser.GetFromJsonAsync<Dictionary<string, long>>("/live/contacts/revision?since=0&timeout=1");
        Assert.True(latest!["latest"] > 0);
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.Client(null).GetAsync("/live/contacts/revision?since=0&timeout=1")).StatusCode);
        var suggest = await browser.GetStringAsync("/live/contacts/suggest?q=anna");
        Assert.Contains("anna@x.de", suggest);
    }

    [Fact]
    public async Task A_device_uploads_and_downloads_pictures_and_the_browser_shows_them()
    {
        await using var server = await ContactsTestServer.StartAsync();
        var device = server.Client();

        var upload = await device.PostAsync("/api/v1/contacts/photos", Bytes(Png, "image/png"));
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var info = (await upload.Content.ReadFromJsonAsync<ContactPhotoInfo>(CloudContract.Json))!;
        Assert.Equal((64, "image/png", (long)Png.Length), (info.Id.Length, info.ContentType, info.Size));
        Assert.True(File.Exists(Path.Combine(server.DataDirectory, "photos", "1", info.Id[..2], info.Id)));

        Assert.Equal(Png, await device.GetByteArrayAsync("/api/v1/contacts/photos/" + info.Id));
        Assert.Equal(Png, await device.GetByteArrayAsync("/live/contacts/photo/" + info.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await device.GetAsync("/api/v1/contacts/photos/" + new string('b', 64))).StatusCode);

        var notAPicture = await device.PostAsync("/api/v1/contacts/photos", Bytes("kein Bild"u8.ToArray(), "image/png"));
        Assert.Equal(HttpStatusCode.BadRequest, notAPicture.StatusCode);
        Assert.Equal("photo", (await notAPicture.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Field);
        var tooLarge = await device.PostAsync("/api/v1/contacts/photos", Bytes(new byte[ContactsContract.MaxPhotoBytes + 1], "image/png"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);

        // another account never reaches the picture
        Assert.Equal(HttpStatusCode.NotFound, (await server.Client(2).GetAsync("/api/v1/contacts/photos/" + info.Id)).StatusCode);

        // the app switched off: the device gets the contract's 403 with the message, the pages 404
        server.Host.Enabled = false;
        var refused = await device.PostAsync("/api/v1/contacts/photos", Bytes(Png, "image/png"));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("ThixContacts ist in dieser Cloud abgeschaltet.", (await refused.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Message);
        Assert.Equal(HttpStatusCode.NotFound, (await device.GetAsync("/Contacts")).StatusCode);
    }

    private static FormUrlEncodedContent Form(params (string Name, string Value)[] fields)
        => new(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));

    private static ByteArrayContent Bytes(byte[] bytes, string type)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return content;
    }
}
