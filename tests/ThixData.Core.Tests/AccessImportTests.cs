using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Formats;
using ThixData.Core.Model;

namespace ThixData.Core.Tests;

/// <summary>An Access file in ThixData's working copy: schema, rows, relationships, queries that run.</summary>
public sealed class AccessImportTests
{
    [Fact]
    public void A_Jet_file_opens_with_its_tables_rows_and_queries()
    {
        var (session, notes) = AccessFiles.Read(AccessReaderTests.Fixture("jet4-types.mdb"));
        using (session)
        {
            Assert.Null(notes);
            Assert.Equal(DatabaseFormat.Mdb, session.Format);
            Assert.Equal(["Bestellungen", "Kunden", "Leer", "Typen"], session.Schema.Tables.Select(t => t.Name));
            var customers = session.TableOf("Kunden");
            Assert.True(customers.Field("KundenNr")!.IsAutoNumber);
            Assert.Equal(FieldType.ShortText, customers.Field("Firma")!.Type);
            Assert.Equal(80, customers.Field("Firma")!.Size);
            Assert.True(customers.Field("Firma")!.Required);
            Assert.Equal("Name der Firma", customers.Field("Firma")!.Description);
            Assert.Equal(["KundenNr"], customers.PrimaryKeyFields);
            Assert.Equal(5, session.CountRows("Kunden", RowQuery.All));
            var third = session.ReadRows("Kunden", RowQuery.All, 2, 1)[0];
            Assert.Equal("Ümläute: äöüß ÄÖÜ – „Anführungszeichen“ € ✓", third.Values[8]);
            Assert.Equal(new DateTime(2023, 1, 9), third.Values[4]);
            var relationship = Assert.Single(session.Schema.Relationships);
            Assert.True(relationship.EnforceIntegrity && relationship.CascadeDeletes && relationship.CascadeUpdates);
            var sales = session.RunQuery("KundenMitUmsatz");
            Assert.Equal(["Firma", "Summe", "Anzahl"], sales.Columns.Select(c => c.Name));
            Assert.Equal(["Müller & Söhne KG", "Nordlicht Reisen GmbH"], sales.Rows.Select(r => (string?)r[0]));
            var cross = session.RunQuery("Kreuztabelle");
            Assert.Contains(cross.Columns, c => c.Name == "2026-10");
            var byPlace = session.Run(session.Schema.Query("KundenNachOrt")!.Sql, new Dictionary<string, object?> { ["WelcherOrt"] = "Köln" });
            Assert.Single(byPlace.Rows);
            var union = session.RunQuery("OrteUnion");
            Assert.Contains(union.Rows, r => (string?)r[0] == "Hamburg");
            var update = session.RunQuery("PreiseErhoehen");
            Assert.Equal(2, update.AffectedRows);
            session.Undo();
            var types = session.ReadRows("Typen", RowQuery.All, 0, 1)[0];
            Assert.Equal(-32768L, types.Values[2]);
            Assert.StartsWith("Zeile 1 mit Text äöü", (string)types.Values[12]!);
            Assert.Equal(20000, ((byte[])types.Values[13]!).Length);
        }
    }
}
