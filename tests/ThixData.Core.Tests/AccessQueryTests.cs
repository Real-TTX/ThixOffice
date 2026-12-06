using ThixData.Access;
using Xunit.Abstractions;

namespace ThixData.Core.Tests;

/// <summary>
/// Saved queries written into Access files: the rows of MSysQueries against the rows Jet 4.0 itself wrote for the same SQL (Fixtures/jet4-queries.mdb,
/// made by make-fixtures.ps1 from jet4-queries.sql), the SQL read from Jet's rows written again, and Jet reading and running what ThixData wrote.
/// </summary>
public sealed class AccessQueryTests(ITestOutputHelper output)
{
    /// <summary>The SQL of the fixture's queries Q01, Q02 … as DAO got it (blocks between lines "====", CRLF).</summary>
    internal static List<string> FixtureSql()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "jet4-queries.sql")).Replace("\r\n", "\n", StringComparison.Ordinal);
        return text.Split("\n====\n").Select(b => b.Trim('\n').Replace("\n", "\r\n", StringComparison.Ordinal)).Where(b => b.Trim().Length > 0).ToList();
    }

    /// <summary>The rows of every query of a file by its name.</summary>
    private static Dictionary<string, List<QueryRow>> StoredRows(AccessDatabase database)
    {
        var rows = AccessQueries.Rows(database.SystemTable("MSysQueries")!.Value.Rows).GroupBy(r => r.ObjectId).ToDictionary(g => g.Key, g => g.ToList());
        return database.Queries.ToDictionary(q => q.Name, q => rows[q.ObjectId]);
    }

    /// <summary>
    /// A row as text (LvExtra only for text parameters, their length – Jet leaves leftovers in it elsewhere). <paramref name="trim"/>: the SQL as read
    /// writes the parts of a union with other spaces around them, and the first row's flag 1 (ADO's ANSI-92 mode, % as wildcard) is left out – ThixData
    /// writes Access's ANSI-89 SQL like DAO and Access do (flag 0).
    /// </summary>
    private static string Show(QueryRow row, bool trim = false) =>
        $"{row.Attribute}|{(trim ? row.Expression?.Trim() : row.Expression)?.Replace("\r\n", "⏎", StringComparison.Ordinal)}|{(trim && row.Attribute == 0 ? null : row.Flag)}|{row.Name1}|{row.Name2}|{row.Order}|{(row.Attribute == AccessQueries.ParameterAttribute && row.Flag == 10 ? row.Extra : null)}";

    private static List<string> Sorted(IEnumerable<QueryRow> rows, bool trim = false) => rows.OrderBy(r => r.Attribute).ThenBy(r => r.Order).Select(r => Show(r, trim)).ToList();

    private static string Difference(string name, string sql, List<string> expected, List<string> actual) =>
        $"{name}: {sql.Replace("\r\n", "⏎", StringComparison.Ordinal)}\n  Jet:  {string.Join("\n        ", expected)}\n  ThixData: {string.Join("\n        ", actual)}";

    [Fact]
    public void Every_query_is_written_with_the_rows_Jet_wrote_for_its_SQL()
    {
        var database = AccessDatabase.Open(AccessReaderTests.Fixture("jet4-queries.mdb"));
        var sql = FixtureSql();
        var stored = StoredRows(database);
        Assert.Equal(sql.Count, stored.Count);
        var failures = new List<string>();
        for (var index = 0; index < sql.Count; index++)
        {
            var name = $"Q{index + 1:D2}";
            var expected = Sorted(stored[name]);
            List<string> actual;
            try
            {
                var (type, rows) = AccessQueryWriter.Rows(sql[index]);
                actual = Sorted(rows);
                if (type != database.Queries.First(q => q.Name == name).Type)
                {
                    actual.Insert(0, "TYPE " + type);
                }
            }
            catch (AccessQueryException exception)
            {
                actual = ["REFUSED " + exception.Message];
            }

            if (!expected.SequenceEqual(actual))
            {
                failures.Add(Difference(name, sql[index], expected, actual));
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} of {sql.Count} differ:\n" + string.Join("\n\n", failures));
    }

    [Theory]
    [InlineData("jet4-queries.mdb")]
    [InlineData("jet4-types.mdb")]
    public void The_SQL_read_from_Jets_rows_gives_the_same_rows_again(string fixture)
    {
        var database = AccessDatabase.Open(AccessReaderTests.Fixture(fixture));
        var stored = StoredRows(database);
        var failures = new List<string>();
        foreach (var query in database.Queries)
        {
            output.WriteLine($"{query.Name}: {query.Sql.Replace("\r\n", "⏎", StringComparison.Ordinal)}");

            // Jet shows DELETE FROM (no row of *) as DELETE * like DELETE * FROM (a row of *): the two are one query
            static bool Star(QueryRow r) => r.Attribute == AccessQueries.FlagAttribute && r.Flag == 1;
            var deletes = query.Type == AccessQueryType.Delete;
            var expected = Sorted(stored[query.Name].Where(r => !(deletes && Star(r))), trim: true);
            List<string> actual;
            try
            {
                actual = Sorted(AccessQueryWriter.Rows(query.Sql).Rows.Where(r => !(deletes && Star(r))), trim: true);
            }
            catch (AccessQueryException exception)
            {
                actual = ["REFUSED " + exception.Message];
            }

            if (!expected.SequenceEqual(actual))
            {
                failures.Add(Difference(query.Name, query.Sql, expected, actual));
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} of {database.Queries.Count} differ:\n" + string.Join("\n\n", failures));
    }

    [Theory]
    [InlineData("SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON (Kunden.KundenNr = Bestellungen.KundenNr) AND Bestellungen.Betrag > 5", "beider Seiten")]
    [InlineData("SELECT Kunden.Firma FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr BETWEEN Bestellungen.KundenNr AND Bestellungen.BestellNr", "beider Seiten")]
    [InlineData("SELECT Firma FROM", "Tabelle")]
    [InlineData("SELECT Firma FROM Kunden; SELECT Ort FROM Kunden", "eine SQL-Anweisung")]
    [InlineData("PARAMETERS a Wurst; SELECT a FROM Kunden", "Datentyp")]
    [InlineData("SELECT Firma FROM Kunden WHERE Ort = 'Köln", "Anführungszeichen")]
    [InlineData("SELECT (Firma FROM Kunden", "Klammer")]
    [InlineData("EXECUTE Irgendwas", "keine Abfrage")]
    [InlineData("INSERT INTO Kunden (Firma, Ort) VALUES ('a')", "Anzahl")]
    [InlineData("TRANSFORM Sum(Betrag) SELECT KundenNr FROM Bestellungen GROUP BY KundenNr", "PIVOT")]
    public void What_Jet_would_refuse_is_refused_in_words(string sql, string words)
    {
        var problem = AccessEditor.QueryProblem(sql);
        Assert.NotNull(problem);
        Assert.Contains(words, problem);
    }

    [Fact]
    public void Queries_changed_renamed_deleted_and_added_in_an_existing_file_are_what_Jet_reads_and_runs()
    {
        var original = AccessReaderTests.Fixture("jet4-types.mdb");
        var editor = new AccessEditor(original);
        var before = editor.Database.Queries.Where(q => !q.IsHidden).ToList();
        const string changedSql = "SELECT Kunden.Firma, Kunden.Ort FROM Kunden LEFT JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr WHERE Bestellungen.BestellNr Is Null ORDER BY Kunden.Firma;";
        var definitions = before.Where(q => q.Name != "AlteLoeschen").Select(q => q.Name switch
            {
                "AlleKunden" => new AccessQueryDefinition("Alle Kunden", q.Sql) { SourceName = q.Name },
                "OhneBestellung" => new AccessQueryDefinition(q.Name, changedSql) { SourceName = q.Name },
                _ => new AccessQueryDefinition(q.Name, q.Sql) { SourceName = q.Name },
            })
            .Append(new AccessQueryDefinition("Stammkunden", "SELECT Firma FROM Kunden WHERE Stammkunde = True ORDER BY Firma"))
            .Append(new AccessQueryDefinition("Bestellungen ab", "PARAMETERS [Ab Datum] DateTime;\r\nSELECT Kunden.Firma, Bestellungen.Betrag\r\nFROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr\r\nWHERE Bestellungen.Bestelldatum >= [Ab Datum]\r\nORDER BY Bestellungen.Betrag DESC;"))
            .ToList();
        editor.SetQueries(definitions);
        var written = editor.Commit();

        var read = AccessDatabase.Open(written);
        Assert.Equal(definitions.Select(d => d.Name).Order(StringComparer.OrdinalIgnoreCase), read.Queries.Where(q => !q.IsHidden).Select(q => q.Name));
        Assert.Equal(before.First(q => q.Name == "AlleKunden").ObjectId, read.Queries.First(q => q.Name == "Alle Kunden").ObjectId); // renamed, the same object
        Assert.Contains("ORDER BY Kunden.Firma", read.Queries.First(q => q.Name == "OhneBestellung").Sql);

        // the queries that did not change keep their rows byte for byte
        var oldRows = editor.Database.SystemTable("MSysQueries")!.Value.Rows;
        var newRows = read.SystemTable("MSysQueries")!.Value.Rows;
        var kept = before.First(q => q.Name == "KundenMitUmsatz").ObjectId;
        static string Bytes(Dictionary<string, object?> row) => string.Join("|", row.OrderBy(kv => kv.Key).Select(kv => kv.Value is byte[] b ? Convert.ToHexString(b) : Convert.ToString(kv.Value)));
        Assert.Equal(oldRows.Where(r => Convert.ToInt32(r["ObjectId"]) == kept).Select(Bytes), newRows.Where(r => Convert.ToInt32(r["ObjectId"]) == kept).Select(Bytes));
        Assert.DoesNotContain(newRows, r => Convert.ToInt32(r["ObjectId"]) == before.First(q => q.Name == "AlteLoeschen").ObjectId);

        if (!JetOracle.IsAvailable)
        {
            return;
        }

        var path = Path.Combine(Path.GetTempPath(), "thixdata-queries-" + Guid.NewGuid().ToString("N") + ".mdb");
        File.WriteAllBytes(path, written);
        var jet = JetOracle.Run(path, """
            $catalog = New-Object -ComObject ADOX.Catalog
            $catalog.ActiveConnection = $db
            ((@($catalog.Views) + @($catalog.Procedures) | ForEach-Object { $_.Name }) | Sort-Object) -join ','
            ($catalog.Procedures.Item('Bestellungen ab').Command.CommandText -replace "`r`n", ' ').Trim()
            Query 'SELECT Firma FROM Stammkunden'
            Query 'SELECT Count(*) FROM [Alle Kunden]'
            Query 'SELECT Firma, Ort FROM OhneBestellung'
            Query 'SELECT Firma, Summe FROM KundenMitUmsatz'
            Query 'EXECUTE [Bestellungen ab] #11/1/2026#'
            """);
        output.WriteLine(jet);
        var lines = jet.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(string.Join(",", definitions.Select(d => d.Name).Order(StringComparer.OrdinalIgnoreCase)), lines[0]);
        Assert.Equal("PARAMETERS [Ab Datum] DateTime; SELECT Kunden.Firma, Bestellungen.Betrag FROM Kunden INNER JOIN Bestellungen ON Kunden.KundenNr = Bestellungen.KundenNr WHERE Bestellungen.Bestelldatum >= [Ab Datum] ORDER BY Bestellungen.Betrag DESC;", lines[1]);
        Assert.Equal(["Bäckerei Sonnenschein", "Müller & Söhne KG", "Nordlicht Reisen GmbH"], lines[2..5]);
        Assert.Equal("5", lines[5]);
        Assert.Equal(["Café Kranich|NULL", "Grünwerk Gartenbau|Köln"], lines[6..8]);
        Assert.Equal(["Müller & Söhne KG|999.99", "Nordlicht Reisen GmbH|195.5"], lines[8..10]); // untouched
        Assert.Equal(["Müller & Söhne KG|999.99", "Nordlicht Reisen GmbH|75"], lines[10..]); // the new one with its parameter
        JetOracle.Compact(path);
    }

    /// <summary>The fixture's tables (empty) and all its queries, written from their SQL into an empty Access file of <paramref name="format"/>.</summary>
    private static byte[] AllQueriesIn(AccessFormat format)
    {
        var source = AccessDatabase.Open(AccessReaderTests.Fixture("jet4-queries.mdb"));
        var editor = new AccessEditor(AccessEditor.CreateEmpty(format));
        foreach (var table in source.Tables)
        {
            editor.WriteTable(new AccessTableDefinition(table.Name,
                table.Columns.Select(c => new AccessColumnDefinition(c.Name, c.Type) { Length = c.Type == AccessType.Text ? c.TextLength : c.Length, IsAutoNumber = c.IsAutoNumber }).ToList(),
                table.Indexes.Where(i => !i.IsForeignKey).Select(i => new AccessIndexDefinition(i.Name, i.Columns, i.IsPrimaryKey, i.IsUnique, i.IgnoreNulls)).ToList()), []);
        }

        editor.SetQueries(FixtureSql().Select((text, index) => new AccessQueryDefinition($"Q{index + 1:D2}", text)).ToList());
        return editor.Commit();
    }

    [Fact]
    public void Every_query_written_into_an_accdb_is_what_Jackcess_reads_from_Jets_own_rows()
    {
        var written = AllQueriesIn(AccessFormat.Ace14);
        var source = AccessDatabase.Open(AccessReaderTests.Fixture("jet4-queries.mdb"));
        Assert.Equal(source.Queries.Select(q => (q.Name, q.Type, q.Sql)), AccessDatabase.Open(written).Queries.Select(q => (q.Name, q.Type, q.Sql)));
        if (!JackcessOracle.IsAvailable)
        {
            return;
        }

        var path = Path.Combine(Path.GetTempPath(), "thixdata-queries-" + Guid.NewGuid().ToString("N") + ".accdb");
        File.WriteAllBytes(path, written);
        var fixture = Path.Combine(Path.GetTempPath(), "thixdata-queries-" + Guid.NewGuid().ToString("N") + ".mdb");
        File.WriteAllBytes(fixture, AccessReaderTests.Fixture("jet4-queries.mdb"));
        static List<string> Queries(string text) => text.Replace("\r", string.Empty).Split('\n').Where(l => l.StartsWith("query ", StringComparison.Ordinal)).ToList();
        var ours = JackcessOracle.Check(path);
        output.WriteLine(ours);
        Assert.EndsWith("OK", ours.Trim());
        Assert.Equal(Queries(JackcessOracle.Check(fixture)), Queries(ours));
        Assert.Equal(97, Queries(ours).Count);
    }

    [Fact]
    public void Every_query_written_into_a_new_file_is_what_Jet_makes_of_its_own_rows()
    {
        var source = AccessDatabase.Open(AccessReaderTests.Fixture("jet4-queries.mdb"));
        var sql = FixtureSql();
        var written = AllQueriesIn(AccessFormat.Jet4);
        var read = AccessDatabase.Open(written);
        Assert.Equal(sql.Count, read.Queries.Count);
        Assert.Equal(source.Queries.Select(q => (q.Name, q.Type, q.Sql)), read.Queries.Select(q => (q.Name, q.Type, q.Sql)));

        if (!JetOracle.IsAvailable)
        {
            return;
        }

        // Jet's text of every query (ADOX) from ThixData's rows and from its own: the same; every selection runs
        const string script = """
            $catalog = New-Object -ComObject ADOX.Catalog
            $catalog.ActiveConnection = $db
            foreach ($view in @($catalog.Views)) {
              $text = ($view.Command.CommandText -replace "`r`n", '⏎').Trim()
              try { $rs = $db.Execute('SELECT Count(*) FROM [' + $view.Name + ']'); $count = $rs.Fields.Item(0).Value; $rs.Close() } catch { $count = 'ERROR' }
              "V`t$($view.Name)`t$count`t$text"
            }
            foreach ($procedure in @($catalog.Procedures)) { "P`t$($procedure.Name)`t-`t" + ($procedure.Command.CommandText -replace "`r`n", '⏎').Trim() }
            """;
        var path = Path.Combine(Path.GetTempPath(), "thixdata-queries-" + Guid.NewGuid().ToString("N") + ".mdb");
        File.WriteAllBytes(path, written);
        var fixture = Path.Combine(Path.GetTempPath(), "thixdata-queries-" + Guid.NewGuid().ToString("N") + ".mdb");
        File.WriteAllBytes(fixture, AccessReaderTests.Fixture("jet4-queries.mdb"));
        var ours = JetOracle.Run(path, script).Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToList();
        var jets = JetOracle.Run(fixture, script).Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToList();
        foreach (var line in ours)
        {
            output.WriteLine(line);
        }

        Assert.Equal(jets, ours);
        Assert.Equal(["Q30"], ours.Where(l => l.Split('\t')[2] == "ERROR").Select(l => l.Split('\t')[1])); // SELECT 1 + 2 has no table to count from, also Jet's own
        JetOracle.Compact(path);
    }
}
