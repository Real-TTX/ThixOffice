using ThixCalc.Core.Model;
using ThixCalc.Dialogs;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;

namespace ThixCalc.Editor;

/// <summary>
/// The table commands: Einfügen › Tabelle (Strg+T, also Strg+L as in Excel), Start › Als Tabelle formatieren, and the contextual
/// tab Tabellenentwurf (Tabellenname, Tabellengröße ändern, In Bereich konvertieren, the style options and the styles).
/// </summary>
public static class CalcTableCommands
{
    /// <summary>The context of Tabellenentwurf (shown while the active cell is in a table).</summary>
    public const string Context = "table";

    public static void Add(OfficeWindow window)
    {
        CalcEditor? Editor() => window.Editor as CalcEditor;
        bool Ready() => Editor() is { Editing.IsEditing: false };
        TableDefinition? Table() => Editor() is { Editing.IsEditing: false } editor && editor.Session.SelectedChart is null ? editor.Session.ActiveTable : null;
        bool InTable() => Table() is not null;
        void Options(string label, Func<TableDefinition, TableDefinition> change)
        {
            if (Editor() is { } editor && Table() is { } table)
            {
                _ = editor.RunAsync(label, () => editor.Session.SetTableOptions(table.Name, change, label));
            }
        }

        var commands = window.Commands;
        commands.Add(new OfficeCommand(CalcCommandIds.InsertTable, T("Tabelle", "Table"), () => Editor() is { } editor ? CreateTableDialog.ShowAsync(window, editor, null) : Task.CompletedTask)
        {
            Icon = "table", Shortcut = "Ctrl+T", CanExecute = () => Ready() && !InTable(), Keywords = IsGerman ? ["tabelle erstellen", "liste", "als tabelle"] : ["create table", "list", "as table"],
            Description = T("Macht aus dem Bereich eine Tabelle: Überschriften mit Filtern, gebänderte Zeilen, Ergebniszeile, wächst mit.", "Turns the range into a table: headers with filters, banded rows, total row; it grows with its data."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.InsertTableAlias, T("Tabelle", "Table"), () => Editor() is { } editor ? CreateTableDialog.ShowAsync(window, editor, null) : Task.CompletedTask)
        {
            Icon = "table", Shortcut = "Ctrl+L", CanExecute = () => Ready() && !InTable(), IsSearchable = false,
        });
        commands.Add(new OfficeValueCommand(CalcCommandIds.FormatAsTable, T("Als Tabelle formatieren", "Format as Table"), OfficeValueKind.Choice, () => Table()?.Style, value =>
        {
            if (Editor() is not { } editor || value is null)
            {
                return Task.CompletedTask;
            }

            if (Table() is { } table)
            {
                return editor.RunAsync(T("Tabellenformatvorlage", "Table Style"), () => editor.Session.SetTableOptions(table.Name, current => current with { Style = value }, T("Tabellenformatvorlage", "Table Style")));
            }

            return CreateTableDialog.ShowAsync(window, editor, value);
        })
        {
            Icon = "table", Options = [.. TableStyles.Gallery.Select(style => style.Id)], CanExecute = Ready,
            Description = T("Macht aus dem Bereich eine Tabelle mit einer Formatvorlage.", "Turns the range into a table with a style."), Keywords = IsGerman ? ["tabellenformat", "formatvorlage tabelle"] : ["table format", "table style"],
        });

        // ===== Tabellenentwurf =====
        commands.Add(new OfficeValueCommand(CalcCommandIds.TableName, T("Tabellenname", "Table Name"), OfficeValueKind.Text, () => Table()?.Name, value =>
        {
            if (Editor() is { } editor && Table() is { } table && value is { Length: > 0 })
            {
                _ = editor.RunAsync(T("Tabelle umbenennen", "Rename Table"), () => editor.Session.RenameTable(table.Name, value));
            }
        })
        {
            Icon = "", CanExecute = InTable, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.TableResize, T("Tabellengröße ändern", "Resize Table"), () => Editor() is { } editor && Table() is { } table ? ResizeTableDialog.ShowAsync(window, editor, table) : Task.CompletedTask)
        {
            Icon = "crop", CanExecute = InTable, Keywords = IsGerman ? ["tabelle vergrößern", "bereich der tabelle"] : ["enlarge table", "table range"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.TableConvert, T("In Bereich konvertieren", "Convert to Range"), async () =>
        {
            if (Editor() is not { } editor || Table() is not { } table)
            {
                return;
            }

            if (await QuestionDialog.ConfirmAsync(window, T("In Bereich konvertieren", "Convert to Range"), T("Möchten Sie die Tabelle in einen normalen Bereich konvertieren?", "Do you want to convert the table to a normal range?"), T("Konvertieren", "Convert")))
            {
                await editor.RunAsync(T("In Bereich konvertieren", "Convert to Range"), () => editor.Session.ConvertTableToRange(table.Name));
            }
        })
        {
            Icon = "grid", CanExecute = InTable, Keywords = IsGerman ? ["tabelle aufheben", "normaler bereich"] : ["remove table", "normal range"],
            Description = T("Macht die Tabelle wieder zu einem normalen Zellbereich; das Aussehen bleibt.", "Turns the table back into a normal cell range; its look stays."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.TableHeaderRow, T("Überschrift", "Header Row"), () =>
        {
            if (Editor() is { } editor && Table() is { } table)
            {
                _ = editor.RunAsync(T("Überschrift", "Header Row"), () => editor.Session.SetTableHeader(table.Name, !table.HasHeader));
            }
        })
        {
            CanExecute = InTable, IsChecked = () => Table()?.HasHeader == true, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.TableTotalRow, T("Ergebniszeile", "Total Row"), () =>
        {
            if (Editor() is { } editor && Table() is { } table)
            {
                _ = editor.RunAsync(T("Ergebniszeile", "Total Row"), () => editor.Session.SetTotalsRow(table.Name, !table.HasTotals));
            }
        })
        {
            CanExecute = InTable, IsChecked = () => Table()?.HasTotals == true, Keywords = IsGerman ? ["summe der tabelle", "ergebnis"] : ["table total", "total"],
            Description = T("Zeigt unter der Tabelle eine Zeile mit Ergebnissen (Summe der sichtbaren Zeilen).", "Shows a row of totals below the table (sum of the visible rows)."),
        });
        foreach (var (id, label, isOn, change) in new (string, string, Func<TableDefinition, bool>, Func<TableDefinition, TableDefinition>)[]
                 {
                     (CalcCommandIds.TableBandedRows, T("Gebänderte Zeilen", "Banded Rows"), table => table.BandedRows, table => table with { BandedRows = !table.BandedRows }),
                     (CalcCommandIds.TableFirstColumn, T("Erste Spalte", "First Column"), table => table.FirstColumn, table => table with { FirstColumn = !table.FirstColumn }),
                     (CalcCommandIds.TableLastColumn, T("Letzte Spalte", "Last Column"), table => table.LastColumn, table => table with { LastColumn = !table.LastColumn }),
                     (CalcCommandIds.TableBandedColumns, T("Gebänderte Spalten", "Banded Columns"), table => table.BandedColumns, table => table with { BandedColumns = !table.BandedColumns }),
                     (CalcCommandIds.TableFilterButton, T("Schaltfläche \"Filter\"", "Filter Button"), table => table.ShowFilterButton, table => table with { ShowFilterButton = !table.ShowFilterButton }),
                 })
        {
            var test = isOn;
            var apply = change;
            var name = label;
            commands.Add(new OfficeCommand(id, label, () => Options(name, apply))
            {
                CanExecute = InTable, IsChecked = () => Table() is { } table && test(table), IsSearchable = false,
            });
        }

        commands.Add(new OfficeValueCommand(CalcCommandIds.TableStyles, T("Tabellenformatvorlagen", "Table Styles"), OfficeValueKind.Choice, () => Table()?.Style, value =>
        {
            if (value is not null)
            {
                Options(T("Tabellenformatvorlage", "Table Style"), table => table with { Style = value });
            }
        })
        {
            Icon = "template", Options = [.. TableStyles.Gallery.Select(style => style.Id)], CanExecute = InTable, IsSearchable = false,
        });
    }
}
