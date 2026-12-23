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
    public async Task An_Access_file_of_the_Drive_is_changed_and_saved_there_with_everything_else_in_it()
    {
        using var data = new TestData();
        Assert.Equal("data", ThixDataApp.Definition.CloudAppId);
        Assert.Contains("data", MatCloud.Contract.Drive.DriveContract.GuestApps);
        var cloud = new ThixOffice.Core.Platform.SampleCloud { App = "data" };
        CloudService.HandlerForTests = () => cloud;
        try
        {
            await CloudService.ConnectAsync(ThixOffice.Core.Platform.SampleCloud.ServerUrl, ThixOffice.Core.Platform.SampleCloud.UserName, ThixOffice.Core.Platform.SampleCloud.Password, "TEST");
            var item = cloud.AddFile(null, "Kunden.mdb", AccessReaderTests.Fixture("jet4-types.mdb"));
            using var document = await DriveService.OpenAsync(item.Id, name => new DataDocument(name));
            document.Session.SetValue("Kunden", document.Session.RowIds("Kunden", RowQuery.All)[0], "Firma", "Aus der Ablage");
            Assert.True((await DriveService.SaveAsync(document)).IsUploaded);

            var read = AccessDatabase.Open(cloud.ContentOf(item.Id));
            Assert.Equal("Aus der Ablage", read.Tables.First(t => t.Name == "Kunden").ReadRows().First()[1]);
            Assert.Equal(10, read.Queries.Count);
            Assert.Single(read.Relationships);
        }
        finally
        {
            await CloudService.DisconnectAsync();
            CloudService.HandlerForTests = null;
        }
    }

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

[Collection("documents")]
public sealed class RelationshipFlowTests(ITestOutputHelper output)
{
    [Fact]
    public void New_and_removed_relationships_are_what_Jet_enforces()
    {
        using var data = new TestData();
        var path = data.File("Beziehungen.mdb");
        File.WriteAllBytes(path, AccessReaderTests.Fixture("jet4-types.mdb"));
        using var document = DocumentService.Open(path, name => new DataDocument(name));
        var session = document.Session;
        // a table of positions related to Bestellungen; the old relationship Kunden–Bestellungen goes
        session.CreateTable(new TableSchema("Positionen", [new FieldSchema("ID", FieldType.Long) { IsAutoNumber = true }, new FieldSchema("BestellNr", FieldType.Long), new FieldSchema("Menge", FieldType.Integer)])
        {
            Indexes = [new IndexSchema("PrimaryKey", [new IndexColumn("ID")], IsUnique: true, IsPrimary: true)],
        });
        session.InsertRow("Positionen", new Dictionary<string, object?> { ["BestellNr"] = 1L, ["Menge"] = 3L });
        session.SetRelationships([new RelationshipSchema("BestellungenPositionen", "Bestellungen", ["BestellNr"], "Positionen", ["BestellNr"], EnforceIntegrity: true, CascadeDeletes: true)]);
        DocumentService.Save(document);

        var read = AccessDatabase.Open(File.ReadAllBytes(path));
        var relationship = Assert.Single(read.Relationships);
        Assert.Equal("BestellungenPositionen", relationship.Name);
        Assert.True(relationship.CascadeDeletes);

        // the document reads its saved file as the base of the next save
        using var reopened = DocumentService.Open(path, name => new DataDocument(name));
        Assert.Single(reopened.Session.Schema.Relationships);

        if (!JetOracle.IsAvailable)
        {
            return;
        }

        var jet = JetOracle.Run(path, """
            try { [void]$db.Execute("INSERT INTO Positionen (BestellNr, Menge) VALUES (999, 1)"); 'NEW-NOT-ENFORCED' } catch { if ($_.Exception.Message -like '*related record is required*') { 'NEW-ENFORCED' } else { 'NEW: ' + $_.Exception.Message } }
            try { [void]$db.Execute("INSERT INTO Positionen (BestellNr, Menge) VALUES (1, 2)"); 'VALID-OK' } catch { 'VALID: ' + $_.Exception.Message }
            try { [void]$db.Execute("INSERT INTO Bestellungen (KundenNr, Betrag) VALUES (999, 1)"); 'OLD-GONE' } catch { 'OLD-STILL-ENFORCED: ' + $_.Exception.Message }
            [void]$db.Execute("DELETE FROM Bestellungen WHERE BestellNr = 1")
            Query 'SELECT Count(*) FROM Positionen'
            """);
        output.WriteLine(jet);
        var lines = jet.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["NEW-ENFORCED", "VALID-OK", "OLD-GONE", "0"], lines);
        JetOracle.Compact(path);
    }
}

/// <summary>What a save cannot keep is named before it happens (the editor asks with this list).</summary>
[Collection("documents")]
public sealed class SaveLossTests
{
    internal static ThixOffice.Core.Models.DocumentType TypeOf(string extension) => ThixDataApp.Definition.SupportedTypes.First(t => t.Extension == extension);

    [Fact]
    public void Only_queries_Access_cannot_store_are_named_before_saving()
    {
        using var data = new TestData();
        var path = data.File("Abfragen.mdb");
        File.WriteAllBytes(path, AccessReaderTests.Fixture("jet4-types.mdb"));
        using var document = DocumentService.Open(path, name => new DataDocument(name));
        var session = document.Session;
        Assert.Empty(document.SaveLosses(TypeOf(".mdb")));

        // new, deleted, renamed: all of it goes into the file
        session.SaveQuery(new QuerySchema("NeueAbfrage", "SELECT Firma FROM Kunden"));
        session.DeleteQuery("AlteLoeschen");
        session.RenameQuery("AlleKunden", "Alle Kunden");
        Assert.Empty(document.SaveLosses(TypeOf(".mdb")));

        // SQL Access cannot store as a query: a new one stays out, a changed one keeps its old version
        session.SaveQuery(new QuerySchema("Einseitig", "SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON Bestellungen.Betrag > 5"));
        session.SaveQuery(session.Schema.Query("OhneBestellung")! with { Sql = "SELECT Firma FROM Kunden; SELECT Ort FROM Kunden" }, "OhneBestellung");
        var losses = document.SaveLosses(TypeOf(".mdb"));
        Assert.Equal(2, losses.Count);
        Assert.StartsWith("Abfrage „OhneBestellung“ – die Datei behält ihren alten Stand:", losses[0]);
        Assert.StartsWith("Abfrage „Einseitig“ fehlt in der Datei:", losses[1]);

        // another Access version starts from an empty file: the queries go along, the same two cannot
        Assert.Equal(2, document.SaveLosses(TypeOf(".accdb")).Count);

        // SQLite keeps what it can run as views
        Assert.NotEmpty(document.SaveLosses(TypeOf(".sqlite")));
    }
}

/// <summary>Saved queries made, changed, renamed and deleted in ThixData, saved into the Access file, opened again and run by Jet.</summary>
[Collection("documents")]
public sealed class QueryFlowTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(".mdb")]
    [InlineData(".accdb")]
    public void Queries_saved_into_an_Access_file_open_again_and_run(string extension)
    {
        using var data = new TestData();
        var path = data.File("Abfragen.mdb");
        File.WriteAllBytes(path, AccessReaderTests.Fixture("jet4-types.mdb"));
        var document = DocumentService.Open(path, name => new DataDocument(name));
        var session = document.Session;
        session.SaveQuery(new QuerySchema("Kölner Kunden", "SELECT Firma, Ort FROM Kunden WHERE Ort Like 'K*' ORDER BY Firma"));
        session.SaveQuery(new QuerySchema("Umsatz je Kunde",
            "SELECT Kunden.Firma, Sum(Bestellungen.Betrag) AS Summe\r\nFROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr\r\nGROUP BY Kunden.Firma\r\nORDER BY Sum(Bestellungen.Betrag) DESC"));
        session.SaveQuery(new QuerySchema("Ab Datum", "PARAMETERS [Ab wann] DateTime; SELECT Betrag FROM Bestellungen WHERE Bestelldatum >= [Ab wann] ORDER BY Betrag"));
        session.DeleteQuery("AlteLoeschen");
        session.RenameQuery("AlleKunden", "Alle Kunden");
        session.SaveQuery(session.Schema.Query("OhneBestellung")! with { Sql = "SELECT Firma FROM Kunden WHERE Stammkunde = False ORDER BY Firma" }, "OhneBestellung");
        var names = session.Schema.Queries.Select(q => q.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (extension == ".accdb")
        {
            path = Path.ChangeExtension(path, ".accdb");
            DocumentService.SaveAs(document, path);
        }
        else
        {
            DocumentService.Save(document);
        }

        document.Dispose();
        Assert.Equal(names, AccessDatabase.Open(File.ReadAllBytes(path)).Queries.Where(q => !q.IsHidden).Select(q => q.Name));

        // opened again: the queries are there and run in ThixData; a second save leaves them as they are
        using var reopened = DocumentService.Open(path, name => new DataDocument(name));
        Assert.Equal(names, reopened.Session.Schema.Queries.Select(q => q.Name).Order(StringComparer.OrdinalIgnoreCase));
        var cologne = reopened.Session.RunQuery("Kölner Kunden");
        Assert.Equal(["Grünwerk Gartenbau|Köln"], cologne.Rows.Select(r => $"{r[0]}|{r[1]}"));
        Assert.Equal(["Müller & Söhne KG", "Nordlicht Reisen GmbH"], reopened.Session.RunQuery("Umsatz je Kunde").Rows.Take(2).Select(r => (string)r[0]!));
        var bytes = File.ReadAllBytes(path);
        reopened.Session.InsertRow("Leer", new Dictionary<string, object?> { ["Name"] = "x" });
        DocumentService.Save(reopened);
        static string Rows(byte[] file) => string.Join("\n", AccessQueries.Rows(AccessDatabase.Open(file).SystemTable("MSysQueries")!.Value.Rows)
            .Select(r => $"{r.ObjectId}|{r.Attribute}|{r.Expression}|{r.Flag}|{r.Name1}|{r.Name2}|{r.Order}").Order(StringComparer.Ordinal));
        Assert.Equal(Rows(bytes), Rows(File.ReadAllBytes(path)));

        if (extension != ".mdb" || !JetOracle.IsAvailable)
        {
            return;
        }

        // ADO runs every saved query in ANSI-92 mode (% as wildcard, also Jet's own): Like 'K*' is run through DAO, as Access runs it
        var jet = JetOracle.Run(path, """
            $dao = (New-Object -ComObject DAO.DBEngine.36).OpenDatabase($db.Properties.Item('Data Source').Value)
            $rs = $dao.OpenRecordset('Kölner Kunden')
            while (-not $rs.EOF) { $rs.Fields.Item('Firma').Value + '|' + $rs.Fields.Item('Ort').Value; $rs.MoveNext() }
            $rs.Close()
            $dao.Close()
            Query 'SELECT Count(*) FROM [Alle Kunden]'
            Query 'SELECT * FROM OhneBestellung'
            Query 'EXECUTE [Ab Datum] #11/1/2026#'
            """);
        output.WriteLine(jet);
        var lines = jet.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["Grünwerk Gartenbau|Köln", "5", "Café Kranich", "Grünwerk Gartenbau", "75", "999.99"], lines);
        JetOracle.Compact(path);
    }
}
