using ThixData.Access;
using Xunit.Abstractions;

namespace ThixData.Core.Tests;

/// <summary>Access files written by ThixData.Access, read again by it and judged by Jet 4.0 itself.</summary>
public sealed class AccessWriterTests(ITestOutputHelper output)
{
    private static AccessTableDefinition DefinitionOf(AccessTable table) => new(table.Name,
        table.Columns.Select(c => new AccessColumnDefinition(c.Name, c.Type)
        {
            Length = c.Type == AccessType.Text ? c.TextLength : c.Length,
            Precision = c.Precision,
            Scale = c.Scale,
            IsAutoNumber = c.IsAutoNumber,
            IsHyperlink = c.IsHyperlink,
            Properties = c.Properties,
            Source = c,
        }).ToList(),
        table.Indexes.Where(i => !i.IsForeignKey).Select(i => new AccessIndexDefinition(i.Name, i.Columns, i.IsPrimaryKey, i.IsUnique, i.IgnoreNulls)).ToList())
    {
        Properties = table.Properties,
        LastAutoNumber = table.LastAutoNumber,
        Source = table,
    };

    private static string Folder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "thixdata-writer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    [Fact]
    public void Every_table_written_again_reads_the_same_and_Jet_accepts_it()
    {
        var original = AccessReaderTests.Fixture("jet4-types.mdb");
        var editor = new AccessEditor(original);
        foreach (var table in editor.Database.Tables)
        {
            editor.WriteTable(DefinitionOf(table), table.ReadRows().ToList());
        }

        var written = editor.Commit();
        var before = AccessDatabase.Open(original);
        var after = AccessDatabase.Open(written);
        Assert.Equal(before.Tables.Select(t => t.Name), after.Tables.Select(t => t.Name));
        foreach (var (a, b) in before.Tables.Zip(after.Tables))
        {
            Assert.Equal(a.Columns.Select(c => (c.Name, c.Type, c.Length)), b.Columns.Select(c => (c.Name, c.Type, c.Length)));
            Assert.Equal(a.Indexes.Select(i => i.ToString()), b.Indexes.Select(i => i.ToString()));
            var rowsA = a.ReadRows().ToList();
            var rowsB = b.ReadRows().ToList();
            Assert.Equal(rowsA.Count, rowsB.Count);
            for (var index = 0; index < rowsA.Count; index++)
            {
                Assert.Equal(rowsA[index].Select(Show), rowsB[index].Select(Show));
            }

            Assert.Equal(a.Description, b.Description);
            Assert.Equal(a.Columns.Select(c => c.Description), b.Columns.Select(c => c.Description));
        }

        Assert.Equal(before.Queries.Select(q => q.Sql), after.Queries.Select(q => q.Sql));
        Assert.Equal(before.Relationships.Count, after.Relationships.Count);

        if (!JetOracle.IsAvailable)
        {
            return;
        }

        var folder = Folder();
        var path = Path.Combine(folder, "written.mdb");
        File.WriteAllBytes(path, written);
        var jet = JetOracle.Run(path, """
            Query 'SELECT Count(*) FROM Kunden'
            Query 'SELECT Firma, Ort FROM Kunden WHERE Ort = ''Köln'''
            Query 'SELECT Firma FROM Kunden ORDER BY Firma'
            Query 'SELECT KundenNr FROM Kunden WHERE KundenNr = 3'
            Query 'SELECT Count(*) FROM Typen'
            Query 'SELECT Len(Langtext), Klein, Kurz, Lang FROM Typen WHERE ID = 1'
            Query 'SELECT Count(*) FROM Bestellungen WHERE KundenNr = 1'
            [void]$db.Execute("INSERT INTO Kunden (Firma, Ort) VALUES ('Neu GmbH', 'Berlin')")
            Query 'SELECT Max(KundenNr) FROM Kunden'
            [void]$db.Execute("DELETE FROM Kunden WHERE Firma = 'Neu GmbH'")
            """);
        output.WriteLine(jet);
        var lines = jet.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("5", lines[0]);
        Assert.Equal("Grünwerk Gartenbau|Köln", lines[1]);
        Assert.Equal(["Bäckerei Sonnenschein", "Café Kranich", "Grünwerk Gartenbau", "Müller & Söhne KG", "Nordlicht Reisen GmbH"], lines[2..7]);
        Assert.Equal("3", lines[7]);
        Assert.Equal("3", lines[8]);
        Assert.StartsWith("6", lines[^1]); // the AutoWert went on after 5
        JetOracle.Compact(path);
    }

    private static string Show(object? value) => value switch
    {
        null => "NULL",
        byte[] bytes => Convert.ToHexString(bytes),
        DateTime date => date.ToString("O"),
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
    };
}

public sealed class AccessWriterChangeTests(ITestOutputHelper output)
{
    private static string Write(byte[] bytes, string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "thixdata-writer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static AccessColumnDefinition Column(string name, AccessType type, int length = 255) => new(name, type) { Length = length };

    [Fact]
    public void A_new_table_with_many_rows_a_changed_and_a_dropped_one_are_what_Jet_reads()
    {
        var editor = new AccessEditor(AccessReaderTests.Fixture("jet4-types.mdb"));
        var customers = editor.Database.Tables.First(t => t.Name == "Kunden");
        var empty = editor.Database.Tables.First(t => t.Name == "Leer");

        // a new table: 3000 rows over many data pages, a text index of several levels, a memo now and then
        var columns = new List<AccessColumnDefinition>
        {
            new("ID", AccessType.Long) { IsAutoNumber = true },
            Column("Name", AccessType.Text, 100),
            new("Betrag", AccessType.Money),
            new("Datum", AccessType.DateTime),
            new("Aktiv", AccessType.Boolean),
            new("Notiz", AccessType.Memo),
        };
        var rows = Enumerable.Range(1, 3000).Select(i => new object?[]
        {
            i, $"Eintrag {i:D5} – Ä{i % 7}", (decimal)i * 1.25m, new DateTime(2026, 1, 1).AddDays(i % 365), i % 2 == 0, i % 50 == 0 ? new string('x', 5000) : null,
        }).ToList();
        editor.WriteTable(new AccessTableDefinition("Neue Tabelle", columns,
            [new AccessIndexDefinition("PrimaryKey", [("ID", false)], IsPrimaryKey: true), new AccessIndexDefinition("Name", [("Name", false)])]), rows);

        // Kunden with a new field and its rows changed
        var changed = customers.Columns.Select(c => new AccessColumnDefinition(c.Name, c.Type)
        {
            Length = c.Type == AccessType.Text ? c.TextLength : c.Length,
            IsAutoNumber = c.IsAutoNumber,
            Properties = c.Properties,
            Source = c,
        }).Append(Column("Land", AccessType.Text, 30)).ToList();
        var customerRows = customers.ReadRows().Select(r => r.Append((object?)"DE").ToArray()).ToList();
        customerRows[0][1] = "Nordlicht Reisen AG";
        editor.WriteTable(new AccessTableDefinition("Kunden", changed, customers.Indexes.Where(i => !i.IsForeignKey)
            .Select(i => new AccessIndexDefinition(i.Name, i.Columns, i.IsPrimaryKey, i.IsUnique, i.IgnoreNulls)).ToList()) { Source = customers, LastAutoNumber = customers.LastAutoNumber }, customerRows);
        editor.DropTable(empty.Name);
        var written = editor.Commit();

        var read = AccessDatabase.Open(written);
        Assert.Equal(["Bestellungen", "Kunden", "Neue Tabelle", "Typen"], read.Tables.Select(t => t.Name));
        var table = read.Tables.First(t => t.Name == "Neue Tabelle");
        var back = table.ReadRows().ToList();
        Assert.Equal(3000, back.Count);
        Assert.Equal("Eintrag 00050 – Ä1", back[49][1]);
        Assert.Equal(5000, ((string)back[49][5]!).Length);
        Assert.Single(read.Relationships);
        Assert.Equal("DE", read.Tables.First(t => t.Name == "Kunden").ReadRows().First()[9]);

        if (!JetOracle.IsAvailable)
        {
            return;
        }

        var path = Write(written, "changed.mdb");
        var jet = JetOracle.Run(path, """
            Query 'SELECT Count(*) FROM [Neue Tabelle]'
            Query 'SELECT ID, Betrag FROM [Neue Tabelle] WHERE Name = ''Eintrag 02500 – Ä1'''
            Query 'SELECT TOP 3 Name FROM [Neue Tabelle] ORDER BY Name DESC'
            Query 'SELECT Len(Notiz) FROM [Neue Tabelle] WHERE ID = 100'
            Query 'SELECT Firma, Land FROM Kunden WHERE KundenNr = 1'
            $catalog = New-Object -ComObject ADOX.Catalog
            $catalog.ActiveConnection = $db.ConnectionString
            ($catalog.Tables | Where-Object { $_.Type -eq 'TABLE' } | ForEach-Object { $_.Name } | Sort-Object) -join ','
            [void]$db.Execute("INSERT INTO [Neue Tabelle] (Name, Aktiv) VALUES ('Danach', True)")
            Query 'SELECT ID FROM [Neue Tabelle] WHERE Name = ''Danach'''
            try { [void]$db.Execute("INSERT INTO Bestellungen (KundenNr, Betrag) VALUES (999, 1)"); 'FK-NOT-ENFORCED' } catch { 'FK-ENFORCED' }
            [void]$db.Execute("DELETE FROM Kunden WHERE KundenNr = 2")
            Query 'SELECT Count(*) FROM Bestellungen WHERE KundenNr = 2'
            """);
        output.WriteLine(jet);
        var lines = jet.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("3000", lines[0]);
        Assert.Equal("2500|3125", lines[1]);
        Assert.Equal(["Eintrag 03000 – Ä4", "Eintrag 02999 – Ä3", "Eintrag 02998 – Ä2"], lines[2..5]);
        Assert.Equal("5000", lines[5]);
        Assert.Equal("Nordlicht Reisen AG|DE", lines[6]);
        Assert.Equal("Bestellungen,Kunden,Neue Tabelle,Typen", lines[7]);
        Assert.Equal("3001", lines[8]);
        Assert.Equal("FK-ENFORCED", lines[9]);
        Assert.Equal("0", lines[10]); // Löschweitergabe
        JetOracle.Compact(path);
    }
}
