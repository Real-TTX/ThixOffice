using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Formats;
using ThixData.Core.Model;
using ThixOffice.Core.Models;

namespace ThixData.Core.Tests;

/// <summary><see cref="DataSession.ApplyRows"/>: rows another editor (MatOffice's Base) worked out, written into the Access file they came from.</summary>
[Collection("documents")]
public sealed class ApplyRowsTests
{
    private static Dictionary<string, object?> Row(params (string Name, object? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value);

    private static byte[] Sample()
    {
        using var document = new DataDocument("Datenbank1");
        var session = document.Session;
        session.DeleteTable(DataDocument.FirstTableName);
        session.CreateTable(new TableSchema("Kunden",
        [
            new FieldSchema("ID", FieldType.Long) { IsAutoNumber = true },
            new FieldSchema("Kürzel", FieldType.ShortText) { Size = 5, Required = true },
        ])
        {
            Indexes = [new IndexSchema("PrimaryKey", [new IndexColumn("ID")], IsUnique: true, IsPrimary: true), new IndexSchema("Kürzel", [new IndexColumn("Kürzel")], IsUnique: true)],
        });
        session.CreateTable(new TableSchema("Notizen", [new FieldSchema("Kunde", FieldType.Long), new FieldSchema("Text", FieldType.LongText)]));
        foreach (var name in new[] { "A", "B", "C" })
        {
            session.InsertRow("Kunden", Row(("Kürzel", name)));
        }

        session.InsertRow("Notizen", Row(("Kunde", 1L), ("Text", "eins")));
        session.InsertRow("Notizen", Row(("Kunde", 2L), ("Text", "zwei")));
        session.SetRelationships([new RelationshipSchema("KundenNotizen", "Kunden", ["ID"], "Notizen", ["Kunde"], EnforceIntegrity: true)]);
        return AccessFiles.Write(session, null, DatabaseFormat.Accdb);
    }

    private static List<object?[]> Rows(DataSession session, string table) => session.ReadRows(table, RowQuery.All, 0, 100).OrderBy(r => r.RowId).Select(r => r.Values).ToList();

    [Fact]
    public void Values_that_swap_places_deleted_and_new_rows_go_into_the_file_in_one_step()
    {
        var file = Sample();
        var (session, _) = AccessFiles.Read(file);
        using (session)
        {
            var ids = session.ApplyRows(
            [
                new TableRowChanges("Kunden", [3], [new RowWrite(1, Row(("Kürzel", "B"))), new RowWrite(2, Row(("Kürzel", "A"))), new RowWrite(null, Row(("ID", 17L), ("Kürzel", "Neu")))]),
                new TableRowChanges("Notizen", [], [new RowWrite(null, Row(("Kunde", 17L), ("Text", "siebzehn")))]),
            ]);
            Assert.Equal([1L, 2L, 17L], ids[0]);
            session.SeedAutoNumber("Kunden", 18);
            file = AccessFiles.Write(session, file, DatabaseFormat.Accdb);
        }

        var (written, _) = AccessFiles.Read(file);
        using (written)
        {
            Assert.Equal([[1L, "B"], [2L, "A"], [17L, "Neu"]], Rows(written, "Kunden"));
            Assert.Equal([[1L, "eins"], [2L, "zwei"], [17L, "siebzehn"]], Rows(written, "Notizen"));
            Assert.Equal(18, written.AutoNumbers["Kunden"]);
            Assert.Single(written.Schema.Relationships);
        }
    }

    [Fact]
    public void A_violation_leaves_every_table_as_it_was()
    {
        var (session, _) = AccessFiles.Read(Sample());
        using (session)
        {
            void Refused(params TableRowChanges[] changes) => Assert.Throws<BusinessException>(() => session.ApplyRows(changes));
            var change = new TableRowChanges("Notizen", [], [new RowWrite(1, Row(("Text", "geändert")))]);
            Refused(change, new TableRowChanges("Kunden", [2], []));                                                // an orphan stays behind
            Refused(change, new TableRowChanges("Kunden", [], [new RowWrite(1, Row(("Kürzel", "C")))]));           // taken
            Refused(change, new TableRowChanges("Kunden", [], [new RowWrite(1, Row(("Kürzel", null)))]));          // required
            Refused(change, new TableRowChanges("Kunden", [], [new RowWrite(1, Row(("Kürzel", "zu lang")))]));     // five characters
            Refused(change, new TableRowChanges("Kunden", [], [new RowWrite(99, Row(("Kürzel", "X")))]));          // no such row
            Assert.Equal(["eins", "zwei"], Rows(session, "Notizen").Select(r => r[1]));
            Assert.Equal(["A", "B", "C"], Rows(session, "Kunden").Select(r => r[1]));
            Assert.Empty(session.ChangedTables);
            Assert.Throws<BusinessException>(() => session.InsertRow("Notizen", Row(("Kunde", 99L)))); // the keys are checked again
        }
    }
}
