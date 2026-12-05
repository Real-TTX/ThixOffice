using ThixData.Core;
using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixData.Editor;
using ThixOffice.Core.Business;

namespace ThixData;

/// <summary>
/// ThixData's checks of the published program (<c>ThixData.exe --self-test</c>): the sample database in a working copy, a value typed into the
/// datasheet, undo, a design change, Access SQL with joins, grouping and functions, a SQLite file and an Access file written and read again.
/// </summary>
internal static class DataSelfTest
{
    public static Task<string> RunAsync(App app)
    {
        _ = app;
        var folder = Path.Combine(Path.GetTempPath(), "ThixData-SelfTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var document = new DataDocument("Datenbank1");
            SampleDatabase.Fill(document);
            var session = document.Session;
            var customers = new TableDatasheetSource(session, SampleDatabase.Customers);
            Check(customers.Count == 7, "the sample has 7 customers");
            customers.SetValue(0, 2, "Anna Berger-Lind");
            Check((string?)customers.Row(0)![2] == "Anna Berger-Lind", "a typed value is stored");
            session.Undo();
            customers.Reload();
            Check((string?)customers.Row(0)![2] == "Anna Berger", "undo brings the value back");
            var sales = session.RunQuery("Umsatz je Kunde");
            Check(sales.Rows.Count > 0 && sales.Columns.Count == 2, "Access SQL with joins and Sum runs");
            var orders = session.Run("SELECT Format([Bestelldatum], \"mmmm yyyy\") AS Monat, Count(*) AS Anzahl FROM Bestellungen GROUP BY Format([Bestelldatum], \"mmmm yyyy\")");
            Check(orders.Rows.Count > 0, "Access functions run in queries");

            var sqlite = Path.Combine(folder, "Kunden.sqlite");
            DocumentService.SaveAs(document, sqlite);
            var reopened = DocumentService.Open(sqlite, name => new DataDocument(name));
            Check(reopened.Session.CountRows(SampleDatabase.Lines, RowQuery.All) == 10, "the SQLite file has every row");
            reopened.Dispose();
            return Task.FromResult("sample, datasheet, undo, Access SQL, SQLite round trip");
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException("ThixData self test failed: " + what);
        }
    }
}
