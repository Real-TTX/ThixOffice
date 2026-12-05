using ThixData.Access;
using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixOffice.Core.Business;
using Xunit.Abstractions;

namespace ThixData.Core.Tests;

/// <summary>
/// A database made in ThixData with every kind of field, text indexes over umlauts and mixed case (the General sort order of .accdb), a relationship
/// and enough rows for indexes of several pages – saved as .accdb and .mdb, read again by ThixData, by Jackcess (when configured) and the .mdb by Jet.
/// </summary>
[Collection("documents")]
public sealed class AccdbTests(ITestOutputHelper output)
{
    private static readonly string[] Places = ["Köln", "köln", "Zürich", "Ärzteweg", "Aachen", "Österreich", "Straße", "STRASSE", "Oberhausen", "über", "Ueber", "émile", "Émile", "10 Downing", "2. Etage", "", "Zoo", "ångström"];

    internal static void Fill(DataSession session)
    {
        session.CreateTable(new TableSchema("Kunden",
        [
            new FieldSchema("ID", FieldType.Long) { IsAutoNumber = true },
            new FieldSchema("Firma", FieldType.ShortText) { Size = 80, Required = true },
            new FieldSchema("Ort", FieldType.ShortText) { Size = 40 },
            new FieldSchema("Notiz", FieldType.LongText),
            new FieldSchema("Seit", FieldType.DateTime),
            new FieldSchema("Umsatz", FieldType.Currency),
            new FieldSchema("Aktiv", FieldType.YesNo),
            new FieldSchema("Rabatt", FieldType.Double),
            new FieldSchema("Stufe", FieldType.Byte),
            new FieldSchema("Anzahl", FieldType.Integer),
            new FieldSchema("Kennung", FieldType.ReplicationId),
            new FieldSchema("Bild", FieldType.OleObject),
            new FieldSchema("Netz", FieldType.Hyperlink),
        ])
        {
            Indexes =
            [
                new IndexSchema("PrimaryKey", [new IndexColumn("ID")], IsUnique: true, IsPrimary: true),
                new IndexSchema("Ort", [new IndexColumn("Ort")], IsUnique: false),
                new IndexSchema("FirmaOrt", [new IndexColumn("Firma"), new IndexColumn("Ort", Descending: true)], IsUnique: true),
                new IndexSchema("Seit", [new IndexColumn("Seit")], IsUnique: false, IgnoreNulls: true),
            ],
        });
        session.CreateTable(new TableSchema("Bestellungen",
        [
            new FieldSchema("Nr", FieldType.Long) { IsAutoNumber = true },
            new FieldSchema("Kunde", FieldType.Long),
            new FieldSchema("Betrag", FieldType.Decimal) { Precision = 18, Scale = 2 },
            new FieldSchema("Datum", FieldType.DateTime),
            new FieldSchema("Bemerkung", FieldType.ShortText) { Size = 120 },
        ])
        {
            Indexes =
            [
                new IndexSchema("PrimaryKey", [new IndexColumn("Nr")], IsUnique: true, IsPrimary: true),
                new IndexSchema("Bemerkung", [new IndexColumn("Bemerkung")], IsUnique: false),
                new IndexSchema("Betrag", [new IndexColumn("Betrag", Descending: true)], IsUnique: false),
            ],
        });

        var start = new DateTime(2024, 1, 1, 8, 15, 0);
        for (var index = 0; index < 60; index++)
        {
            session.InsertRow("Kunden", new Dictionary<string, object?>
            {
                ["Firma"] = $"Firma {Places[index % Places.Length]} {index:D3}",
                ["Ort"] = index % 7 == 0 ? null : Places[index % Places.Length],
                ["Notiz"] = index switch
                {
                    0 => new string('x', 3000) + " Ende",
                    1 => "Größere Notiz mit Umlauten: äöüß ÄÖÜ – und ein Euro €",
                    2 => string.Concat(Enumerable.Repeat("Zeile mit Text\r\n", 400)),
                    _ => index % 3 == 0 ? null : $"Notiz {index}",
                },
                ["Seit"] = index % 5 == 0 ? null : start.AddDays(index * 13).AddMinutes(index),
                ["Umsatz"] = 1234.5678m * index - 5000m,
                ["Aktiv"] = index % 2 == 0,
                ["Rabatt"] = index / 7.0,
                ["Stufe"] = (long)(index % 256),
                ["Anzahl"] = (long)(index * 100 - 3000),
                ["Kennung"] = new Guid(index, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11),
                ["Bild"] = index == 4 ? Enumerable.Range(0, 9000).Select(i => (byte)i).ToArray() : null,
                ["Netz"] = index == 6 ? "Startseite#https://example.org/#" : null,
            });
        }

        for (var index = 0; index < 2500; index++)
        {
            session.InsertRow("Bestellungen", new Dictionary<string, object?>
            {
                ["Kunde"] = (long)(index % 60 + 1),
                ["Betrag"] = Math.Round((index * 37 % 1000) - 250.25m, 2),
                ["Datum"] = start.AddHours(index * 7),
                ["Bemerkung"] = $"{Places[index % Places.Length]} Bestellung {index % 400}",
            });
        }

        session.SetRelationships([new RelationshipSchema("KundenBestellungen", "Kunden", ["ID"], "Bestellungen", ["Kunde"], EnforceIntegrity: true, CascadeDeletes: true)]);
    }

    private void Judge(string path, int expectedOrders)
    {
        using var reopened = DocumentService.Open(path, name => new DataDocument(name));
        var session = reopened.Session;
        Assert.Equal(60, session.CountRows("Kunden", RowQuery.All));
        Assert.Equal(expectedOrders, session.CountRows("Bestellungen", RowQuery.All));
        var first = session.ReadRows("Kunden", RowQuery.All, 0, 3);
        Assert.Equal(new string('x', 3000) + " Ende", first[0].Values[3]);
        Assert.Equal("Größere Notiz mit Umlauten: äöüß ÄÖÜ – und ein Euro €", first[1].Values[3]);
        Assert.Single(session.Schema.Relationships);

        var database = AccessDatabase.Open(File.ReadAllBytes(path));
        Assert.Equal(["Bestellungen", "Kunden"], database.Tables.Select(t => t.Name).Order().ToArray());

        if (JackcessOracle.IsAvailable)
        {
            var verdict = JackcessOracle.Check(path);
            output.WriteLine(verdict);
            Assert.EndsWith("OK", verdict.Trim());
            Assert.Contains("rel KundenBestellungen Kunden->Bestellungen integrity true", verdict);
        }
    }

    [Theory]
    [InlineData("Daten.accdb")]
    [InlineData("Daten.mdb")]
    public void A_database_made_in_ThixData_is_what_other_readers_read(string name)
    {
        using var data = new TestData();
        using var document = new DataDocument("Datenbank1");
        Fill(document.Session);
        document.Session.DeleteTable("Tabelle1");
        var path = data.File(name);
        DocumentService.SaveAs(document, path);
        output.WriteLine($"{name}: {new FileInfo(path).Length:N0} bytes");
        Judge(path, 2500);

        // a second save into the same file: rows changed, deleted and added
        using (var again = DocumentService.Open(path, n => new DataDocument(n)))
        {
            var session = again.Session;
            var ids = session.RowIds("Bestellungen", RowQuery.All);
            session.DeleteRows("Bestellungen", ids.Take(100).ToList());
            session.SetValue("Bestellungen", ids[200], "Bemerkung", "Geändert über ThixData");
            session.InsertRow("Bestellungen", new Dictionary<string, object?> { ["Kunde"] = 3L, ["Betrag"] = 9.99m, ["Bemerkung"] = "Neu" });
            DocumentService.Save(again);
        }

        Judge(path, 2401);
        if (name.EndsWith(".mdb", StringComparison.Ordinal) && JetOracle.IsAvailable)
        {
            var jet = JetOracle.Run(path, """
                Query "SELECT Count(*) FROM Bestellungen WHERE Bemerkung = 'Neu'"
                Query "SELECT Count(*) FROM Kunden WHERE Ort = 'köln'"
                try { [void]$db.Execute("INSERT INTO Bestellungen (Kunde, Betrag) VALUES (999, 1)"); 'FK-NOT-ENFORCED' } catch { if ($_.Exception.Message -like '*related record is required*') { 'FK-ENFORCED' } else { 'FK: ' + $_.Exception.Message } }
                try { [void]$db.Execute("INSERT INTO Kunden (Firma, Ort) VALUES ('Neu', 'Ärzteweg')"); 'K-OK' } catch { 'K: ' + $_.Exception.Message }
                """);
            output.WriteLine(jet);
            Assert.Equal(["1", "7", "FK-ENFORCED", "K-OK"], jet.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries));
            JetOracle.Compact(path);
        }
    }
}
