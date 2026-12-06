using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixData.Editor;
using ThixOffice.Core.Business;
using static ThixData.Tests.TestData;

namespace ThixData.Tests;

/// <summary>The datasheet and the views through real key and text input: typing a record, undo, the design view, SQL, files.</summary>
public sealed class DatasheetUiTests
{
    [AvaloniaFact]
    public async Task A_new_database_opens_Tabelle1_and_typed_records_are_stored_and_undone()
    {
        using var data = new TestData();
        var window = await NewWindowAsync();
        var editor = EditorOf(window);
        var sheet = Assert.IsType<DatasheetView>(editor.Current);
        Assert.Equal("Tabelle1", sheet.ObjectName);
        Assert.True(sheet.Grid.IsNewRow);

        // a field to type into: Tabellenfelder › Kurzer Text
        await window.Commands.ExecuteAsync(DataCommandIds.AddTextField);
        await SettleAsync();
        var table = editor.Session.TableOf("Tabelle1");
        Assert.Equal(2, table.Fields.Count);
        var field = table.Fields[1].Name;

        // the new record: the text field, typed and committed with Enter
        sheet = Assert.IsType<DatasheetView>(editor.Current);
        sheet.Grid.SelectCell(sheet.Grid.Source.Count, 1);
        sheet.Grid.Focus();
        await SettleAsync();
        await TypeAsync(window, "Grüße aus Köln");
        await PressAsync(window, PhysicalKey.Enter);
        await PressAsync(window, PhysicalKey.ArrowDown);
        Assert.Equal(1, editor.Session.CountRows("Tabelle1", RowQuery.All));
        Assert.Equal("Grüße aus Köln", editor.Session.ReadRows("Tabelle1", RowQuery.All, 0, 1)[0].Values[1]);
        Assert.True(window.Document.IsDirty);

        // Strg+Z takes the record back, Strg+Y (⇧⌘Z on the Mac) brings it again
        await PressAsync(window, PhysicalKey.Z, CommandKey);
        Assert.Equal(0, editor.Session.CountRows("Tabelle1", RowQuery.All));
        if (OperatingSystem.IsMacOS())
        {
            await PressAsync(window, PhysicalKey.Z, CommandKey | Avalonia.Input.RawInputModifiers.Shift);
        }
        else
        {
            await PressAsync(window, PhysicalKey.Y, CommandKey);
        }

        Assert.Equal(1, editor.Session.CountRows("Tabelle1", RowQuery.All));
        Assert.Contains(field, editor.Session.TableOf("Tabelle1").Fields.Select(f => f.Name));
    }

    [AvaloniaFact]
    public async Task A_wrong_value_is_refused_where_it_was_typed()
    {
        using var data = new TestData();
        var window = await NewWindowAsync();
        var editor = EditorOf(window);
        await window.Commands.ExecuteAsync(DataCommandIds.AddDateField);
        await SettleAsync();
        var sheet = Assert.IsType<DatasheetView>(editor.Current);
        sheet.Grid.SelectCell(sheet.Grid.Source.Count, 1);
        sheet.Grid.Focus();
        await SettleAsync();
        await TypeAsync(window, "31.02.2026");
        await PressAsync(window, PhysicalKey.Enter);
        Assert.True(sheet.Grid.IsEditing); // the cell stays open with the value
        Assert.Equal(0, editor.Session.CountRows("Tabelle1", RowQuery.All));
        await PressAsync(window, PhysicalKey.Escape);
        await PressAsync(window, PhysicalKey.Escape);
        Assert.False(sheet.Grid.IsEditing);
    }

    [AvaloniaFact]
    public async Task A_query_typed_in_the_SQL_view_runs_into_its_datasheet()
    {
        using var data = new TestData();
        var window = await NewWindowAsync();
        var editor = EditorOf(window);
        editor.Document.Fill(session =>
        {
            session.CreateTable(new TableSchema("Orte", [new FieldSchema("ID", FieldType.Long) { IsAutoNumber = true }, new FieldSchema("Name", FieldType.ShortText)])
            {
                Indexes = [new IndexSchema("PrimaryKey", [new IndexColumn("ID")], IsUnique: true, IsPrimary: true)],
            });
            foreach (var name in new[] { "Köln", "Kiel", "Bonn" })
            {
                session.InsertRow("Orte", new Dictionary<string, object?> { ["Name"] = name });
            }
        });
        await SettleAsync();

        await window.Commands.ExecuteAsync(DataCommandIds.CreateQuery);
        await SettleAsync();
        var query = Assert.IsType<QueryView>(editor.Current);
        query.SqlBox.Text = "SELECT Name FROM Orte WHERE Name LIKE 'K*' ORDER BY Name";
        await window.Commands.ExecuteAsync(DataCommandIds.RunQuery);
        await SettleAsync();
        var result = query.Result!.Grid.Source;
        Assert.Equal(["Kiel", "Köln"], Enumerable.Range(0, result.Count).Select(i => (string)result.Row(i)![0]!).ToArray());
    }
}
