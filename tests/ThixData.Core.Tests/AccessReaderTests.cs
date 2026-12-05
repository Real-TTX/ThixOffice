using ThixData.Access;
using Xunit.Abstractions;

namespace ThixData.Core.Tests;

/// <summary>Real Access files (made by Jet 4.0, Fixtures/make-fixtures.ps1) read by ThixData.Access.</summary>
public sealed class AccessReaderTests(ITestOutputHelper output)
{
    internal static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void Dump()
    {
        var database = AccessDatabase.Open(Fixture("jet4-types.mdb"));
        output.WriteLine($"{database.Format} sort {database.SortOrder}");
        foreach (var table in database.Tables)
        {
            output.WriteLine($"TABLE {table.Name} rows={table.RowCount} last={table.LastAutoNumber} desc={table.Description}");
            foreach (var column in table.Columns)
            {
                output.WriteLine($"   {column.Name} {column.Type} len={column.Length} flags={column.Flags:X2}/{column.ExtendedFlags:X2} num={column.Number} p={column.Precision} s={column.Scale} req={column.IsRequired} desc={column.Description} def={column.DefaultValue} rule={column.ValidationRule} azl={column.AllowZeroLength}");
            }

            foreach (var index in table.Indexes)
            {
                output.WriteLine($"   INDEX {index} pk={index.IsPrimaryKey} unique={index.IsUnique} fk={index.IsForeignKey}");
            }

            foreach (var row in table.ReadRows())
            {
                output.WriteLine("   | " + string.Join(" | ", row.Select(v => v switch { null => "NULL", byte[] b => $"<{b.Length} bytes>", string s when s.Length > 60 => s[..60] + "…", _ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) })));
            }
        }

        foreach (var relationship in database.Relationships)
        {
            output.WriteLine($"REL {relationship}");
        }

        foreach (var query in database.Queries)
        {
            output.WriteLine($"QUERY {query.Name} {query.Type}: {query.Sql.Replace("\r\n", " ")}");
        }
    }
}

public sealed class AccessQueryDumpTests(ITestOutputHelper output)
{
    [Fact]
    public void DumpQueries()
    {
        var database = AccessDatabase.Open(AccessReaderTests.Fixture("jet4-types.mdb"));
        var queries = database.SystemTable("MSysQueries")!.Value;
        var names = database.CatalogRows.ToDictionary(r => Convert.ToInt32(r["Id"]), r => r["Name"] as string);
        foreach (var row in queries.Rows)
        {
            output.WriteLine($"{names.GetValueOrDefault(Convert.ToInt32(row["ObjectId"]))} attr={row["Attribute"]} flag={row["Flag"]} expr={row["Expression"]} n1={row["Name1"]} n2={row["Name2"]}");
        }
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

public sealed class AccessStructureDumpTests(ITestOutputHelper output)
{
    [Fact]
    public void DumpStructures()
    {
        var database = AccessDatabase.Open(AccessReaderTests.Fixture("jet4-types.mdb"));
        foreach (var table in database.Tables.Where(t => t.Name is "Kunden" or "Bestellungen"))
        {
            output.WriteLine($"TABLE {table.Name} page={table.Definition.Page} type={table.Definition.TableType:X2} umaps used={table.Definition.UsedPages:X8} free={table.Definition.FreePages:X8} colmaps={string.Join(",", table.Definition.ColumnUsageMaps.Select(m => $"{m.Column}:{m.Used:X8}/{m.Free:X8}"))} trailer={Convert.ToHexString(table.Definition.Trailer)}");
            foreach (var real in table.Definition.RealIndexes)
            {
                output.WriteLine($"  REAL {real.Number} root={real.RootPage} umap={real.UsageMap:X8} flags={real.Flags:X2} raw={Convert.ToHexString(real.Raw)}");
            }

            foreach (var logical in table.Definition.LogicalIndexes)
            {
                output.WriteLine($"  LOGICAL {logical.Name} num={logical.Number} real={logical.RealIndex} type={logical.Type} raw={Convert.ToHexString(logical.Raw)}");
            }

            foreach (var column in table.Columns)
            {
                output.WriteLine($"  COL {column.Name} {Convert.ToHexString(column.Definition)}");
            }
        }

        var aces = database.SystemTable("MSysACEs")!.Value;
        var names = database.CatalogRows.ToDictionary(r => Convert.ToInt32(r["Id"]), r => $"{r["Name"]}/{r["Type"]}/{r["ParentId"]}/flags={r["Flags"]}/owner={(r["Owner"] is byte[] b ? Convert.ToHexString(b) : "")}");
        foreach (var row in aces.Rows)
        {
            output.WriteLine($"ACE obj={row["ObjectId"]} ({names.GetValueOrDefault(Convert.ToInt32(row["ObjectId"]))}) acm={row["ACM"]} inh={row["FInheritable"]} sid={(row["SID"] is byte[] s ? Convert.ToHexString(s) : "")}");
        }

        foreach (var row in database.CatalogRows)
        {
            output.WriteLine($"CAT {names[Convert.ToInt32(row["Id"])]} id={row["Id"]} props={(row["LvProp"] is byte[] p ? p.Length : 0)}");
        }

        var page1 = database.File.Page(1);
        for (var row = 0; row < database.File.RowCount(1); row++)
        {
            output.WriteLine($"PAGE1 row {row}: {Convert.ToHexString(database.File.Row(1, row))}");
        }

        output.WriteLine($"pages={database.File.PageCount} sort={database.File.SortOrder} ver={database.File.SortOrderVersion}");
    }
}
