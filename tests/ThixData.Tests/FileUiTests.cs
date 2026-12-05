using Avalonia.Headless.XUnit;
using ThixData.Access;
using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixOffice.Core.Business;
using static ThixData.Tests.TestData;

namespace ThixData.Tests;

/// <summary>Saving through the window (Strg+S into the save dialog's answer) as .accdb, .mdb and .sqlite, and opening the files again.</summary>
public sealed class FileUiTests
{
    private static void Fill(DataSession session)
    {
        session.ChangeTable("Tabelle1", session.TableOf("Tabelle1") with
        {
            Fields = [.. session.TableOf("Tabelle1").Fields, new FieldSchema("Name", FieldType.ShortText) { Size = 50 }, new FieldSchema("Preis", FieldType.Currency)],
        }, new Dictionary<string, string> { ["ID"] = "ID" });
        session.InsertRow("Tabelle1", new Dictionary<string, object?> { ["Name"] = "Äpfel", ["Preis"] = 2.49m });
        session.InsertRow("Tabelle1", new Dictionary<string, object?> { ["Name"] = "Birnen", ["Preis"] = 3.10m });
    }

    [AvaloniaTheory]
    [InlineData("Lager.accdb")]
    [InlineData("Lager.mdb")]
    [InlineData("Lager.sqlite")]
    public async Task A_database_saved_with_Strg_S_opens_again_with_its_rows(string name)
    {
        using var data = new TestData();
        var window = await NewWindowAsync();
        var editor = EditorOf(window);
        editor.Document.Fill(Fill);
        editor.Document.Session.InsertRow("Tabelle1", new Dictionary<string, object?> { ["Name"] = "Kirschen", ["Preis"] = 7m }); // a change: the document is dirty
        await SettleAsync();
        var path = Path.Combine(data.DocumentsFolder, name);
        data.Dialogs.SaveTargets.Enqueue(path);

        await PressAsync(window, Avalonia.Input.PhysicalKey.S, CommandKey);
        for (var wait = 0; wait < 50 && !File.Exists(path); wait++)
        {
            await Task.Delay(20);
            await SettleAsync();
        }

        Assert.True(File.Exists(path));
        Assert.False(window.Document.IsDirty);
        Assert.Equal(path, window.Document.FilePath);
        if (!name.EndsWith(".sqlite", StringComparison.Ordinal))
        {
            Assert.Contains(AccessDatabase.Open(File.ReadAllBytes(path)).Tables, t => t.Name == "Tabelle1");
        }

        using var reopened = DocumentService.Open(path, n => new DataDocument(n));
        var rows = reopened.Session.ReadRows("Tabelle1", RowQuery.All, 0, 10);
        Assert.Equal(["Äpfel", "Birnen", "Kirschen"], rows.Select(r => (string)r.Values[1]!).ToArray());
        Assert.Equal(2.49m, rows[0].Values[2]);
    }
}
