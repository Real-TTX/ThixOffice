# ThixContacts.Domain

The rules of contacts of [ThixContacts](https://github.com/Real-TTX/ThixOffice) as **source**, once for ThixContacts and MatCloud's module Contacts:
`ContactRules` (normalize, validate, fold, sort, index letter), `ContactDuplicates` (find, merge), `ContactCsv` (Outlook columns, mapping, import,
export), `VCard` (2.1/3.0/4.0 read, 3.0/4.0 written).

The files compile into the project that takes the package, against its own copy of MatCloud's contract (`MatCloud.Contract.Contacts.ContactData`):
take it with `PrivateAssets="all"`. The rules: MatDesign `docs/DOMAIN-PACKAGES.md`.
