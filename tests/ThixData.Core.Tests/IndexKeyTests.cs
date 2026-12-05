using System.Globalization;
using ThixData.Access;
using Xunit.Abstractions;

namespace ThixData.Core.Tests;

/// <summary>
/// The index keys ThixData writes against the keys Jet 4.0 itself puts on its index pages: Jet makes a table with an ascending and a descending
/// index over every indexable type, fills it with edge values (negative, zero, NULL, extremes, umlauts, case), and the keys read from Jet's
/// leaf pages must be exactly the keys of IndexKeys for the same rows.
/// </summary>
[Collection("documents")]
public sealed class IndexKeyTests(ITestOutputHelper output)
{
    private static readonly (string Name, string SqlType, string[] Values)[] Columns =
    [
        ("B", "BYTE", ["0", "1", "127", "128", "255", "NULL"]),
        ("I", "SHORT", ["0", "1", "-1", "32767", "-32768", "NULL"]),
        ("L", "LONG", ["0", "1", "-1", "2147483647", "-2147483648", "NULL"]),
        ("C", "CURRENCY", ["0", "1.5", "-1.5", "922337203685477.5807", "-922337203685477.5808", "NULL"]),
        ("S", "SINGLE", ["0", "1.5", "-1.5", "3.4E+38", "-1E-30", "NULL"]),
        ("D", "DOUBLE", ["0", "1.5", "-1.5", "1E+300", "-1E-300", "NULL"]),
        ("T", "DATETIME", ["#1899-12-30#", "#1900-01-01 06:00#", "#1800-05-17 18:30#", "#2026-12-06 13:45:10#", "#9999-12-31#", "NULL"]),
        ("N", "DECIMAL(18,2)", ["0", "1.5", "-2.25", "9999999999999999.99", "-9999999999999999.99", "NULL"]),
        ("X", "TEXT(80)", ["'Köln'", "'köln'", "'Straße'", "'  Leer vorne'", "''", "NULL", "'Zürich 2. Etage – €'", "'ÆØÅ æøå ŒœŸ'", "'a-b_c.d/e'", "'1000'", "'Ünïcödé ñ ç'"]),
        ("Y", "BIT", ["0", "-1"]),
    ];

    [Fact]
    public void Every_key_is_what_Jet_writes()
    {
        if (!JetOracle.IsAvailable)
        {
            return;
        }

        using var data = new TestData();
        var path = data.File("keys.mdb");
        File.WriteAllBytes(path, AccessEditor.CreateEmpty(AccessFormat.Jet4));
        var rows = Columns.Max(c => c.Values.Length);
        var script = new List<string>
        {
            $"[void]$db.Execute(\"CREATE TABLE K (ID COUNTER PRIMARY KEY, {string.Join(", ", Columns.Select(c => c.Name + " " + c.SqlType))})\")",
        };
        foreach (var (name, _, _) in Columns)
        {
            script.Add($"[void]$db.Execute(\"CREATE INDEX {name}A ON K ({name})\")");
            script.Add($"[void]$db.Execute(\"CREATE INDEX {name}D ON K ({name} DESC)\")");
        }

        for (var row = 0; row < rows; row++)
        {
            var values = Columns.Select(c => c.Values[row % c.Values.Length]);
            script.Add($"[void]$db.Execute(\"INSERT INTO K ({string.Join(", ", Columns.Select(c => c.Name))}) VALUES ({string.Join(", ", values)})\")");
        }

        script.Add("'done'");
        Assert.Equal("done", JetOracle.Run(path, string.Join("\n", script)).Trim());

        var bytes = File.ReadAllBytes(path);
        var file = new AccessFile(bytes);
        var table = AccessDatabase.Open(bytes).Tables.Single(t => t.Name == "K");
        var read = table.ReadRows().ToList();
        Assert.Equal(rows, read.Count);
        var columns = table.Definition.Columns.Select(column => new WriteColumn
        {
            Name = column.Name,
            Type = column.Type,
            Number = column.Number,
            Length = column.Length,
            Flags = column.Flags,
            ExtendedFlags = column.ExtendedFlags,
            Precision = column.Precision,
            Scale = column.Scale,
            Misc = column.Definition.AsSpan(11, 4).ToArray(),
        }).ToList();

        var mismatches = 0;
        foreach (var real in table.Definition.RealIndexes)
        {
            var indexColumns = real.Columns.Select(c => (Column: columns.First(w => w.Number == c.Column), Ascending: !c.Descending)).ToList();
            var label = string.Join(",", indexColumns.Select(c => c.Column.Name + (c.Ascending ? " asc" : " desc")));
            var jet = LeafKeys(file, real.RootPage).Select(Convert.ToHexString).Order(StringComparer.Ordinal).ToList();
            var ours = read.Select(row => Convert.ToHexString(IndexKeys.Key(indexColumns, column => row[columns.IndexOf(column)], legacyNumeric: true)))
                .Order(StringComparer.Ordinal).ToList();
            if (!jet.SequenceEqual(ours))
            {
                mismatches++;
                output.WriteLine($"MISMATCH {label}");
                foreach (var (j, o) in jet.Zip(ours).Where(p => p.First != p.Second))
                {
                    output.WriteLine($"   jet  {j}\n   ours {o}");
                }
            }
            else
            {
                output.WriteLine($"ok {label}");
            }
        }

        Assert.Equal(0, mismatches);
    }

    /// <summary>The keys of the entries on a leaf page (Jet's small indexes are one leaf), the common prefix put back in front.</summary>
    private static List<byte[]> LeafKeys(AccessFile file, int root)
    {
        var page = file.Page(root);
        Assert.Equal(0x04, page[0]);
        var prefixLength = BitConverter.ToUInt16(page[24..26]);
        var keys = new List<byte[]>();
        byte[] prefix = [];
        var start = 480;
        for (var bit = 0; bit < 453 * 8; bit++)
        {
            if ((page[27 + bit / 8] & (1 << (bit % 8))) == 0)
            {
                continue;
            }

            var end = 480 + bit;
            var entry = page[start..end].ToArray();
            if (keys.Count == 0)
            {
                prefix = entry[..prefixLength];
            }
            else
            {
                entry = [.. prefix, .. entry];
            }

            keys.Add(entry[..^4]); // the row pointer (3 bytes page, 1 byte row) follows the key
            start = end;
        }

        return keys;
    }
}
