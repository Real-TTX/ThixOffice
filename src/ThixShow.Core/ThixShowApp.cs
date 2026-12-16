using ThixOffice.Core.Models;

namespace ThixShow.Core;

/// <summary>
/// ThixShow as data: the presentation program of ThixOffice (PowerPoint's place), accent: PowerPoint's orange. Its own format is
/// .pptx (the default type); .pptm keeps its macros (they never run) and stays .pptm; .odp is read and written as OpenDocument
/// Presentation (what the model has – the app asks before content ODF cannot take is left out).
/// </summary>
public static class ThixShowApp
{
    public const string Accent = "#C43E1C";

    public static OfficeAppDefinition Definition { get; } = new(
        "thixshow",
        "ThixShow",
        Accent,
        "Präsentationen für Vorträge, Besprechungen und alles, was Sie zeigen.",
        [
            new DocumentType(".pptx", "ThixShow.Presentation", "PowerPoint-Präsentation", DocumentTypeSupport.Supported, IsDefault: true,
                "application/vnd.openxmlformats-officedocument.presentationml.presentation", "org.openxmlformats.presentationml.presentation") { EnglishDescription = "PowerPoint Presentation" },
            new DocumentType(".pptm", "ThixShow.MacroPresentation", "PowerPoint-Präsentation mit Makros", DocumentTypeSupport.Supported,
                MimeType: "application/vnd.ms-powerpoint.presentation.macroEnabled.12", MacTypeIdentifier: "com.microsoft.powerpoint.openxml.presentation.macroenabled") { EnglishDescription = "PowerPoint Macro-Enabled Presentation" },
            new DocumentType(".odp", "ThixShow.OpenDocumentPresentation", "OpenDocument-Präsentation", DocumentTypeSupport.Supported,
                MimeType: "application/vnd.oasis.opendocument.presentation", MacTypeIdentifier: "org.oasis-open.opendocument.presentation") { EnglishDescription = "OpenDocument Presentation" },
        ])
    {
        EnglishDescription = "Presentations for talks, meetings and everything you show.",
        UntitledBaseName = "Präsentation",
        EnglishUntitledBaseName = "Presentation",
        BlankDocumentLabel = "Leere Präsentation",
        EnglishBlankDocumentLabel = "Blank presentation",
        ExportTypes = [DocumentType.Pdf], // "Speichern unter" › PDF writes a copy
        CloudAppId = MatCloud.Contract.CloudApps.Show, // presentations in MatDrive (the Drive grants its routes to "show")
    };
}
