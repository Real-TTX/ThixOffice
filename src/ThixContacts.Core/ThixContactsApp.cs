using ThixOffice.Core.Models;

namespace ThixContacts.Core;

/// <summary>
/// ThixContacts as data: the contacts of ThixOffice (the place of Outlook's "Personen"), accent: violet. A workspace app – one main window over
/// the contacts of the local store, no documents –; vCard files (.vcf) are its import type: a double click on one imports its contacts. It works
/// without MatCloud (only on this computer) and syncs its contacts as the app <c>contacts</c> while signed in.
/// </summary>
public static class ThixContactsApp
{
    public const string Accent = "#8764B8";

    /// <summary>The stem of the store files: contacts-local.db, contacts-&lt;account&gt;.db.</summary>
    public const string StoreName = "contacts";

    public static OfficeAppDefinition Definition { get; } = new(
        "thixcontacts",
        "ThixContacts",
        Accent,
        "Kontakte und Kontaktgruppen – auf allen Geräten gleich.",
        [
            new DocumentType(".vcf", "ThixContacts.VCard", "vCard-Datei", DocumentTypeSupport.Supported, IsDefault: false,
                MimeType: "text/vcard", MacTypeIdentifier: "public.vcard") { EnglishDescription = "vCard File" },
        ])
    {
        Kind = OfficeAppKind.Workspace,
        EnglishDescription = "Contacts and contact groups – the same on every device.",
        UntitledBaseName = "Kontakte",
        EnglishUntitledBaseName = "Contacts",
        CloudAppId = MatCloud.Contract.CloudApps.Contacts, // the contacts in the general sync of the account
        CloudPurpose = "Ihre Kontakte auf allen Geräten abzugleichen – mit ThixMail und im Browser",
        EnglishCloudPurpose = "sync your contacts on all your devices – with ThixMail and in the browser",
        EnglishCloudIntro = "With MatCloud, ThixContacts syncs your contacts and contact groups between your computers – the same ones as in ThixMail and in the browser. " +
                            "Without signing in, the contacts are only on this computer (ThixMail shows the same ones).",
        EnglishCloudSignedInText = "Signed in. Your contacts are being synced now – the contacts of this computer are added.",
        CloudIntro = "Mit MatCloud gleicht ThixContacts Ihre Kontakte und Kontaktgruppen zwischen Ihren Computern ab – dieselben wie in ThixMail und im Browser. " +
                     "Ohne Anmeldung sind die Kontakte nur auf diesem Computer (ThixMail zeigt dieselben).",
        CloudSignedInText = "Angemeldet. Ihre Kontakte werden jetzt abgeglichen – die Kontakte dieses Computers kommen dazu.",
    };
}