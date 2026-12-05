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
        Add(new OfficeCommand(DataCommandIds.View, "Ansicht", () => Toggle(Editor()))
        {
            Icon = "eye",
            Description = "Wechselt zwischen Datenblattansicht und Entwurfsansicht (bei Abfragen: SQL-Ansicht).",
            CanExecute = () => Editor()?.Current is DatasheetView { Kind: DataObjectKind.Table } or TableDesignView or QueryView,
            Keywords = ["Entwurfsansicht", "Datenblattansicht", "SQL"],
        });
        Add(new OfficeCommand(DataCommandIds.ViewDatasheet, "Datenblattansicht", () => Editor()?.SwitchView(DataView.Datasheet))
        {
            Icon = "table",
            CanExecute = () => Editor()?.Current is { Kind: DataObjectKind.Table or DataObjectKind.Query, View: not DataView.Datasheet },
            IsChecked = () => Editor()?.Current?.View == DataView.Datasheet,
        });
        Add(new OfficeCommand(DataCommandIds.ViewDesign, "Entwurfsansicht", () => Editor()?.SwitchView(DataView.Design))
        {
            Icon = "settings",
            CanExecute = () => Editor()?.Current is { Kind: DataObjectKind.Table, View: not DataView.Design },
            IsChecked = () => Editor()?.Current?.View == DataView.Design,
        });
        Add(new OfficeCommand(DataCommandIds.ViewSql, "SQL-Ansicht", () => Editor()?.SwitchView(DataView.Sql))
        {
            Icon = "code",
            CanExecute = () => Editor()?.Current is { Kind: DataObjectKind.Query, View: not DataView.Sql },
            IsChecked = () => Editor()?.Current?.View == DataView.Sql,
        });

        // Zwischenablage
        Add(new OfficeCommand(DataCommandIds.Copy, "Kopieren", async () => await CopyAsync(window, Sheet(), cut: false))
        {
            Icon = "copy",
            Shortcut = "Ctrl+C",
            YieldsToTextField = true,
            CanExecute = () => Sheet() is not null,
        });
        Add(new OfficeCommand(DataCommandIds.Cut, "Ausschneiden", async () => await CopyAsync(window, Sheet(), cut: true))
        {
            Icon = "cut",
            Shortcut = "Ctrl+X",
            YieldsToTextField = true,
            CanExecute = () => Sheet() is { Source.CanEdit: true },
        });
        Add(new OfficeCommand(DataCommandIds.Paste, "Einfügen", async () =>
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
        Add(new OfficeCommand(DataCommandIds.SortAscending, "Aufsteigend", () => Sheet()?.Sort(false))
        {
            Icon = "sort-asc",
            Description = "Sortiert die Datensätze nach dem aktuellen Feld aufsteigend (A bis Z, klein nach groß).",
            CanExecute = () => Sheet() is { Source.Fields.Count: > 0 },
        });
        Add(new OfficeCommand(DataCommandIds.SortDescending, "Absteigend", () => Sheet()?.Sort(true))
        {
            Icon = "sort-desc",
            Description = "Sortiert die Datensätze nach dem aktuellen Feld absteigend (Z bis A, groß nach klein).",
            CanExecute = () => Sheet() is { Source.Fields.Count: > 0 },
        });
        Add(new OfficeCommand(DataCommandIds.SortClear, "Sortierung entfernen", () => Sheet()?.ClearSort())
        {
            Icon = "sort",
            CanExecute = () => Sheet() is { IsSorted: true },
        });
        Add(new OfficeCommand(DataCommandIds.FilterSelection, "Auswahl: Ist gleich", () => Sheet()?.FilterBySelection(equal: true))
        {
            Icon = "filter",
            Description = "Zeigt nur Datensätze, deren Feld denselben Wert wie die aktuelle Zelle hat.",
            CanExecute = () => Sheet() is { Grid.IsNewRow: false, Source.Count: > 0 },
            Keywords = ["Auswahlbasierter Filter", "Filter"],
        });
        Add(new OfficeCommand(DataCommandIds.FilterSelectionNot, "Auswahl: Ist nicht gleich", () => Sheet()?.FilterBySelection(equal: false))
        {
            Icon = "filter",
            CanExecute = () => Sheet() is { Grid.IsNewRow: false, Source.Count: > 0 },
            IsSearchable = false,
        });
        Add(new OfficeCommand(DataCommandIds.FilterColumn, "Filter", async () =>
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
            Description = "Filtert die Datensätze nach einer Bedingung für das aktuelle Feld (Text-, Zahlen-, Datumsfilter).",
            CanExecute = () => Sheet() is { Source.Fields.Count: > 0 },
        });
        Add(new OfficeCommand(DataCommandIds.FilterToggle, "Filter ein/aus", () => Sheet()?.ToggleFilter())
        {
            Icon = "filter",
            CanExecute = () => Sheet() is { HasFilter: true },
            IsChecked = () => Sheet() is { IsFiltered: true },
        });
        Add(new OfficeCommand(DataCommandIds.FilterClear, "Alle Filter löschen", () => Sheet()?.ClearFilters())
        {
            Icon = "x",
            CanExecute = () => Sheet() is { HasFilter: true },
        });

        // Datensätze
        Add(new OfficeCommand(DataCommandIds.Refresh, "Alle aktualisieren", () => Refresh(Editor()))
        {
            Icon = "refresh",
            Shortcut = "Shift+F9",
            Description = "Liest die Datensätze neu ein (eine neue Sortierung ordnet neue Datensätze ein).",
            CanExecute = () => Editor()?.Current is not null,
        });
        Add(new OfficeCommand(DataCommandIds.NewRecord, "Neu", () => TableSheet()?.GoToNewRow())
        {
            Icon = "plus",
            Shortcut = "Ctrl+OemPlus",
            Description = "Springt zum neuen (leeren) Datensatz am Ende.",
            CanExecute = () => TableSheet() is { Source.CanAdd: true },
            Keywords = ["Neuer Datensatz", "Datensatz hinzufügen"],
        });
        Add(new OfficeCommand(DataCommandIds.SaveRecord, "Speichern", () => TableSheet()?.Leave())
        {
            Icon = "check",
            Shortcut = "Shift+Enter",
            Description = "Speichert den Datensatz, der gerade bearbeitet wird.",
            CanExecute = () => TableSheet() is { Grid: { } grid } && (grid.IsEditing || grid.HasPendingRow),
            Keywords = ["Datensatz speichern"],
        });
        Add(new OfficeCommand(DataCommandIds.DeleteRecord, "Löschen", async () =>
        {
            if (TableSheet() is { } sheet)
            {
                await sheet.DeleteRowsAsync();
            }
        })
        {
            Icon = "trash",
            Description = "Löscht die markierten Datensätze (oder den aktuellen).",
            CanExecute = () => TableSheet() is { Source.CanDelete: true } sheet && (sheet.Grid.TargetRows.Count > 0 || sheet.Grid.HasPendingRow),
            Keywords = ["Datensatz löschen"],
        });
        Add(new OfficeCommand(DataCommandIds.SelectAll, "Alle Datensätze auswählen", () => Sheet()?.Grid.SelectAll())
        {
            Icon = "list-checks",
            Shortcut = "Ctrl+A",
            YieldsToTextField = true,
            CanExecute = () => Sheet() is { Source.Count: > 0 },
        });
        Add(new OfficeCommand(DataCommandIds.Find, "Suchen", async () =>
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
        Add(new OfficeCommand(DataCommandIds.Replace, "Ersetzen", async () =>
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
        Add(new OfficeCommand(DataCommandIds.CreateTable, "Tabelle", () => Editor()?.CreateTable())
        {
            Icon = "table",
            Description = "Erstellt eine neue Tabelle mit dem Feld „ID“ (AutoWert) und öffnet sie in der Datenblattansicht.",
            Keywords = ["Neue Tabelle", "Tabelle erstellen"],
        });
        Add(new OfficeCommand(DataCommandIds.CreateTableDesign, "Tabellenentwurf", () => Editor()?.CreateTableDesign())
        {
            Icon = "settings",
            Description = "Entwirft eine neue Tabelle Feld für Feld in der Entwurfsansicht.",
        });
        Add(new OfficeCommand(DataCommandIds.CreateQuery, "Abfrageentwurf", () => Editor()?.CreateQuery())
        {
            Icon = "search",
            Description = "Erstellt eine neue Abfrage in der SQL-Ansicht.",
            Keywords = ["Neue Abfrage", "SQL"],
        });

        // Externe Daten
        Add(new OfficeCommand(DataCommandIds.ImportCsv, "Textdatei", async () => await ImportCsvAsync(window, Editor()))
        {
            Icon = "download",
            Description = "Importiert eine Textdatei (CSV) als neue Tabelle.",
            Keywords = ["CSV", "Importieren"],
        });
        Add(new OfficeCommand(DataCommandIds.ExportCsv, "Textdatei", async () => await ExportCsvAsync(window, Editor()))
        {
            Icon = "upload",
            Description = "Exportiert die Datensätze der aktuellen Tabelle oder Abfrage als Textdatei (CSV).",
            Keywords = ["CSV", "Exportieren"],
            CanExecute = () => Sheet() is not null || Editor()?.Navigation.Selected is { IsHeading: false, Kind: DataObjectKind.Table or DataObjectKind.Query },
        });

        // Datenbanktools
        Add(new OfficeCommand(DataCommandIds.Relationships, "Beziehungen", () => Editor()?.Open(DataObjectKind.Relationships, "Beziehungen", DataView.Relationships))
        {
            Icon = "network",
            Description = "Zeigt die Beziehungen zwischen den Tabellen und bearbeitet sie.",
            Keywords = ["Referentielle Integrität", "Fremdschlüssel"],
        });
        Add(new OfficeCommand(DataCommandIds.NavigationPane, "Navigationsbereich", () => Editor()?.ToggleNavigation())
        {
            Icon = "sidebar",
            Shortcut = "F11",
            IsChecked = () => Editor()?.NavigationVisible == true,
        });

        // the navigation pane's menu
        Add(new OfficeCommand(DataCommandIds.NavigationOpen, "Öffnen", async () =>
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
        Add(new OfficeCommand(DataCommandIds.NavigationDesign, "Entwurfsansicht", () =>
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
        Add(new OfficeCommand(DataCommandIds.NavigationRename, "Umbenennen", async () =>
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
        Add(new OfficeCommand(DataCommandIds.NavigationDelete, "Löschen", async () =>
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

        var path = await OfficeApplication.FileDialogs.PickFileAsync(window, "Textdatei importieren", AppPaths.DocumentsFolder, "Textdateien (CSV)", [".csv", ".txt", ".tab"]);
        if (path is null)
        {
            return;
        }

        try
        {
            var name = DataCsv.Import(editor.Session, ThixOffice.Core.Business.DocumentFiles.ReadAll(path).ToArray(), Path.GetFileNameWithoutExtension(path));
            editor.Open(DataObjectKind.Table, name, DataView.Datasheet);
            window.ShowMessage($"„{Path.GetFileName(path)}“ wurde als Tabelle „{name}“ importiert.", InfoSeverity.Success, isClosable: true);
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

        var path = await OfficeApplication.FileDialogs.PickExportTargetAsync(window, name + ".csv", AppPaths.DocumentsFolder, "Textdatei (CSV)", ".csv");
        if (path is null)
        {
            return;
        }

        try
        {
            var bytes = DataCsv.Export(fields, rows);
            ThixOffice.Core.Business.DocumentFiles.SaveAtomic(path, stream => stream.Write(bytes));
            window.ShowMessage($"„{name}“ wurde als „{Path.GetFileName(path)}“ exportiert.", InfoSeverity.Success, isClosable: true, "Öffnen", () => Ui.OpenExternal(path));
        }
        catch (BusinessException exception)
        {
            window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        }
    }
}
