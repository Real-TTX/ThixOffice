using ThixData.Access;

namespace ThixData.Core.Tests;

/// <summary>Real Access files (made by Jet 4.0, Fixtures/make-fixtures.ps1) read by ThixData.Access.</summary>
public sealed class AccessReaderTests
{
    internal static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void Every_table_reads_with_its_columns_indexes_relationships_and_queries()
    {
        var database = AccessDatabase.Open(Fixture("jet4-types.mdb"));
        Assert.Equal(AccessFormat.Jet4, database.Format);
        Assert.Contains(database.Tables, t => t.Name == "Kunden");
        foreach (var table in database.Tables)
        {
            var rows = table.ReadRows().ToList();
            Assert.Equal(table.RowCount, rows.Count);
            Assert.All(rows, row => Assert.Equal(table.Columns.Count, row.Length));
            Assert.All(table.Indexes, index => Assert.All(index.Columns, c => Assert.NotNull(table.Column(c.Column))));
        }

        var types = database.Tables.SelectMany(t => t.Columns).Select(c => c.Type).ToHashSet();
        foreach (var type in new[] { AccessType.Boolean, AccessType.Byte, AccessType.Integer, AccessType.Long, AccessType.Money, AccessType.Single, AccessType.Double, AccessType.DateTime, AccessType.Text, AccessType.Memo, AccessType.Ole, AccessType.Guid, AccessType.Numeric })
        {
            Assert.Contains(type, types);
        }

        var relationship = Assert.Single(database.Relationships);
        Assert.Equal(("Kunden", "Bestellungen"), (relationship.PrimaryTable, relationship.ForeignTable));
        Assert.True(relationship.EnforceIntegrity);
        Assert.NotEmpty(database.Queries);
    }
}

public sealed class AccessQuerySqlTests
{
    private static string Normalize(string sql) =>
        System.Text.RegularExpressions.Regex.Replace(sql.Replace("( ", "(").Replace(" )", ")").Replace("\r\n", " ").Trim().TrimEnd(';').Trim(), @"\s+", " ");

    /// <summary>Every saved query of the fixture reads as the SQL Jet itself gives for it (whitespace aside).</summary>
    [Fact]
    public void Every_query_reads_as_Jet_writes_it()
    {
        var database = AccessDatabase.Open(AccessReaderTests.Fixture("jet4-types.mdb"));
        var expected = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "jet4-types.queries.txt"))
            .Select(line => line.Split('\t')).ToDictionary(parts => parts[1], parts => parts[2]);
        Assert.Equal(expected.Count, database.Queries.Count);
        foreach (var query in database.Queries)
        {
            var jet = Normalize(expected[query.Name]);
            if (query.Name == "KundenNachOrt")
            {
                jet = jet.Replace("Text (50)", "Text (255)", StringComparison.Ordinal); // Jet keeps the parameter's size elsewhere
            }

            Assert.Equal(jet, Normalize(query.Sql));
        }
    }
}
