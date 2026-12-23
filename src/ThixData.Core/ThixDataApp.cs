using ThixOffice.Core.Models;

namespace ThixData.Core;

/// <summary>
/// ThixData as data: the database of ThixOffice (Access's place), accent: Access's red. Its own format is the Access database (.accdb, the
/// default type); Access 2000–2003 databases (.mdb) are read and written in their format (an Access 97 file is saved as Access 2000), SQLite
/// files (.sqlite, .sqlite3, .db) as they are. Every database is edited in a working copy and written when it is saved, like a document.
/// </summary>
public static class ThixDataApp
{
    public const string Accent = "#A4373A";

    public static OfficeAppDefinition Definition { get; } = new(
        "thixdata",
        "ThixData",
        Accent,
        "Datenbanken mit Tabellen, Abfragen und Beziehungen – Access-Dateien und SQLite.",
        [
            new DocumentType(".accdb", "ThixData.Database", "Access-Datenbank", DocumentTypeSupport.Supported, IsDefault: true,
                MimeType: "application/msaccess") { EnglishDescription = "Access Database" },
            new DocumentType(".mdb", "ThixData.Database2000", "Access 2000-2003-Datenbank", DocumentTypeSupport.Supported,
                MimeType: "application/x-msaccess") { EnglishDescription = "Access 2000-2003 Database" },
            new DocumentType(".sqlite", "ThixData.Sqlite", "SQLite-Datenbank", DocumentTypeSupport.Supported,
                MimeType: "application/vnd.sqlite3") { EnglishDescription = "SQLite Database" },
            new DocumentType(".sqlite3", "ThixData.Sqlite3", "SQLite-Datenbank", DocumentTypeSupport.Supported,
                MimeType: "application/vnd.sqlite3") { EnglishDescription = "SQLite Database" },
            new DocumentType(".db", "ThixData.Db", "Datenbankdatei (SQLite)", DocumentTypeSupport.Supported,
                MimeType: "application/vnd.sqlite3") { EnglishDescription = "Database file (SQLite)" },
        ])
    {
        EnglishDescription = "Databases with tables, queries and relationships – Access files and SQLite.",
        UntitledBaseName = "Datenbank",
        EnglishUntitledBaseName = "Database",
        BlankDocumentLabel = "Leere Datenbank",
        EnglishBlankDocumentLabel = "Blank database",
        CloudAppId = MatCloud.Contract.CloudApps.Data, // databases in MatDrive (the Drive grants its routes to "data")
    };

    /// <summary>True for the extension of a SQLite file (.sqlite, .sqlite3, .db).</summary>
    public static bool IsSqliteExtension(string? path) =>
        Path.GetExtension(path ?? string.Empty).ToLowerInvariant() is ".sqlite" or ".sqlite3" or ".db";

    /// <summary>True for the extension of an Access file (.accdb, .mdb).</summary>
    public static bool IsAccessExtension(string? path) =>
        Path.GetExtension(path ?? string.Empty).ToLowerInvariant() is ".accdb" or ".mdb";
}
