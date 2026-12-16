using ThixOffice.Core.Models;

namespace ThixCalc.Core;

/// <summary>
/// ThixCalc as data: the spreadsheet of ThixOffice (Excel's place), accent: Excel's green. Its own format is .xlsx (the
/// default type); .xlsm keeps its macros (they never run) and stays .xlsm; .csv is read and written as text; .ods as OpenDocument
/// Spreadsheet (what the model has; the save names what it cannot hold).
/// </summary>
public static class ThixCalcApp
{
    public const string Accent = "#107C41";

    public static OfficeAppDefinition Definition { get; } = new(
        "thixcalc",
        "ThixCalc",
        Accent,
        "Tabellenkalkulation für Zahlen, Listen und Auswertungen.",
        [
            new DocumentType(".xlsx", "ThixCalc.Workbook", "Excel-Arbeitsmappe", DocumentTypeSupport.Supported, IsDefault: true,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "org.openxmlformats.spreadsheetml.sheet") { EnglishDescription = "Excel Workbook" },
            new DocumentType(".xlsm", "ThixCalc.MacroWorkbook", "Excel-Arbeitsmappe mit Makros", DocumentTypeSupport.Supported,
                MimeType: "application/vnd.ms-excel.sheet.macroEnabled.12", MacTypeIdentifier: "com.microsoft.excel.sheet.macroenabled") { EnglishDescription = "Excel Macro-Enabled Workbook" },
            new DocumentType(".csv", "ThixCalc.Csv", "CSV-Datei (Trennzeichen-getrennt)", DocumentTypeSupport.Supported,
                MimeType: "text/csv", MacTypeIdentifier: "public.comma-separated-values-text") { EnglishDescription = "CSV (Comma delimited)" },
            new DocumentType(".ods", "ThixCalc.OpenDocumentSpreadsheet", "OpenDocument-Tabelle", DocumentTypeSupport.Supported,
                MimeType: "application/vnd.oasis.opendocument.spreadsheet", MacTypeIdentifier: "org.oasis-open.opendocument.spreadsheet") { EnglishDescription = "OpenDocument Spreadsheet" },
        ])
    {
        EnglishDescription = "Spreadsheets for numbers, lists and analyses.",
        UntitledBaseName = "Mappe",
        EnglishUntitledBaseName = "Book",
        BlankDocumentLabel = "Leere Arbeitsmappe",
        EnglishBlankDocumentLabel = "Blank workbook",
        ExportTypes = [DocumentType.Pdf], // "Speichern unter" › PDF writes a copy
        CloudAppId = MatCloud.Contract.CloudApps.Calc, // workbooks in MatDrive (the Drive grants its routes to "calc")
    };
}
