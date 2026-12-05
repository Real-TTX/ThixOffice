using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Model;

namespace ThixData.Editor;

/// <summary>
/// The database of the snapshots and the self test ("Kundenverwaltung"): Kunden, Artikel, Bestellungen and Bestellpositionen with their keys,
/// relationships with referential integrity, a few saved queries – the shape of a small Access application.
/// </summary>
public static class SampleDatabase
{
    public const string Customers = "Kunden";
    public const string Articles = "Artikel";
    public const string Orders = "Bestellungen";
    public const string Lines = "Bestellpositionen";

    public static void Fill(DataDocument document)
    {
        document.StartTable = Customers;
        document.Fill(Fill);
    }

    public static void Fill(DataSession session)
    {
        if (session.Schema.Table(DataDocument.FirstTableName) is not null && session.CountRows(DataDocument.FirstTableName, RowQuery.All) == 0)
        {
            session.DeleteTable(DataDocument.FirstTableName);
        }

        var key = new FieldSchema("ID", FieldType.Long) { IsAutoNumber = true };
        IndexSchema Primary(string field) => new("PrimaryKey", [new IndexColumn(field)], IsUnique: true, IsPrimary: true);

        session.ImportTable(new TableSchema(Customers,
        [
            key with { Name = "KundenNr" },
            new FieldSchema("Firma", FieldType.ShortText) { Size = 80, Required = true },
            new FieldSchema("Ansprechpartner", FieldType.ShortText) { Size = 60 },
            new FieldSchema("Straße", FieldType.ShortText) { Size = 80 },
            new FieldSchema("PLZ", FieldType.ShortText) { Size = 10 },
            new FieldSchema("Ort", FieldType.ShortText) { Size = 50 },
            new FieldSchema("Telefon", FieldType.ShortText) { Size = 30 },
            new FieldSchema("Stammkunde", FieldType.YesNo),
            new FieldSchema("KundeSeit", FieldType.DateTime) { Caption = "Kunde seit", Format = "Short Date" },
        ]) { Indexes = [Primary("KundenNr"), new IndexSchema("Ort", [new IndexColumn("Ort")], IsUnique: false)] },
        [
            [1L, "Nordlicht Reisen GmbH", "Anna Berger", "Hafenstraße 12", "20459", "Hamburg", "040 123456", true, new DateTime(2019, 3, 1)],
            [2L, "Bäckerei Sonnenschein", "Jonas Weber", "Marktplatz 3", "80331", "München", "089 765432", true, new DateTime(2020, 7, 15)],
            [3L, "Grünwerk Gartenbau", "Lena Koch", "Lindenallee 8", "50667", "Köln", "0221 445566", false, new DateTime(2023, 1, 9)],
            [4L, "Müller & Söhne KG", "Klaus Müller", "Industriestraße 40", "70173", "Stuttgart", "0711 998877", true, new DateTime(2018, 11, 23)],
            [5L, "Café Kranich", "Sofia Wagner", "Am Kranich 2", "01067", "Dresden", "0351 112233", false, new DateTime(2024, 5, 2)],
            [6L, "Werkstatt Hoffmann", "Peter Hoffmann", "Bahnhofstraße 21", "28195", "Bremen", "0421 334455", false, new DateTime(2025, 2, 17)],
            [7L, "Buchhandlung Seitenwind", "Mira Schulz", "Kirchgasse 5", "60311", "Frankfurt am Main", "069 667788", true, new DateTime(2021, 9, 30)],
        ]);
        session.ImportTable(new TableSchema(Articles,
        [
            key with { Name = "ArtikelNr" },
            new FieldSchema("Bezeichnung", FieldType.ShortText) { Size = 80, Required = true },
            new FieldSchema("Kategorie", FieldType.ShortText) { Size = 40 },
            new FieldSchema("Einzelpreis", FieldType.Currency),
            new FieldSchema("Lagerbestand", FieldType.Long),
            new FieldSchema("Auslaufartikel", FieldType.YesNo),
        ]) { Indexes = [Primary("ArtikelNr")] },
        [
            [1L, "Kaffeebohnen Espresso 1 kg", "Getränke", 18.90m, 120L, false],
            [2L, "Grüner Tee Sencha 250 g", "Getränke", 7.50m, 80L, false],
            [3L, "Dinkelmehl Type 630 5 kg", "Backwaren", 12.40m, 45L, false],
            [4L, "Rosenschere Profi", "Garten", 34.00m, 15L, false],
            [5L, "Pflanzerde 40 l", "Garten", 9.95m, 200L, false],
            [6L, "Notizbuch A5 liniert", "Büro", 4.20m, 350L, false],
            [7L, "Füllfederhalter Classic", "Büro", 29.00m, 0L, true],
            [8L, "Schraubendreher-Set 12-tlg.", "Werkzeug", 22.50m, 30L, false],
        ]);
        session.ImportTable(new TableSchema(Orders,
        [
            key with { Name = "BestellNr" },
            new FieldSchema("KundenNr", FieldType.Long) { Required = true },
            new FieldSchema("Bestelldatum", FieldType.DateTime) { Format = "Short Date" },
            new FieldSchema("Versanddatum", FieldType.DateTime) { Format = "Short Date" },
            new FieldSchema("Bezahlt", FieldType.YesNo),
            new FieldSchema("Bemerkung", FieldType.LongText),
        ]) { Indexes = [Primary("BestellNr"), new IndexSchema("KundenNr", [new IndexColumn("KundenNr")], IsUnique: false)] },
        [
            [1L, 1L, new DateTime(2026, 10, 2), new DateTime(2026, 10, 4), true, "Lieferung an das Büro am Hafen"],
            [2L, 2L, new DateTime(2026, 10, 14), new DateTime(2026, 10, 15), true, null],
            [3L, 4L, new DateTime(2026, 11, 3), new DateTime(2026, 11, 6), false, "Teillieferung möglich"],
            [4L, 3L, new DateTime(2026, 11, 12), null, false, null],
            [5L, 1L, new DateTime(2026, 11, 20), new DateTime(2026, 11, 21), true, null],
            [6L, 7L, new DateTime(2026, 12, 1), null, false, "Bitte als Geschenk verpacken"],
        ]);
        session.ImportTable(new TableSchema(Lines,
        [
            key with { Name = "PositionNr" },
            new FieldSchema("BestellNr", FieldType.Long) { Required = true },
            new FieldSchema("ArtikelNr", FieldType.Long) { Required = true },
            new FieldSchema("Menge", FieldType.Integer) { DefaultValue = "1" },
            new FieldSchema("Rabatt", FieldType.Single) { Format = "Percent" },
        ]) { Indexes = [Primary("PositionNr")] },
        [
            [1L, 1L, 1L, 4L, 0.0], [2L, 1L, 2L, 6L, 0.0], [3L, 2L, 3L, 10L, 0.05], [4L, 3L, 8L, 2L, 0.0], [5L, 3L, 6L, 25L, 0.1],
            [6L, 4L, 4L, 3L, 0.0], [7L, 4L, 5L, 12L, 0.0], [8L, 5L, 1L, 8L, 0.05], [9L, 6L, 6L, 5L, 0.0], [10L, 6L, 7L, 1L, 0.0],
        ]);
        session.SetRelationships(
        [
            new RelationshipSchema("KundenBestellungen", Customers, ["KundenNr"], Orders, ["KundenNr"], EnforceIntegrity: true, CascadeUpdates: true),
            new RelationshipSchema("BestellungenBestellpositionen", Orders, ["BestellNr"], Lines, ["BestellNr"], EnforceIntegrity: true, CascadeDeletes: true),
            new RelationshipSchema("ArtikelBestellpositionen", Articles, ["ArtikelNr"], Lines, ["ArtikelNr"], EnforceIntegrity: true),
        ]);
        if (session.IsSqliteFile)
        {
            session.SaveQuery(new QuerySchema("Offene Bestellungen", "SELECT b.BestellNr, k.Firma, b.Bestelldatum FROM Bestellungen b JOIN Kunden k ON k.KundenNr = b.KundenNr WHERE b.Bezahlt = 0 ORDER BY b.Bestelldatum"));
        }
        else
        {
            session.SaveQuery(new QuerySchema("Offene Bestellungen",
                "SELECT Bestellungen.BestellNr, Kunden.Firma, Bestellungen.Bestelldatum\r\nFROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr\r\nWHERE Bestellungen.Bezahlt = False\r\nORDER BY Bestellungen.Bestelldatum;"));
            session.SaveQuery(new QuerySchema("Umsatz je Kunde",
                "SELECT Kunden.Firma, Sum([Menge]*[Einzelpreis]*(1-[Rabatt])) AS Umsatz\r\nFROM Kunden INNER JOIN (Artikel INNER JOIN (Bestellungen INNER JOIN Bestellpositionen ON Bestellungen.BestellNr = Bestellpositionen.BestellNr) ON Artikel.ArtikelNr = Bestellpositionen.ArtikelNr) ON Kunden.KundenNr = Bestellungen.KundenNr\r\nGROUP BY Kunden.Firma\r\nORDER BY Sum([Menge]*[Einzelpreis]*(1-[Rabatt])) DESC;"));
            session.SaveQuery(new QuerySchema("Artikel nachbestellen",
                "SELECT ArtikelNr, Bezeichnung, Lagerbestand\r\nFROM Artikel\r\nWHERE Lagerbestand < 20 AND Not Auslaufartikel;"));
            session.SaveQuery(new QuerySchema("Preise erhöhen", "UPDATE Artikel SET Einzelpreis = Einzelpreis * 1.05\r\nWHERE Kategorie = \"Getränke\";", QueryKind.Update));
        }

    }
}
