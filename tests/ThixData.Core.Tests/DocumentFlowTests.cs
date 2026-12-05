using ThixData.Access;
using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Business;
using ThixOffice.Core.Infrastructure;
using Xunit.Abstractions;

namespace ThixData.Core.Tests;

/// <summary>A folder of its own for the app's data, working copies and files (AppInfo is ThixData's).</summary>
internal sealed class TestData : IDisposable
{
    public TestData()
    {
        AppInfo.Initialize(ThixDataApp.Definition, typeof(ThixDataApp).Assembly);
        Folder = Path.Combine(Path.GetTempPath(), "thixdata-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        AppPaths.UseDirectoryForTests(Path.Combine(Folder, "data"));
        DataStore.WorkingDirectory = Path.Combine(Folder, "work");
    }

    public string Folder { get; }

    public string File(string name) => Path.Combine(Folder, name);

    public void Dispose()
    {
        AppPaths.UseDirectoryForTests(null);
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>The document flows: an Access file opened, changed and saved (in place and as another format), a new database saved, SQLite to Access.</summary>
[Collection("documents")]
public sealed class DocumentFlowTests(ITestOutputHelper output)
{
    [Fact]
    public void An_Access_file_changed_and_saved_keeps_everything_else_and_Jet_reads_it()
    {
        using var data = new TestData();
        var path = data.File("Kunden.mdb");
        File.WriteAllBytes(path, AccessReaderTests.Fixture("jet4-types.mdb"));
        using var document = DocumentService.Open(path, name => new DataDocument(name));
        var session = document.Session;
        var customers = session.RowIds("Kunden", RowQuery.All);
        session.SetValue("Kunden", customers[0], "Firma", "Nordlicht Reisen AG");
        var id = session.InsertRow("Kunden", new Dictionary<string, object?> { ["Firma"] = "Neu & Co.", ["Ort"] = "Kiel", ["KundeSeit"] = new DateTime(2026, 12, 5) });
        Assert.True(document.IsDirty);
        DocumentService.Save(document);
        Assert.False(document.IsDirty);

        var read = AccessDatabase.Open(File.ReadAllBytes(path));
        var rows = read.Tables.First(t => t.Name == "Kunden").ReadRows().ToList();
        Assert.Equal(6, rows.Count);
        Assert.Equal("Nordlicht Reisen AG", rows[0][1]);
        Assert.Equal("Neu & Co.", rows[5][1]);
        Assert.Equal(6, rows[5][0]); // the AutoWert went on
        Assert.Equal(10, read.Queries.Count);
        Assert.Single(read.Relationships);
        Assert.Equal("Name der Firma", read.Tables.First(t => t.Name == "Kunden").Column("Firma")!.Description);

        // a second save after a design change: only Typen is written again
        session.ChangeTable("Typen", session.TableOf("Typen") with { Fields = [.. session.TableOf("Typen").Fields, new FieldSchema("Neu", FieldType.ShortText) { Size = 20, Caption = "Neues Feld" }] },
            session.TableOf("Typen").Fields.ToDictionary(f => f.Name, f => f.Name));
        DocumentService.Save(document);
        var again = AccessDatabase.Open(File.ReadAllBytes(path));
        Assert.Equal("Neues Feld", again.Tables.First(t => t.Name == "Typen").Column("Neu")!.Caption);
        Assert.Equal(6, again.Tables.First(t => t.Name == "Kunden").ReadRows().Count());
        _ = id;

        if (JetOracle.IsAvailable)
        {
            var jet = JetOracle.Run(path, """
                Query 'SELECT Firma, Ort FROM Kunden WHERE Ort = ''Kiel'''
                Query 'SELECT Count(*) FROM Typen'
                Query 'SELECT * FROM KundenMitUmsatz'
                """);
            output.WriteLine(jet);
            Assert.Contains("Neu & Co.|Kiel", jet);
            JetOracle.Compact(path);
        }
    }

    [Fact]
    public void A_new_database_is_saved_as_accdb_mdb_and_sqlite_and_opens_again()
    {
        using var data = new TestData();
        using var document = new DataDocument("Datenbank1");
        var session = document.Session;
        session.ChangeTable("Tabelle1", session.TableOf("Tabelle1") with
        {
            Fields = [.. session.TableOf("Tabelle1").Fields, new FieldSchema("Name", FieldType.ShortText) { Size = 50 }, new FieldSchema("Preis", FieldType.Currency), new FieldSchema("Datum", FieldType.DateTime)],
        }, new Dictionary<string, string> { ["ID"] = "ID" });
        session.InsertRow("Tabelle1", new Dictionary<string, object?> { ["Name"] = "Äpfel", ["Preis"] = 2.49m, ["Datum"] = new DateTime(2026, 12, 5, 9, 30, 0) });
        session.InsertRow("Tabelle1", new Dictionary<string, object?> { ["Name"] = "Birnen", ["Preis"] = 3.10m });

        foreach (var name in new[] { "Neu.accdb", "Neu.mdb", "Neu.sqlite" })
        {
            var path = data.File(name);
            DocumentService.SaveAs(document, path);
            using var reopened = DocumentService.Open(path, n => new DataDocument(n));
            var rows = reopened.Session.ReadRows("Tabelle1", RowQuery.All, 0, 10);
            Assert.Equal(2, rows.Count);
            Assert.Equal("Äpfel", rows[0].Values[1]);
            Assert.Equal(2.49m, rows[0].Values[2]);
            Assert.Equal(new DateTime(2026, 12, 5, 9, 30, 0), rows[0].Values[3]);
            Assert.True(reopened.Session.TableOf("Tabelle1").Field("ID")!.IsAutoNumber);
            output.WriteLine($"{name}: {new FileInfo(path).Length} bytes, {reopened.Session.Format}");
            if (name.EndsWith(".mdb", StringComparison.Ordinal) && JetOracle.IsAvailable)
            {
                Assert.Contains("Äpfel|2,49", JetOracle.Run(path, "Query 'SELECT Name, Preis FROM Tabelle1 ORDER BY Name'").Replace("2.49", "2,49"));
                JetOracle.Compact(path);
            }
        }
    }
}
