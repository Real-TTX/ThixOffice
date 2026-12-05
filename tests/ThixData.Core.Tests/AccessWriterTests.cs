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
