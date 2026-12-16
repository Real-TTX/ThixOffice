using Avalonia.Controls;
using Avalonia.Input;
using ThixData.Core.Formats;
using ThixData.Core.Model;
using ThixOffice.Core.Commands;
using ThixOffice.Core.Infrastructure;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Shell;

namespace ThixData.Editor;

/// <summary>
/// ThixData's commands, with Access's keys where it has them: Strg+F Suchen, Strg+H Ersetzen, Strg++ Neuer Datensatz, Umschalt+Eingabe Datensatz
/// speichern, Umschalt+F9 Alle aktualisieren, F11 Navigationsbereich, Strg+C/X/V. Every command acts on the current tab of the editor
/// (<see cref="DataEditor"/>); the logic is the session's (ThixData.Core).
/// </summary>
public static class DataCommands
{
    public static void Add(OfficeWindow window)
    {
        DataEditor? Editor() => window.Editor as DataEditor;
        DatasheetView? Sheet() => Editor()?.Datasheet;
        DatasheetView? TableSheet() => Editor()?.Current as DatasheetView is { Kind: DataObjectKind.Table } sheet ? sheet : null;
        var commands = window.Commands;
        void Add(OfficeCommand command) => commands.Add(command);

        // Ansichten
        Add(new OfficeCommand(DataCommandIds.View, T("Ansicht", "View"), () => Toggle(Editor()))
        {
            Icon = "eye",
            Description = T("Wechselt zwischen Datenblattansicht und Entwurfsansicht (bei Abfragen: SQL-Ansicht).", "Switches between Datasheet View and Design View (queries: SQL View)."),
            CanExecute = () => Editor()?.Current is DatasheetView { Kind: DataObjectKind.Table } or TableDesignView or QueryView,
            Keywords = IsGerman ? ["Entwurfsansicht", "Datenblattansicht", "SQL"] : ["Design View", "Datasheet View", "SQL"],
        });
        Add(new OfficeCommand(DataCommandIds.ViewDatasheet, T("Datenblattansicht", "Datasheet View"), () => Editor()?.SwitchView(DataView.Datasheet))
        {
            Icon = "table",
            CanExecute = () => Editor()?.Current is { Kind: DataObjectKind.Table or DataObjectKind.Query, View: not DataView.Datasheet },
            IsChecked = () => Editor()?.Current?.View == DataView.Datasheet,
        });
        Add(new OfficeCommand(DataCommandIds.ViewDesign, T("Entwurfsansicht", "Design View"), () => Editor()?.SwitchView(DataView.Design))
        {
            Icon = "settings",
            CanExecute = () => Editor()?.Current is { Kind: DataObjectKind.Table, View: not DataView.Design },
            IsChecked = () => Editor()?.Current?.View == DataView.Design,
        });
        Add(new OfficeCommand(DataCommandIds.ViewSql, T("SQL-Ansicht", "SQL View"), () => Editor()?.SwitchView(DataView.Sql))
        {
            Icon = "code",
            CanExecute = () => Editor()?.Current is { Kind: DataObjectKind.Query, View: not DataView.Sql },
            IsChecked = () => Editor()?.Current?.View == DataView.Sql,
        });

        // Zwischenablage
        Add(new OfficeCommand(DataCommandIds.Copy, T("Kopieren", "Copy"), async () => await CopyAsync(window, Sheet(), cut: false))
        {
            Icon = "copy",
            Shortcut = "Ctrl+C",
            YieldsToTextField = true,
            CanExecute = () => Sheet() is not null,
        });
        Add(new OfficeCommand(DataCommandIds.Cut, T("Ausschneiden", "Cut"), async () => await CopyAsync(window, Sheet(), cut: true))
        {
            Icon = "cut",
            Shortcut = "Ctrl+X",
            YieldsToTextField = true,
            CanExecute = () => Sheet() is { Source.CanEdit: true },
        });
        Add(new OfficeCommand(DataCommandIds.Paste, T("Einfügen", "Paste"), async () =>
        {
            if (Sheet() is { } sheet && window.Clipboard is { } clipboard && await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(clipboard) is { } text)
            {
                sheet.Paste(text);
            }
        })
        {
            Icon = "paste",
            Shortcut = "Ctrl+V",
            YieldsToTextField = true,
            CanExecute = () => Sheet() is { Source.CanEdit: true },
        });

        // Sortieren und Filtern
        Add(new OfficeCommand(DataCommandIds.SortAscending, T("Aufsteigend", "Ascending"), () => Sheet()?.Sort(false))
        {
            Icon = "sort-asc",
            Description = T("Sortiert die Datensätze nach dem aktuellen Feld aufsteigend (A bis Z, klein nach groß).", "Sorts the records by the current field in ascending order (A to Z, smallest to largest)."),
            CanExecute = () => Sheet() is { Source.Fields.Count: > 0 },
        });
        Add(new OfficeCommand(DataCommandIds.SortDescending, T("Absteigend", "Descending"), () => Sheet()?.Sort(true))
        {
            Icon = "sort-desc",
            Description = T("Sortiert die Datensätze nach dem aktuellen Feld absteigend (Z bis A, groß nach klein).", "Sorts the records by the current field in descending order (Z to A, largest to smallest)."),
            CanExecute = () => Sheet() is { Source.Fields.Count: > 0 },
        });
        Add(new OfficeCommand(DataCommandIds.SortClear, T("Sortierung entfernen", "Remove Sort"), () => Sheet()?.ClearSort())
        {
            Icon = "sort",
            CanExecute = () => Sheet() is { IsSorted: true },
        });
        Add(new OfficeCommand(DataCommandIds.FilterSelection, T("Auswahl: Ist gleich", "Selection: Equals"), () => Sheet()?.FilterBySelection(equal: true))
        {
            Icon = "filter",
            Description = T("Zeigt nur Datensätze, deren Feld denselben Wert wie die aktuelle Zelle hat.", "Shows only records whose field has the same value as the current cell."),
            CanExecute = () => Sheet() is { Grid.IsNewRow: false, Source.Count: > 0 },
            Keywords = IsGerman ? ["Auswahlbasierter Filter", "Filter"] : ["Filter by selection", "Filter"],
        });
        Add(new OfficeCommand(DataCommandIds.FilterSelectionNot, T("Auswahl: Ist nicht gleich", "Selection: Does Not Equal"), () => Sheet()?.FilterBySelection(equal: false))
        {
            Icon = "filter",
            CanExecute = () => Sheet() is { Grid.IsNewRow: false, Source.Count: > 0 },
            IsSearchable = false,
        });
        Add(new OfficeCommand(DataCommandIds.FilterColumn, T("Filter", "Filter"), async () =>
        {
            if (Sheet() is { Source.Fields.Count: > 0 } sheet)
            {
                var dialog = new FilterDialog(sheet.Source.Fields[sheet.Grid.CurrentColumn]);
                if (await dialog.ShowAsync(window) && dialog.Result is { } filter)
                {
                    sheet.AddFilter(filter);
                }
            }
        })
        {
            Icon = "filter",
            Description = T("Filtert die Datensätze nach einer Bedingung für das aktuelle Feld (Text-, Zahlen-, Datumsfilter).", "Filters the records by a condition for the current field (text, number, date filters)."),
            CanExecute = () => Sheet() is { Source.Fields.Count: > 0 },
        });
        Add(new OfficeCommand(DataCommandIds.FilterToggle, T("Filter ein/aus", "Toggle Filter"), () => Sheet()?.ToggleFilter())
        {
            Icon = "filter",
            CanExecute = () => Sheet() is { HasFilter: true },
            IsChecked = () => Sheet() is { IsFiltered: true },
        });
        Add(new OfficeCommand(DataCommandIds.FilterClear, T("Alle Filter löschen", "Clear All Filters"), () => Sheet()?.ClearFilters())
        {
            Icon = "x",
            CanExecute = () => Sheet() is { HasFilter: true },
        });

        // Datensätze
        Add(new OfficeCommand(DataCommandIds.Refresh, T("Alle aktualisieren", "Refresh All"), () => Refresh(Editor()))
        {
            Icon = "refresh",
            Shortcut = "Shift+F9",
            Description = T("Liest die Datensätze neu ein (eine neue Sortierung ordnet neue Datensätze ein).", "Reads the records again (a new sort puts new records in order)."),
            CanExecute = () => Editor()?.Current is not null,
        });
        Add(new OfficeCommand(DataCommandIds.NewRecord, T("Neu", "New"), () => TableSheet()?.GoToNewRow())
        {
            Icon = "plus",
            Shortcut = "Ctrl+OemPlus",
            Description = T("Springt zum neuen (leeren) Datensatz am Ende.", "Goes to the new (blank) record at the end."),
            CanExecute = () => TableSheet() is { Source.CanAdd: true },
            Keywords = IsGerman ? ["Neuer Datensatz", "Datensatz hinzufügen"] : ["New record", "Add record"],
        });
        Add(new OfficeCommand(DataCommandIds.SaveRecord, T("Speichern", "Save"), () => TableSheet()?.Leave())
        {
            Icon = "check",
            Shortcut = "Shift+Enter",
            Description = T("Speichert den Datensatz, der gerade bearbeitet wird.", "Saves the record being edited."),
            CanExecute = () => TableSheet() is { Grid: { } grid } && (grid.IsEditing || grid.HasPendingRow),
            Keywords = IsGerman ? ["Datensatz speichern"] : ["Save record"],
        });
        Add(new OfficeCommand(DataCommandIds.DeleteRecord, T("Löschen", "Delete"), async () =>
        {
            if (TableSheet() is { } sheet)
            {
                await sheet.DeleteRowsAsync();
            }
        })
        {
            Icon = "trash",
            Description = T("Löscht die markierten Datensätze (oder den aktuellen).", "Deletes the selected records (or the current one)."),
            CanExecute = () => TableSheet() is { Source.CanDelete: true } sheet && (sheet.Grid.TargetRows.Count > 0 || sheet.Grid.HasPendingRow),
            Keywords = IsGerman ? ["Datensatz löschen"] : ["Delete record"],
        });
        Add(new OfficeCommand(DataCommandIds.SelectAll, T("Alle Datensätze auswählen", "Select All Records"), () => Sheet()?.Grid.SelectAll())
        {
            Icon = "list-checks",
            Shortcut = "Ctrl+A",
            YieldsToTextField = true,
            CanExecute = () => Sheet() is { Source.Count: > 0 },
        });
        Add(new OfficeCommand(DataCommandIds.Find, T("Suchen", "Find"), async () =>
        {
            if (Sheet() is { } sheet)
            {
                await new FindReplaceDialog(sheet, replace: false).ShowAsync(window);
            }
        })
        {
            Icon = "search",
            Shortcut = "Ctrl+F",
            CanExecute = () => Sheet() is not null,
        });
        Add(new OfficeCommand(DataCommandIds.Replace, T("Ersetzen", "Replace"), async () =>
        {
            if (Sheet() is { } sheet)
            {
                await new FindReplaceDialog(sheet, replace: true).ShowAsync(window);
            }
        })
        {
            Icon = "replace",
            Shortcut = "Ctrl+H",
            CanExecute = () => Sheet() is { Source.CanEdit: true },
        });

        // Erstellen
        Add(new OfficeCommand(DataCommandIds.CreateTable, T("Tabelle", "Table"), () => Editor()?.CreateTable())
        {
            Icon = "table",
            Description = T("Erstellt eine neue Tabelle mit dem Feld „ID“ (AutoWert) und öffnet sie in der Datenblattansicht.", "Creates a new table with the field “ID” (AutoNumber) and opens it in Datasheet View."),
            Keywords = IsGerman ? ["Neue Tabelle", "Tabelle erstellen"] : ["New table", "Create table"],
        });
        Add(new OfficeCommand(DataCommandIds.CreateTableDesign, T("Tabellenentwurf", "Table Design"), () => Editor()?.CreateTableDesign())
        {
            Icon = "settings",
            Description = T("Entwirft eine neue Tabelle Feld für Feld in der Entwurfsansicht.", "Designs a new table field by field in Design View."),
        });
        Add(new OfficeCommand(DataCommandIds.CreateQuery, T("Abfrageentwurf", "Query Design"), () => Editor()?.CreateQuery())
        {
            Icon = "search",
            Description = T("Erstellt eine neue Abfrage in der SQL-Ansicht.", "Creates a new query in SQL View."),
            Keywords = IsGerman ? ["Neue Abfrage", "SQL"] : ["New query", "SQL"],
        });

        // Externe Daten
        Add(new OfficeCommand(DataCommandIds.ImportCsv, T("Textdatei", "Text File"), async () => await ImportCsvAsync(window, Editor()))
        {
            Icon = "download",
            Description = T("Importiert eine Textdatei (CSV) als neue Tabelle.", "Imports a text file (CSV) as a new table."),
            Keywords = IsGerman ? ["CSV", "Importieren"] : ["CSV", "Import"],
        });
        Add(new OfficeCommand(DataCommandIds.ExportCsv, T("Textdatei", "Text File"), async () => await ExportCsvAsync(window, Editor()))
        {
            Icon = "upload",
            Description = T("Exportiert die Datensätze der aktuellen Tabelle oder Abfrage als Textdatei (CSV).", "Exports the records of the current table or query as a text file (CSV)."),
            Keywords = IsGerman ? ["CSV", "Exportieren"] : ["CSV", "Export"],
            CanExecute = () => Sheet() is not null || Editor()?.Navigation.Selected is { IsHeading: false, Kind: DataObjectKind.Table or DataObjectKind.Query },
        });

        // Datenbanktools
        Add(new OfficeCommand(DataCommandIds.Relationships, T("Beziehungen", "Relationships"), () => Editor()?.Open(DataObjectKind.Relationships, T("Beziehungen", "Relationships"), DataView.Relationships))
        {
            Icon = "network",
            Description = T("Zeigt die Beziehungen zwischen den Tabellen und bearbeitet sie.", "Shows the relationships between the tables and edits them."),
            Keywords = IsGerman ? ["Referentielle Integrität", "Fremdschlüssel"] : ["Referential integrity", "Foreign key"],
        });
        Add(new OfficeCommand(DataCommandIds.NavigationPane, T("Navigationsbereich", "Navigation Pane"), () => Editor()?.ToggleNavigation())
        {
            Icon = "sidebar",
            Shortcut = "F11",
            IsChecked = () => Editor()?.NavigationVisible == true,
        });

        // the navigation pane's menu
        Add(new OfficeCommand(DataCommandIds.NavigationOpen, T("Öffnen", "Open"), async () =>
        {
            if (Editor() is { } editor)
            {
                await editor.Navigation.OpenSelectedAsync();
            }
        })
        {
            Icon = "folder-open",
            IsSearchable = false,
            CanExecute = () => Editor()?.Navigation.Selected is { IsHeading: false },
        });
        Add(new OfficeCommand(DataCommandIds.NavigationDesign, T("Entwurfsansicht", "Design View"), () =>
        {
            if (Editor() is { Navigation.Selected: { IsHeading: false } item } editor)
            {
                editor.Open(item.Kind, item.Name, DataView.Design);
            }
        })
        {
            Icon = "settings",
            IsSearchable = false,
            CanExecute = () => Editor()?.Navigation.Selected is { IsHeading: false, Kind: DataObjectKind.Table or DataObjectKind.Query },
        });
        Add(new OfficeCommand(DataCommandIds.NavigationRename, T("Umbenennen", "Rename"), async () =>
        {
            if (Editor() is { Navigation.Selected: { IsHeading: false } item } editor)
            {
                await editor.RenameAsync(item);
            }
        })
        {
            Icon = "edit",
            IsSearchable = false,
            CanExecute = () => Editor()?.Navigation.Selected is { IsHeading: false, Kind: DataObjectKind.Table or DataObjectKind.Query },
        });
        Add(new OfficeCommand(DataCommandIds.NavigationDelete, T("Löschen", "Delete"), async () =>
        {
            if (Editor() is { Navigation.Selected: { IsHeading: false } item } editor)
            {
                await editor.DeleteAsync(item);
            }
        })
        {
            Icon = "trash",
            IsSearchable = false,
            CanExecute = () => Editor()?.Navigation.Selected is { IsHeading: false, Kind: DataObjectKind.Table or DataObjectKind.Query },
        });

        DataFieldCommands.Add(window);
    }

    private static void Toggle(DataEditor? editor)
    {
        switch (editor?.Current)
        {
            case DatasheetView:
                editor.SwitchView(DataView.Design);
                break;
            case TableDesignView:
                editor.SwitchView(DataView.Datasheet);
                break;
            case QueryView { View: DataView.Sql }:
                editor.SwitchView(DataView.Datasheet);
                break;
            case QueryView:
                editor.SwitchView(DataView.Sql);
                break;
        }
    }

    private static void Refresh(DataEditor? editor)
    {
        if (editor?.Current is not { } view || !view.Leave())
        {
            return;
        }

        if (view is QueryView { View: DataView.Datasheet } query)
        {
            _ = query.RunAsync();
            return;
        }

        view.Refresh(new ThixData.Core.Editing.DataChange(ThixData.Core.Editing.DataChangeKind.Schema));
    }

    private static async Task CopyAsync(OfficeWindow window, DatasheetView? sheet, bool cut)
    {
        if (sheet is null || window.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(sheet.CopyText());
        if (!cut)
        {
            return;
        }

        if (sheet.Grid.SelectedRows.Count > 0)
        {
            await sheet.DeleteRowsAsync();
        }
        else if (!sheet.Grid.IsNewRow && sheet.Source.CanEdit)
        {
            try
            {
                sheet.Grid.Store(sheet.Grid.CurrentRow, sheet.Grid.CurrentColumn, null);
            }
            catch (BusinessException exception)
            {
                window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
            }
        }
    }

    private static async Task ImportCsvAsync(OfficeWindow window, DataEditor? editor)
    {
        if (editor is null || !editor.LeaveAll())
        {
            return;
        }

        var path = await OfficeApplication.FileDialogs.PickFileAsync(window, T("Textdatei importieren", "Import Text File"), AppPaths.DocumentsFolder, T("Textdateien (CSV)", "Text files (CSV)"), [".csv", ".txt", ".tab"]);
        if (path is null)
        {
            return;
        }

        try
        {
            var name = DataCsv.Import(editor.Session, ThixOffice.Core.Business.DocumentFiles.ReadAll(path).ToArray(), Path.GetFileNameWithoutExtension(path));
            editor.Open(DataObjectKind.Table, name, DataView.Datasheet);
            window.ShowMessage(T($"„{Path.GetFileName(path)}“ wurde als Tabelle „{name}“ importiert.", $"“{Path.GetFileName(path)}” was imported as the table “{name}”."), InfoSeverity.Success, isClosable: true);
        }
        catch (BusinessException exception)
        {
            window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        }
    }

    private static async Task ExportCsvAsync(OfficeWindow window, DataEditor? editor)
    {
        if (editor is null)
        {
            return;
        }

        IReadOnlyList<FieldSchema> fields;
        IEnumerable<object?[]> rows;
        string name;
        if (editor.Datasheet is { } sheet && sheet.Leave())
        {
            fields = sheet.Source.Fields;
            rows = Enumerable.Range(0, sheet.Source.Count).Select(index => sheet.Source.Row(index) ?? new object?[fields.Count]);
            name = sheet.ObjectName;
        }
        else if (editor.Navigation.Selected is { IsHeading: false, Kind: DataObjectKind.Table } table)
        {
            var source = new TableDatasheetSource(editor.Session, table.Name);
            fields = source.Fields;
            rows = Enumerable.Range(0, source.Count).Select(index => source.Row(index) ?? new object?[source.Fields.Count]);
            name = table.Name;
        }
        else
        {
            return;
        }

        var path = await OfficeApplication.FileDialogs.PickExportTargetAsync(window, name + ".csv", AppPaths.DocumentsFolder, T("Textdatei (CSV)", "Text file (CSV)"), ".csv");
        if (path is null)
        {
            return;
        }

        try
        {
            var bytes = DataCsv.Export(fields, rows);
            ThixOffice.Core.Business.DocumentFiles.SaveAtomic(path, stream => stream.Write(bytes));
            window.ShowMessage(T($"„{name}“ wurde als „{Path.GetFileName(path)}“ exportiert.", $"“{name}” was exported as “{Path.GetFileName(path)}”."), InfoSeverity.Success, isClosable: true, T("Öffnen", "Open"), () => Ui.OpenExternal(path));
        }
        catch (BusinessException exception)
        {
            window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        }
    }
}
