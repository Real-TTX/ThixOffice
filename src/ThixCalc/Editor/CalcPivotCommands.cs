using ThixCalc.Core.Model.Pivot;
using ThixCalc.Dialogs;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;

namespace ThixCalc.Editor;

/// <summary>
/// The PivotTable commands: Einfügen › PivotTable, and the contextual tabs PivotTable-Analyse (Name, Aktualisieren Alt+F5, Alle
/// aktualisieren Strg+Alt+F5, Datenquelle ändern, Feldeinstellungen, Gruppieren, Löschen, Verschieben, Feldliste, Details) and
/// Entwurf (Teilergebnisse, Gesamtergebnisse, Berichtslayout, Zeilen-/Spaltenüberschriften, gebänderte Zeilen/Spalten,
/// Formatvorlagen). The logic is EditingSession's; commands only call it.
/// </summary>
public static class CalcPivotCommands
{
    /// <summary>The context of the PivotTable tabs (shown while the active cell is in a PivotTable).</summary>
    public const string Context = "pivot";

    public static void Add(OfficeWindow window)
    {
        CalcEditor? Editor() => window.Editor as CalcEditor;
        bool Ready() => Editor() is { Editing.IsEditing: false };
        PivotTable? Pivot() => Editor() is { Editing.IsEditing: false } editor && editor.Session.SelectedChart is null ? editor.Session.ActivePivot : null;
        bool InPivot() => Pivot() is not null;
        bool Editable() => Pivot() is { Unsupported: null };
        void Change(string label, Func<PivotTable, PivotTable> change)
        {
            if (Editor() is { } editor && Pivot() is { } pivot)
            {
                _ = editor.RunAsync(label, () => editor.Session.SetPivotOptions(pivot, change, label));
            }
        }

        var commands = window.Commands;
        commands.Add(new OfficeCommand(CalcCommandIds.InsertPivot, T("PivotTable", "PivotTable"), () => Editor() is { } editor ? InsertPivotDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "table", CanExecute = () => Ready() && !InPivot(), Keywords = IsGerman ? ["pivot", "pivottabelle", "kreuztabelle", "auswertung", "zusammenfassen"] : ["pivot", "pivot table", "crosstab", "analysis", "summarize"],
            Description = T("Fasst Daten in einer PivotTable zusammen: Felder in Zeilen, Spalten, Werte und Filter ziehen.", "Summarizes data in a PivotTable: drag fields into rows, columns, values and filters."),
        });

        // ===== PivotTable-Analyse =====
        commands.Add(new OfficeValueCommand(CalcCommandIds.PivotName, T("PivotTable-Name", "PivotTable Name"), OfficeValueKind.Text, () => Pivot()?.Name, value =>
        {
            if (Editor() is { } editor && Pivot() is { } pivot && value is { Length: > 0 } name && name != pivot.Name)
            {
                if (editor.Session.FindPivot(name) is not null)
                {
                    _ = QuestionDialog.ShowMessageAsync(window, T("PivotTable-Name", "PivotTable Name"), T("Eine PivotTable mit diesem Namen gibt es schon.", "A PivotTable with this name already exists."));
                    return;
                }

                _ = editor.RunAsync(T("PivotTable umbenennen", "Rename PivotTable"), () => editor.Session.SetPivotOptions(pivot, table => table with { Name = name }, T("PivotTable umbenennen", "Rename PivotTable")));
            }
        })
        {
            CanExecute = Editable, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotRefresh, T("Aktualisieren", "Refresh"), () => Editor() is { } editor && Pivot() is { } pivot ? editor.RunAsync(T("Aktualisieren", "Refresh"), () => editor.Session.RefreshPivot(pivot)) : Task.CompletedTask)
        {
            Icon = "refresh", Shortcut = "Alt+F5", CanExecute = Editable, Keywords = IsGerman ? ["pivot aktualisieren", "neu laden"] : ["refresh pivot", "reload"],
            Description = T("Liest die Datenquelle der PivotTable neu ein.", "Reads the data source of the PivotTable again."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotRefreshAll, T("Alle aktualisieren", "Refresh All"), () => Editor() is { } editor ? editor.RunAsync(T("Alle aktualisieren", "Refresh All"), editor.Session.RefreshAllPivots) : Task.CompletedTask)
        {
            Icon = "refresh", Shortcut = "Ctrl+Alt+F5", CanExecute = () => Ready() && Editor()!.Session.Workbook.PivotCaches.Count > 0, Keywords = IsGerman ? ["alle pivottabellen aktualisieren"] : ["refresh all pivot tables"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotChangeSource, T("Datenquelle ändern", "Change Data Source"), () => Editor() is { } editor && Pivot() is { } pivot ? PivotReferenceDialog.SourceAsync(window, editor, pivot) : Task.CompletedTask)
        {
            Icon = "database", CanExecute = Editable, Keywords = IsGerman ? ["quelle der pivottabelle", "bereich ändern"] : ["pivot table source", "change range"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotFieldSettings, T("Feldeinstellungen", "Field Settings"), () => Editor()?.ActiveFieldSettingsAsync() ?? Task.CompletedTask)
        {
            Icon = "settings", CanExecute = () => Editable() && Editor()!.ActivePivotField() is not null,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotValueSettings, T("Wertfeldeinstellungen", "Value Field Settings"), () => Editor()?.ActiveValueSettingsAsync() ?? Task.CompletedTask)
        {
            Icon = "sum", CanExecute = () => Editable() && Editor()!.ActivePivotValue() is not null, Keywords = IsGerman ? ["werte zusammenfassen nach", "werte anzeigen als"] : ["summarize values by", "show values as"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotGroup, T("Gruppieren", "Group"), () => Editor() is { } editor && Pivot() is { } pivot && editor.ActivePivotField() is { } field ? PivotGroupDialog.ShowAsync(window, editor, pivot, field) : Task.CompletedTask)
        {
            Icon = "layers", CanExecute = () => Editable() && Editor()!.ActivePivotField() is { } field && Editor()!.Session.Workbook.FindPivotCache(Pivot()!.CacheId)!.Fields[field].IsNumeric,
            Keywords = IsGerman ? ["nach monaten gruppieren", "jahre", "quartale"] : ["group by months", "years", "quarters"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotUngroup, T("Gruppierung aufheben", "Ungroup"), () =>
        {
            if (Editor() is { } editor && Pivot() is { } pivot && editor.ActivePivotField() is { } field)
            {
                _ = editor.RunAsync(T("Gruppierung aufheben", "Ungroup"), () => editor.Session.UngroupPivotField(pivot, field));
            }
        })
        {
            Icon = "layers", CanExecute = () => Editable() && Editor()!.ActivePivotField() is { } field && Pivot()!.Fields[field].IsGrouped,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotDelete, T("PivotTable löschen", "Delete PivotTable"), async () =>
        {
            if (Editor() is { } editor && Pivot() is { } pivot
                && await QuestionDialog.ConfirmAsync(window, T("PivotTable löschen", "Delete PivotTable"), F("Möchten Sie die PivotTable „{0}“ löschen?", "Do you want to delete the PivotTable “{0}”?", pivot.Name), T("Löschen", "Delete")))
            {
                await editor.RunAsync(T("PivotTable löschen", "Delete PivotTable"), () => editor.Session.DeletePivot(pivot));
            }
        })
        {
            Icon = "trash", CanExecute = InPivot,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotMove, T("PivotTable verschieben", "Move PivotTable"), () => Editor() is { } editor && Pivot() is { } pivot ? PivotReferenceDialog.MoveAsync(window, editor, pivot) : Task.CompletedTask)
        {
            Icon = "external", CanExecute = Editable,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotFieldList, T("Feldliste", "Field List"), () => Editor()?.ShowFieldList(!Editor()!.FieldListVisible))
        {
            Icon = "sidebar", CanExecute = InPivot, IsChecked = () => Editor()?.FieldListVisible == true, Keywords = IsGerman ? ["pivottable-felder", "felder anzeigen"] : ["pivottable fields", "show fields"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PivotDetails, T("Details anzeigen", "Show Details"), () => Editor() is { } editor ? editor.RunAsync(T("Details anzeigen", "Show Details"), () => editor.Session.ShowPivotDetails(editor.Session.ActiveCell)) : Task.CompletedTask)
        {
            Icon = "table", CanExecute = () => Editable() && Editor()!.ActivePivotValue() is not null, IsSearchable = false,
        });
        foreach (var (id, label, descending) in new[] { (CalcCommandIds.PivotSortAscending, T("Von A bis Z sortieren", "Sort A to Z"), false), (CalcCommandIds.PivotSortDescending, T("Von Z bis A sortieren", "Sort Z to A"), true) })
        {
            var down = descending;
            commands.Add(new OfficeCommand(id, label, () =>
            {
                if (Editor() is not { } editor || Pivot() is not { } pivot)
                {
                    return;
                }

                if (editor.ActivePivotValue() is { } data && editor.ActivePivotRowField() is { } rowField)
                {
                    _ = editor.RunAsync(T("Sortieren", "Sort"), () => editor.Session.ChangePivotField(pivot, rowField, field => field with { Sort = new PivotSort(down, data) }, T("Sortieren", "Sort")));
                }
                else if (editor.ActivePivotField() is { } field)
                {
                    _ = editor.RunAsync(T("Sortieren", "Sort"), () => editor.Session.ChangePivotField(pivot, field, settings => settings with { Sort = new PivotSort(down) }, T("Sortieren", "Sort")));
                }
            })
            {
                Icon = descending ? "sort-desc" : "sort-asc", CanExecute = Editable, IsSearchable = false,
            });
        }

        // ===== Entwurf =====
        commands.Add(new OfficeCommand(CalcCommandIds.PivotSubtotals, T("Teilergebnisse", "Subtotals"), () => { }) { Icon = "list", CanExecute = Editable, IsSearchable = false });
        foreach (var (suffix, label, on, top) in new[] { ("none", T("Teilergebnisse nicht anzeigen", "Do Not Show Subtotals"), false, true), ("bottom", T("Alle Teilergebnisse unten in der Gruppe anzeigen", "Show All Subtotals at Bottom of Group"), true, false), ("top", T("Alle Teilergebnisse oben in der Gruppe anzeigen", "Show All Subtotals at Top of Group"), true, true) })
        {
            var (show, atTop, name) = (on, top, label);
            commands.Add(new OfficeCommand($"{CalcCommandIds.PivotSubtotals}.{suffix}", label, () => Change(T("Teilergebnisse", "Subtotals"), table => table with
            {
                Fields = [.. table.Fields.Select(field => field with { Subtotals = show })],
                SubtotalsAtTop = atTop,
            }))
            {
                CanExecute = Editable, IsSearchable = false,
                IsChecked = () => Pivot() is { } pivot && (show ? pivot.RowFields.Any(field => field >= 0 && pivot.Fields[field].Subtotals) && pivot.SubtotalsAtTop == atTop : pivot.RowFields.All(field => field < 0 || !pivot.Fields[field].Subtotals)),
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.PivotGrandTotals, T("Gesamtergebnisse", "Grand Totals"), () => { }) { Icon = "sum", CanExecute = Editable, IsSearchable = false });
        foreach (var (suffix, label, rows, columns) in new[] { ("off", T("Für Zeilen und Spalten deaktiviert", "Off for Rows and Columns"), false, false), ("both", T("Für Zeilen und Spalten aktiviert", "On for Rows and Columns"), true, true), ("rows", T("Nur für Zeilen aktiviert", "On for Rows Only"), true, false), ("columns", T("Nur für Spalten aktiviert", "On for Columns Only"), false, true) })
        {
            var (forRows, forColumns) = (rows, columns);
            commands.Add(new OfficeCommand($"{CalcCommandIds.PivotGrandTotals}.{suffix}", label, () => Change(T("Gesamtergebnisse", "Grand Totals"), table => table with { RowGrandTotals = forRows, ColumnGrandTotals = forColumns }))
            {
                CanExecute = Editable, IsSearchable = false, IsChecked = () => Pivot() is { } pivot && pivot.RowGrandTotals == forRows && pivot.ColumnGrandTotals == forColumns,
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.PivotLayout, T("Berichtslayout", "Report Layout"), () => { }) { Icon = "grid", CanExecute = Editable, IsSearchable = false });
        foreach (var (suffix, label, layout) in new[] { ("compact", T("In Kurzformat anzeigen", "Show in Compact Form"), PivotLayout.Compact), ("outline", T("In Gliederungsformat anzeigen", "Show in Outline Form"), PivotLayout.Outline), ("tabular", T("In Tabellenformat anzeigen", "Show in Tabular Form"), PivotLayout.Tabular) })
        {
            var chosen = layout;
            commands.Add(new OfficeCommand($"{CalcCommandIds.PivotLayout}.{suffix}", label, () => Change(T("Berichtslayout", "Report Layout"), table => table with { Layout = chosen }))
            {
                CanExecute = Editable, IsSearchable = false, IsChecked = () => Pivot()?.Layout == chosen,
            });
        }

        commands.Add(new OfficeCommand($"{CalcCommandIds.PivotLayout}.repeat", T("Alle Elementnamen wiederholen", "Repeat All Item Labels"), () => Change(T("Berichtslayout", "Report Layout"), table => table with { RepeatLabels = true }))
        {
            CanExecute = Editable, IsSearchable = false, IsChecked = () => Pivot()?.RepeatLabels == true,
        });
        commands.Add(new OfficeCommand($"{CalcCommandIds.PivotLayout}.norepeat", T("Elementnamen nicht wiederholen", "Do Not Repeat Item Labels"), () => Change(T("Berichtslayout", "Report Layout"), table => table with { RepeatLabels = false }))
        {
            CanExecute = Editable, IsSearchable = false, IsChecked = () => Pivot()?.RepeatLabels == false,
        });
        foreach (var (id, label, isOn, toggle) in new (string, string, Func<PivotTable, bool>, Func<PivotTable, PivotTable>)[]
                 {
                     (CalcCommandIds.PivotRowHeaders, T("Zeilenüberschriften", "Row Headers"), table => table.RowHeaders, table => table with { RowHeaders = !table.RowHeaders }),
                     (CalcCommandIds.PivotColumnHeaders, T("Spaltenüberschriften", "Column Headers"), table => table.ColumnHeaders, table => table with { ColumnHeaders = !table.ColumnHeaders }),
                     (CalcCommandIds.PivotBandedRows, T("Gebänderte Zeilen", "Banded Rows"), table => table.BandedRows, table => table with { BandedRows = !table.BandedRows }),
                     (CalcCommandIds.PivotBandedColumns, T("Gebänderte Spalten", "Banded Columns"), table => table.BandedColumns, table => table with { BandedColumns = !table.BandedColumns }),
                 })
        {
            var (name, test, apply) = (label, isOn, toggle);
            commands.Add(new OfficeCommand(id, label, () => Change(name, apply))
            {
                CanExecute = Editable, IsChecked = () => Pivot() is { } pivot && test(pivot), IsSearchable = false,
            });
        }

        commands.Add(new OfficeValueCommand(CalcCommandIds.PivotStyles, T("PivotTable-Formatvorlagen", "PivotTable Styles"), OfficeValueKind.Choice, () => Pivot()?.Style, value =>
        {
            if (value is not null)
            {
                Change(T("PivotTable-Formatvorlage", "PivotTable Style"), table => table with { Style = value });
            }
        })
        {
            Icon = "template", Options = [.. PivotStyles.Gallery.Select(style => style.Id)], CanExecute = Editable, IsSearchable = false,
        });
    }
}
