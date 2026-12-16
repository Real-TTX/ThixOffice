using ThixOffice.Core.Models;

namespace ThixWrite.Core;

/// <summary>
/// ThixWrite as data: the word processor of ThixOffice (Word's place), accent: Word's blue. Its own format is .docx (the
/// default type: "Speichern unter" offers it first, the install flow registers it with the document icon); .txt is read and
/// written as plain text, .odt as OpenDocument Text (what the model has). .rtf is PLANNED – never registered with the system,
/// never offered – until its reader exists. ThixWrite offers itself under "Öffnen mit" and opens a type by default only when the user chose it in the setup (installer.json).
/// </summary>
public static class ThixWriteApp
{
    public const string Accent = "#185ABD";

    public static OfficeAppDefinition Definition { get; } = new(
        "thixwrite",
        "ThixWrite",
        Accent,
        "Textverarbeitung für Briefe, Berichte und alles, was Sie schreiben.",
        [
            new DocumentType(".docx", "ThixWrite.Document", "Word-Dokument", DocumentTypeSupport.Supported, IsDefault: true,
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "org.openxmlformats.wordprocessingml.document") { EnglishDescription = "Word Document" },
            new DocumentType(".odt", "ThixWrite.OpenDocumentText", "OpenDocument-Text", DocumentTypeSupport.Supported,
                MimeType: "application/vnd.oasis.opendocument.text", MacTypeIdentifier: "org.oasis-open.opendocument.text") { EnglishDescription = "OpenDocument Text" },
            new DocumentType(".rtf", "ThixWrite.RichText", "Rich-Text-Dokument", DocumentTypeSupport.Planned,
                MimeType: "application/rtf", MacTypeIdentifier: "public.rtf") { EnglishDescription = "Rich Text Format" },
            new DocumentType(".txt", "ThixWrite.Text", "Textdokument", DocumentTypeSupport.Supported,
                MimeType: "text/plain", MacTypeIdentifier: "public.plain-text") { EnglishDescription = "Text Document" },
        ])
    {
        EnglishDescription = "Word processing for letters, reports and everything you write.",
        UntitledBaseName = "Dokument",
        EnglishUntitledBaseName = "Document",
        BlankDocumentLabel = "Leeres Dokument",
        EnglishBlankDocumentLabel = "Blank document",
        ExportTypes = [DocumentType.Pdf], // "Speichern unter" › PDF writes a copy
        CloudAppId = MatCloud.Contract.CloudApps.Write, // documents in MatDrive (the Drive grants its routes to "write")
    };
}
