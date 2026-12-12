using ThixContacts.Web.Business;

namespace ThixContacts.Web.Pages.Contacts;

/// <summary>"Dubletten": the sets of contacts that look like the same person (the same name, e-mail address or phone number), each to merge.</summary>
internal sealed class DuplicatesModel : ContactsPageModel
{
    public IReadOnlyList<IReadOnlyList<ContactEntry>> Sets { get; private set; } = [];

    public async Task OnGetAsync() => Sets = await ContactBook.DuplicatesAsync(Host, Actor, Ct);
}
