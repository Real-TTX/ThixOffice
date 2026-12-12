# ThixContacts.Web

ThixContacts in the browser: the pages under `/Contacts` (list with search, filters, letters and pages; contact with picture, e-mail addresses,
numbers, addresses, web addresses, dates, categories and groups; groups; duplicates and merge; import of vCard 2.1/3.0/4.0 and CSV with column mapping;
export as vCard 3.0/4.0 and CSV), their business layer and the device routes of the pictures of contacts. It is MatCloud's module Contacts
(MatDesign `docs/PRODUCT-MODULES.md`): MatCloud hosts it through the adapter package `ThixContacts.CloudModule`.

## The layers

| Layer | Here | Knows |
| --- | --- | --- |
| Domain | `ThixContacts.Domain` (same repository), compiled in as source | the record format (the contract copy's `ContactData`) |
| Product | this library: `Business/`, `Api/`, `Pages/`, `PageKit/`, `Hosting/` | the domain, ASP.NET Core, its own seam `IContactsHost` |
| Adapter | `ThixContacts.CloudModule` | the product and MatCloud's contract `MatCloud.Modules` only |

- **The seam** (`Hosting/IContactsHost.cs`): who acts (`ContactsActor`: the account, may read, may write, the device), the store (the items of the
  account's contacts: read, push as the actor, latest revision, wait), the switch of the app, the layout. A host registers it scoped and calls
  `ContactsWeb.AddContactsWeb(dataDirectory)`, `MapDeviceRoutes(guardedGroup)`, `MapPageRoutes(routes)`. Nothing else of the product is public.
- **The data** stays where ThixContacts, ThixMail and ThixCalendar keep it: the items of the general sync (app `contacts`, collections `contacts` and
  `contact-groups`). The module has no tables. The pictures are files under `{dataDirectory}/photos/<account>/ab/<sha256>` (MatCloud gives
  `{DataDirectory}/contacts`, where they always were); CSV files waiting for their columns under `{dataDirectory}/imports`.
- **The record format is internal.** The rules (`ThixContacts.Domain/*.cs`) and the two contract files they need (`ThixOffice.Core/MatCloud/CloudContract.cs`,
  `Contacts/ContactsContract.cs`) are compiled in with every top-level type made internal (`ThixContacts.Web.csproj`, target `InternalizeSharedSources`),
  so a host that has `MatCloud.Contract` itself never sees a second `CloudApps` or `ContactData`.
- **The pages' own styles** are `wwwroot/css/contacts.css` (MatUi tokens only), linked by `_ContactsTopActions` (every page draws it in its
  top actions; the host's layout has no head section). Generic `mc-*` classes of MatCloud's kit (`mc-star`, `mc-live-region`, `mc-section-title`,
  `mc-btn-row`) still come from the host's stylesheet, like PageKit's markup.
- **PageKit/** is MatUi's markup as MatCloud's pages draw it (`mc-field`, `mc-buttons`, `mc-table`, the toolbar, pager, empty state and form summary as
  `_Contacts*` partials, `Ui.Icon`, `Dates`), taken over with the module so the pages need nothing of MatCloud. Open decision: these helpers belong in
  MatUi as a package of their own; then this folder goes. The partials carry the product's name, so they are never taken for a host's.
- The bound fields of the page models are nullable-oblivious (`#nullable disable annotations` around them): the business layer checks a contact, and the
  pages do not depend on the host's MVC options.

## Rules (tests/ThixContacts.Web.Tests/RulesTests.cs)

The product references nothing of MatCloud; every public type is in `ThixContacts.Web.*`; the business layer knows no `HttpContext` and no ASP.NET
Core; the pages never call the store themselves; the shared partials start with `_Contacts`.

## Version

One version for both packages: `ThixContactsModuleVersion` in `src/ThixContacts.Module.props`. `.github/workflows/contacts-module.yml` tests, and
publishes a new version to GitHub Packages with the tag `ThixContacts.Module/v<version>`; the adapter is built against `MatCloud.Modules`
(`MatCloudModulesVersion`). MatCloud takes both by `ThixContactsModuleVersion`.
