using Microsoft.Data.Sqlite;
using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Formats;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Business;
using ThixOffice.Core.Models;

namespace ThixData.Core.Tests;

/// <summary>The working copy and the session without any file format: Access SQL, undo, design changes, German input, CSV, and SQLite files.</summary>
[Collection("documents")]
public sealed class SessionTests
{
    /// <summary>Kunden (5) and Bestellungen (8) in a new database (Access format: dates as OLE serials, Access SQL).</summary>
    private static DataDocument Sample()
    {
        var document = new DataDocument("Datenbank1");
        var session = document.Session;
        session.DeleteTable("Tabelle1");
        session.CreateTable(new TableSchema("Kunden",
        [
            new FieldSchema("ID", FieldType.Long) { IsAutoNumber = true },
            new FieldSchema("Firma", FieldType.ShortText) { Size = 60 },
            new FieldSchema("Ort", FieldType.ShortText) { Size = 40 },
            new FieldSchema("Umsatz", FieldType.Currency),
            new FieldSchema("Aktiv", FieldType.YesNo),
        ])
        {
            Indexes = [new IndexSchema("PrimaryKey", [new IndexColumn("ID")], IsUnique: true, IsPrimary: true)],
        });
        session.CreateTable(new TableSchema("Bestellungen",
        [
            new FieldSchema("Nr", FieldType.Long) { IsAutoNumber = true },
            new FieldSchema("Kunde", FieldType.Long),
            new FieldSchema("Betrag", FieldType.Currency),
            new FieldSchema("Datum", FieldType.DateTime),
        ])
        {
            Indexes = [new IndexSchema("PrimaryKey", [new IndexColumn("Nr")], IsUnique: true, IsPrimary: true)],
        });
        (string Firma, string? Ort, decimal Umsatz, bool Aktiv)[] customers =
        [
            ("Müller GmbH", "Köln", 1200m, true),
            ("Meyer & Söhne", "Berlin", 800m, true),
            ("Schulz AG", "Köln", 4500.50m, false),
            ("Mahlke KG", null, 0m, true),
            ("Zander OHG", "Hamburg", 99.99m, true),
        ];
        foreach (var (firma, ort, umsatz, aktiv) in customers)
        {
            session.InsertRow("Kunden", new Dictionary<string, object?> { ["Firma"] = firma, ["Ort"] = ort, ["Umsatz"] = umsatz, ["Aktiv"] = aktiv });
        }

        (long Kunde, decimal Betrag, DateTime Datum)[] orders =
        [
            (1, 100m, new DateTime(2026, 11, 3)), (1, 250m, new DateTime(2026, 12, 1)), (2, 80m, new DateTime(2025, 12, 24)), (3, 1000m, new DateTime(2026, 12, 5)),
            (3, 20m, new DateTime(2026, 1, 15)), (5, 99.99m, new DateTime(2026, 12, 6, 14, 30, 0)), (5, 5m, new DateTime(2025, 6, 1)), (2, 40m, new DateTime(2026, 2, 2)),
        ];
        foreach (var (kunde, betrag, datum) in orders)
        {
            session.InsertRow("Bestellungen", new Dictionary<string, object?> { ["Kunde"] = kunde, ["Betrag"] = betrag, ["Datum"] = datum });
        }

        session.ClearUndo();
        return document;
    }

    private static List<string> Column(QueryResult result, int column = 0) => result.Rows.Select(r => Convert.ToString(r[column], FieldValues.Culture) ?? "NULL").ToList();

    [Fact]
    public void Access_SQL_runs_with_Access_wildcards_functions_dates_and_text_without_case()
    {
        using var data = new TestData();
        using var document = Sample();
        var session = document.Session;

        Assert.Equal(["Mahlke KG", "Meyer & Söhne", "Müller GmbH"], Column(session.Run("SELECT Firma FROM Kunden WHERE Firma LIKE 'M*' ORDER BY Firma")));
        Assert.Equal(["Meyer & Söhne"], Column(session.Run("SELECT Firma FROM Kunden WHERE Firma LIKE 'Me?er*'")));
        Assert.Equal(["Müller GmbH", "Schulz AG"], Column(session.Run("SELECT Firma FROM Kunden WHERE Ort = 'köln' ORDER BY Firma")));

        var row = session.Run("SELECT Firma & ' (' & Nz(Ort, '-') & ')' AS Name, IIf(Aktiv, 'ja', 'nein') AS A, Len(Firma) AS L FROM Kunden WHERE ID = 4").Rows.Single();
        Assert.Equal("Mahlke KG (-)", row[0]);
        Assert.Equal("ja", row[1]);
        Assert.Equal(9L, Convert.ToInt64(row[2], FieldValues.Culture));

        Assert.Equal(["5"], Column(session.Run("SELECT Count(*) FROM Bestellungen WHERE Datum >= #12/1/2026# OR Datum < #1/1/2026#")));
        Assert.Equal(["06.12.2026"], Column(session.Run("SELECT Format(Datum, 'dd.mm.yyyy') FROM Bestellungen WHERE Betrag = 99.99")));
        Assert.Equal(["2026"], Column(session.Run("SELECT Year(DateAdd('m', 1, Datum)) FROM Bestellungen WHERE Nr = 1")));

        var sums = session.Run("SELECT Kunden.Firma, Sum(Bestellungen.Betrag) AS Summe FROM Kunden INNER JOIN Bestellungen ON Kunden.ID = Bestellungen.Kunde GROUP BY Kunden.Firma HAVING Sum(Bestellungen.Betrag) > 100 ORDER BY Sum(Bestellungen.Betrag) DESC");
        Assert.Equal(["Schulz AG", "Müller GmbH", "Meyer & Söhne", "Zander OHG"], Column(sums));
        Assert.Equal(1020m, Convert.ToDecimal(sums.Rows[0][1], FieldValues.Culture));
    }

    [Fact]
    public void Crosstabs_parameters_and_action_queries_work_and_an_action_is_one_undo_step()
    {
        using var data = new TestData();
        using var document = Sample();
        var session = document.Session;

        var crosstab = session.Run("TRANSFORM Sum(Betrag) AS S SELECT Kunde FROM Bestellungen GROUP BY Kunde PIVOT Year(Datum)");
        Assert.Equal(QueryKind.Crosstab, crosstab.Kind);
        Assert.Equal(["Kunde", "2025", "2026"], crosstab.Columns.Select(c => c.Name).ToArray());
        Assert.Equal(4, crosstab.Rows.Count);

        const string byPlace = "PARAMETERS [Welcher Ort] Text ( 255 ); SELECT Firma FROM Kunden WHERE Ort = [Welcher Ort] ORDER BY Firma";
        Assert.Equal(["Welcher Ort"], session.DeclaredParameters(byPlace));
        Assert.Equal(["Müller GmbH", "Schulz AG"], Column(session.Run(byPlace, new Dictionary<string, object?> { ["Welcher Ort"] = "Köln" })));
        var missing = Assert.Throws<ParameterRequiredException>(() => session.Run("SELECT Firma FROM Kunden WHERE Ort = [Stadt]"));
        Assert.Equal("Stadt", missing.Name);

        var update = session.Run("UPDATE Kunden SET Umsatz = Umsatz * 2 WHERE Ort = 'Köln'");
        Assert.Equal(2, update.AffectedRows);
        Assert.Equal(["2400", "9001"], Column(session.Run("SELECT Umsatz FROM Kunden WHERE Ort = 'Köln' ORDER BY ID")));
        session.Undo();
        Assert.Equal(["1200", "4500,5"], Column(session.Run("SELECT Umsatz FROM Kunden WHERE Ort = 'Köln' ORDER BY ID")));

        session.Run("SELECT * INTO Archiv FROM Bestellungen WHERE Betrag >= 100");
        Assert.NotNull(session.Schema.Tables.FirstOrDefault(t => t.Name == "Archiv"));
        Assert.Equal(3, session.CountRows("Archiv", RowQuery.All));
        session.Undo();
        Assert.Null(session.Schema.Tables.FirstOrDefault(t => t.Name == "Archiv"));
        session.Redo();
        Assert.Equal(3, session.CountRows("Archiv", RowQuery.All));

        var delete = session.Run("DELETE FROM Bestellungen WHERE Datum < #1/1/2026#");
        Assert.Equal(2, delete.AffectedRows);
        session.Undo();
        Assert.Equal(8, session.CountRows("Bestellungen", RowQuery.All));
    }

    [Fact]
    public void Edits_and_design_changes_undo_and_redo()
    {
        using var data = new TestData();
        using var document = Sample();
        var session = document.Session;
        var ids = session.RowIds("Kunden", RowQuery.All);

        session.SetValue("Kunden", ids[0], "Firma", "Müller & Co. GmbH");
        var added = session.InsertRow("Kunden", new Dictionary<string, object?> { ["Firma"] = "Neu" });
        session.DeleteRows("Kunden", [ids[1], ids[2]]);
        Assert.Equal(4, session.CountRows("Kunden", RowQuery.All));
        session.Undo();
        session.Undo();
        Assert.Equal(5, session.CountRows("Kunden", RowQuery.All));
        session.Undo();
        Assert.Equal("Müller GmbH", session.ReadRow("Kunden", ids[0])!.Values[1]);
        session.Redo();
        Assert.Equal("Müller & Co. GmbH", session.ReadRow("Kunden", ids[0])!.Values[1]);
        session.Redo();
        Assert.NotNull(session.ReadRow("Kunden", added));

        // a field renamed and one added: the values move with the field; undo gives the old design and its values back
        var table = session.TableOf("Kunden");
        var changed = table with
        {
            Fields = [.. table.Fields.Select(f => f.Name == "Ort" ? f with { Name = "Stadt" } : f), new FieldSchema("Notiz", FieldType.LongText)],
        };
        var sources = table.Fields.ToDictionary(f => f.Name == "Ort" ? "Stadt" : f.Name, f => f.Name);
        session.ChangeTable("Kunden", changed, sources);
        Assert.Equal(["Müller & Co. GmbH|Köln"], Column(session.Run("SELECT Firma & '|' & Stadt FROM Kunden WHERE ID = 1")));
        session.Undo();
        Assert.Equal("Ort", session.TableOf("Kunden").Fields[2].Name);
        Assert.Equal(["Köln"], Column(session.Run("SELECT Ort FROM Kunden WHERE ID = 1")));

        session.RenameTable("Kunden", "Adressen");
        Assert.Equal(6, session.CountRows("Adressen", RowQuery.All));
        session.Undo();
        Assert.Equal(6, session.CountRows("Kunden", RowQuery.All));
    }

    [Fact]
    public void German_input_is_read_and_shown_like_Access()
    {
        var currency = new FieldSchema("Preis", FieldType.Currency);
        var date = new FieldSchema("Datum", FieldType.DateTime);
        var yesNo = new FieldSchema("Aktiv", FieldType.YesNo);
        var number = new FieldSchema("Wert", FieldType.Double);
        var whole = new FieldSchema("Menge", FieldType.Integer);

        Assert.Equal(1234.56m, FieldValues.Parse(currency, "1.234,56 €"));
        Assert.Equal(1234.56m, FieldValues.Parse(currency, "1234,56"));
        Assert.Equal(new DateTime(2026, 12, 6), FieldValues.Parse(date, "6.12.26"));
        Assert.Equal(new DateTime(2026, 12, 6, 14, 30, 0), FieldValues.Parse(date, "06.12.2026 14:30"));
        Assert.Throws<BusinessException>(() => FieldValues.Parse(date, "31.02.2026"));
        Assert.Equal(true, FieldValues.Parse(yesNo, "Ja"));
        Assert.Equal(false, FieldValues.Parse(yesNo, "nein"));
        Assert.Equal(3.5, FieldValues.Parse(number, "3,5"));
        Assert.Throws<BusinessException>(() => FieldValues.Parse(whole, "40000"));
        Assert.Throws<BusinessException>(() => FieldValues.Parse(whole, "zwölf"));
        Assert.Null(FieldValues.Parse(number, "  "));

        Assert.Equal("1.234,56 €", FieldValues.Format(currency, 1234.56m));
        Assert.Equal("06.12.2026", FieldValues.Format(date, new DateTime(2026, 12, 6)));
        Assert.Equal("06.12.2026 14:30:00", FieldValues.Format(date, new DateTime(2026, 12, 6, 14, 30, 0)));
    }

    [Fact]
    public void CSV_exports_and_imports_with_semicolons_quotes_and_umlauts()
    {
        using var data = new TestData();
        using var document = Sample();
        var session = document.Session;
        var table = session.TableOf("Kunden");
        var rows = session.ReadRows("Kunden", RowQuery.All, 0, 100).Select(r => r.Values).ToList();
        rows.Add([99L, "Komma, \"Zitat\"; Semikolon", "Zeilen\numbruch", 1.5m, false]);
        var csv = DataCsv.Export(table.Fields, rows);
        Assert.Equal(0xEF, csv[0]); // UTF-8 with BOM, as German Excel reads it

        var name = DataCsv.Import(session, csv, "Import");
        Assert.Equal(6, session.CountRows(name, RowQuery.All));
        var imported = session.Run($"SELECT Firma, Ort FROM [{name}] WHERE Firma LIKE 'Komma*'").Rows.Single();
        Assert.Equal("Komma, \"Zitat\"; Semikolon", imported[0]);
        Assert.Equal("Zeilen\numbruch", imported[1]);
        Assert.Equal(["Müller GmbH"], Column(session.Run($"SELECT Firma FROM [{name}] WHERE Ort = 'Köln' AND Firma LIKE 'Mü*'")));
        Assert.Equal(';', DataCsv.DetectSeparator("a;b;c\n1;2;3"));
        Assert.Equal('\t', DataCsv.DetectSeparator("a\tb\n1\t2"));
    }

    [Fact]
    public void A_SQLite_file_of_another_program_opens_changes_and_stays_a_valid_SQLite_file()
    {
        using var data = new TestData();
        var path = data.File("fremd.sqlite");
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                PRAGMA foreign_keys = ON;
                CREATE TABLE artist (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, born DATE, rating REAL DEFAULT 2.5);
                CREATE TABLE album (id INTEGER PRIMARY KEY, artist_id INTEGER NOT NULL REFERENCES artist(id) ON DELETE CASCADE, title TEXT, cover BLOB, price NUMERIC(10,2));
                CREATE INDEX album_artist ON album(artist_id);
                CREATE UNIQUE INDEX artist_name ON artist(name COLLATE NOCASE);
                CREATE VIEW albums_by_artist AS SELECT artist.name, album.title FROM artist JOIN album ON album.artist_id = artist.id;
                INSERT INTO artist (name, born) VALUES ('Nina Hagen', '1955-03-11'), ('Kraftwerk', NULL);
                INSERT INTO album (artist_id, title, cover, price) VALUES (1, 'Nunsexmonkrock', x'01020304', 12.99), (2, 'Autobahn', NULL, 9.5), (2, 'Computerwelt', NULL, 10);
                """;
            command.ExecuteNonQuery();
        }

        using (var document = DocumentService.Open(path, name => new DataDocument(name)))
        {
            var session = document.Session;
            Assert.Equal(DatabaseFormat.Sqlite, session.Format);
            Assert.Equal(["album", "artist"], session.Schema.Tables.Select(t => t.Name).Order().ToArray());
            var relationship = Assert.Single(session.Schema.Relationships);
            Assert.Equal(("artist", "album"), (relationship.PrimaryTable, relationship.ForeignTable));
            Assert.Contains(session.Schema.Queries, q => q.Name == "albums_by_artist");
            Assert.Equal(3, session.Run("SELECT * FROM albums_by_artist").Rows.Count);

            var artist = session.TableOf("artist");
            Assert.True(artist.Field("id")!.IsAutoNumber);
            Assert.Equal(FieldType.DateTime, artist.Field("born")!.Type);
            var first = session.RowIds("artist", RowQuery.All)[0];
            session.SetValue("artist", first, "name", "Nina Hagen Band");
            session.InsertRow("album", new Dictionary<string, object?> { ["artist_id"] = 1L, ["title"] = "Angstlos", ["price"] = 11m });
            Assert.Throws<BusinessException>(() => session.InsertRow("album", new Dictionary<string, object?> { ["artist_id"] = 99L, ["title"] = "Gibt es nicht" }));
            DocumentService.Save(document);
        }

        using (var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False"))
        {
            connection.Open();
            string Scalar(string sql)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                return command.ExecuteScalar() is { } value and not DBNull ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)! : "NULL";
            }

            Assert.Equal("ok", Scalar("PRAGMA integrity_check"));
            Assert.Equal("NULL", Scalar("PRAGMA foreign_key_check"));
            Assert.Equal("Nina Hagen Band", Scalar("SELECT name FROM artist WHERE id = 1"));
            Assert.Equal("1955-03-11", Scalar("SELECT born FROM artist WHERE id = 1"));
            Assert.Equal("4", Scalar("SELECT count(*) FROM albums_by_artist"));
            Assert.Equal("1", Scalar("SELECT count(*) FROM sqlite_schema WHERE type = 'index' AND name = 'artist_name'"));
            Assert.Contains("ON DELETE CASCADE", Scalar("SELECT sql FROM sqlite_schema WHERE name = 'album'"), StringComparison.OrdinalIgnoreCase);
        }
    }
}
