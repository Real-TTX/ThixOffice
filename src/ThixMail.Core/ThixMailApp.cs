using ThixOffice.Core.Models;

namespace ThixMail.Core;

/// <summary>
/// ThixMail as data: the mail of ThixOffice (Outlook's place), accent: blue. A workspace app – one main window over the mail accounts of this computer,
/// no documents –; a saved message (.eml) is the type it opens: a double click on one shows it in a window of its own (read-only, "Antworten" and
/// "Weiterleiten" work from there). Accounts are IMAP/SMTP; the messages live in the offline store of this computer and on the mail server, NEVER in
/// MatCloud. Signed in to MatCloud as the app <c>mail</c>, it reads the contacts of the account for address suggestions (later also settings without
/// passwords, signatures and categories as collections of the general sync).
/// </summary>
public static class ThixMailApp
{
    public const string Accent = "#0F6CBD";

    /// <summary>The file of the message store in the data folder.</summary>
    public const string StoreFileName = "mail.db";

    /// <summary>The stem of the settings store (accounts without passwords, signatures, categories): mailsettings-local.db.</summary>
    public const string SettingsStoreName = "mailsettings";

    public static OfficeAppDefinition Definition { get; } = new(
        "thixmail",
        "ThixMail",
        Accent,
        "E-Mail mit IMAP und SMTP – offline lesen, schreiben und ordnen.",
        [
            new DocumentType(".eml", "ThixMail.Message", "E-Mail-Nachricht", DocumentTypeSupport.Supported, IsDefault: false,
                MimeType: "message/rfc822", MacTypeIdentifier: "com.apple.mail.email") { EnglishDescription = "Email Message" },
        ])
    {
        Kind = OfficeAppKind.Workspace,
        ShowsNotifications = true,

        // "Anwendung ins Tray minimieren" on by default (and the start at sign-in, installer.json): new mail must arrive – closing the window leaves
        // ThixMail fetching in the tray, it reports new mail and sends what waits in the outbox
        MinimizeToTrayDefault = true,
        EnglishDescription = "Email with IMAP and SMTP – read, write and organize offline.",
        UntitledBaseName = "E-Mail",
        EnglishUntitledBaseName = "Email",
        CloudAppId = MatCloud.Contract.CloudApps.Mail,
        CloudPurpose = "Ihren Kalender, Ihre Kontakte und Ihre E-Mail-Einstellungen auf allen Geräten abzugleichen – mit ThixCalendar und ThixContacts",
        EnglishCloudPurpose = "sync your calendar, your contacts and your email settings on all your devices – with ThixCalendar and ThixContacts",
        EnglishCloudIntro = "With MatCloud, ThixMail syncs your calendar, your contacts and your email settings (accounts without passwords, signatures, rules, " +
                            "templates, categories) between your computers – the same appointments as ThixCalendar, the same contacts as ThixContacts. Without signing in, " +
                            "ThixMail works on this computer only; your emails are never stored in MatCloud.",
        EnglishCloudSignedInText = "Signed in. Calendar, contacts and settings are being synced now – what was only on this computer so far is added.",
        CloudIntro = "Mit MatCloud gleicht ThixMail Ihren Kalender, Ihre Kontakte und Ihre E-Mail-Einstellungen (Konten ohne Kennwörter, Signaturen, Regeln, " +
                     "Vorlagen, Kategorien) zwischen Ihren Computern ab – dieselben Termine wie ThixCalendar, dieselben Kontakte wie ThixContacts. Ohne Anmeldung " +
                     "arbeitet ThixMail nur auf diesem Computer; Ihre E-Mails liegen nie in der MatCloud.",
        CloudSignedInText = "Angemeldet. Kalender, Kontakte und Einstellungen werden jetzt abgeglichen – was bisher nur auf diesem Computer war, kommt dazu.",
    };
}
