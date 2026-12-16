using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Editing;
using ThixWrite.Core.Model;
using ThixWrite.Dialogs;

namespace ThixWrite.Editor;

/// <summary>
/// The commands of tables: Einfügen › Tabelle (the grid of the ribbon, the dialog), the contextual tabs Tabellenentwurf (Rahmen,
/// Schattierung) and Layout (Auswählen, Löschen, Einfügen, Zusammenführen, Zellengröße, Ausrichtung, Überschriften wiederholen).
/// They act on the editor's session; the ones of the contextual tabs only while the caret is in a table.
/// </summary>
public static class TableCommands
{
    /// <summary>The context of the contextual tabs (shown while the caret is in a table).</summary>
    public const string Context = "table";

    /// <summary>The borders menu, in Word's order: (id suffix, label, choice).</summary>
    public static IReadOnlyList<(string Id, string Label, BorderChoice Choice)> BorderChoices =>
    [
        ("bottom", T("Rahmenlinie unten", "Bottom Border"), BorderChoice.Bottom),
        ("top", T("Rahmenlinie oben", "Top Border"), BorderChoice.Top),
        ("left", T("Rahmenlinie links", "Left Border"), BorderChoice.Left),
        ("right", T("Rahmenlinie rechts", "Right Border"), BorderChoice.Right),
        ("none", T("Kein Rahmen", "No Border"), BorderChoice.None),
        ("all", T("Alle Rahmenlinien", "All Borders"), BorderChoice.All),
        ("outside", T("Rahmenlinien außen", "Outside Borders"), BorderChoice.Outside),
        ("inside", T("Rahmenlinien innen", "Inside Borders"), BorderChoice.Inside),
        ("insideH", T("Innere horizontale Rahmenlinie", "Inside Horizontal Border"), BorderChoice.InsideHorizontal),
        ("insideV", T("Innere vertikale Rahmenlinie", "Inside Vertical Border"), BorderChoice.InsideVertical),
    ];

    /// <summary>The nine alignments of Layout › Ausrichtung: (id suffix, label, vertical, horizontal).</summary>
    public static IReadOnlyList<(string Id, string Label, CellVerticalAlignment Vertical, ParagraphAlignment Horizontal)> CellAlignments =>
    [
        ("topLeft", T("Oben links ausrichten", "Align Top Left"), CellVerticalAlignment.Top, ParagraphAlignment.Left),
        ("topCenter", T("Oben zentriert ausrichten", "Align Top Center"), CellVerticalAlignment.Top, ParagraphAlignment.Center),
        ("topRight", T("Oben rechts ausrichten", "Align Top Right"), CellVerticalAlignment.Top, ParagraphAlignment.Right),
        ("centerLeft", T("Mitte links ausrichten", "Align Center Left"), CellVerticalAlignment.Center, ParagraphAlignment.Left),
        ("center", T("Zentriert ausrichten", "Align Center"), CellVerticalAlignment.Center, ParagraphAlignment.Center),
        ("centerRight", T("Mitte rechts ausrichten", "Align Center Right"), CellVerticalAlignment.Center, ParagraphAlignment.Right),
        ("bottomLeft", T("Unten links ausrichten", "Align Bottom Left"), CellVerticalAlignment.Bottom, ParagraphAlignment.Left),
        ("bottomCenter", T("Unten zentriert ausrichten", "Align Bottom Center"), CellVerticalAlignment.Bottom, ParagraphAlignment.Center),
        ("bottomRight", T("Unten rechts ausrichten", "Align Bottom Right"), CellVerticalAlignment.Bottom, ParagraphAlignment.Right),
    ];

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        EditingSession? Session() => Editor()?.Session;
        bool CanInsert() => Session() is { CurrentTable: null };
        bool InTable() => Session()?.CurrentTable is not null;
        void With(Action<EditingSession> action)
        {
            if (Session() is { } session)
            {
                action(session);
            }
        }

        var commands = window.Commands;
        commands.Add(new OfficeCommand(WriteCommandIds.InsertTable, T("Tabelle einfügen …", "Insert Table …"), () => Editor() is { } editor ? InsertTableDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "table", CanExecute = CanInsert,
            Description = T("Fügt eine Tabelle mit der gewählten Anzahl Spalten und Zeilen ein.", "Inserts a table with the chosen number of columns and rows."), Keywords = IsGerman ? ["tabelle", "raster", "zeilen", "spalten"] : ["table", "grid", "rows", "columns"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.TablePicker, T("Tabelle", "Table"), () => Task.CompletedTask)
        {
            Icon = "table", CanExecute = CanInsert, IsSearchable = false,
        });

        // Tabellenentwurf
        commands.Add(new OfficeCommand(WriteCommandIds.TableBorders, T("Rahmen", "Borders"), () => With(session => session.SetTableBorders(BorderChoice.All)))
        {
            Icon = "borders", CanExecute = InTable,
            Description = T("Rahmenlinien der markierten Zellen: alle, außen, innen, keine …", "Borders of the selected cells: all, outside, inside, none …"), Keywords = IsGerman ? ["rahmen", "linien", "gitter", "tabelle"] : ["borders", "lines", "grid", "table"],
        });
        foreach (var (id, label, choice) in BorderChoices)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.TableBorders}.{id}", label, () => With(session => session.SetTableBorders(choice)))
            {
                Icon = "borders", CanExecute = InTable, IsSearchable = false,
            });
        }

        commands.Add(new OfficeValueCommand(WriteCommandIds.TableShading, T("Schattierung", "Shading"), OfficeValueKind.Color,
            () => Session()?.CurrentCells is { } cells && Session()!.Document.ParagraphAt(Session()!.Selection.Active.Block)?.Cell is { } cell
                ? cells.Table.CellAt(cell.Row, cell.Cell).Shading?.VisibleFill is { } fill ? "#" + fill : null
                : null,
            value => With(session => session.SetTableCellShading(value)))
        {
            Icon = "fill", CanExecute = InTable,
            Description = T("Füllt die markierten Zellen mit einer Farbe.", "Fills the selected cells with a color."), Keywords = IsGerman ? ["füllfarbe", "hintergrund", "zelle", "farbe"] : ["fill color", "background", "cell", "color"],
        });

        // Layout – Tabelle, Zeilen und Spalten, Zusammenführen, Zellengröße, Ausrichtung, Daten
        commands.Add(new OfficeCommand(WriteCommandIds.TableSelect, T("Auswählen", "Select"), () => With(session => session.SelectWholeTable()))
        {
            Icon = "grid", CanExecute = InTable, Description = T("Markiert die Zelle, die Zeile, die Spalte oder die ganze Tabelle.", "Selects the cell, the row, the column or the whole table."),
        });
        Add(commands, WriteCommandIds.TableSelectCell, T("Zelle auswählen", "Select Cell"), "grid", InTable, () => With(session => session.SelectTableCell()));
        Add(commands, WriteCommandIds.TableSelectColumn, T("Spalte auswählen", "Select Column"), "columns", InTable, () => With(session => session.SelectTableColumn()));
        Add(commands, WriteCommandIds.TableSelectRow, T("Zeile auswählen", "Select Row"), "row-insert", InTable, () => With(session => session.SelectTableRow()));
        Add(commands, WriteCommandIds.TableSelectTable, T("Tabelle auswählen", "Select Table"), "table", InTable, () => With(session => session.SelectWholeTable()));

        commands.Add(new OfficeCommand(WriteCommandIds.TableDelete, T("Löschen", "Delete"), () => With(session => session.DeleteTableRows()))
        {
            Icon = "trash", CanExecute = InTable, Description = T("Löscht Zellen, Zeilen, Spalten oder die ganze Tabelle.", "Deletes cells, rows, columns or the whole table."),
        });
        commands.Add(new OfficeCommand(WriteCommandIds.TableDeleteCells, T("Zellen löschen …", "Delete Cells …"), () => Editor() is { } editor ? DeleteCellsDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "trash", CanExecute = InTable, IsSearchable = false,
        });
        Add(commands, WriteCommandIds.TableDeleteColumns, T("Spalten löschen", "Delete Columns"), "trash", InTable, () => With(session => session.DeleteTableColumns()), searchable: true);
        Add(commands, WriteCommandIds.TableDeleteRows, T("Zeilen löschen", "Delete Rows"), "trash", InTable, () => With(session => session.DeleteTableRows()), searchable: true);
        Add(commands, WriteCommandIds.TableDeleteTable, T("Tabelle löschen", "Delete Table"), "trash", InTable, () => With(session => session.DeleteTable()), searchable: true);

        Add(commands, WriteCommandIds.TableInsertAbove, T("Darüber einfügen", "Insert Above"), "row-insert", InTable, () => With(session => session.InsertTableRows(below: false)), searchable: true,
            description: T("Fügt über der Markierung so viele Zeilen ein, wie markiert sind.", "Inserts as many rows above the selection as are selected."));
        Add(commands, WriteCommandIds.TableInsertBelow, T("Darunter einfügen", "Insert Below"), "row-insert", InTable, () => With(session => session.InsertTableRows(below: true)), searchable: true,
            description: T("Fügt unter der Markierung so viele Zeilen ein, wie markiert sind.", "Inserts as many rows below the selection as are selected."));
        Add(commands, WriteCommandIds.TableInsertLeft, T("Links einfügen", "Insert Left"), "column-insert", InTable, () => With(session => session.InsertTableColumns(right: false)), searchable: true,
            description: T("Fügt links der Markierung Spalten ein; die Tabelle bleibt so breit.", "Inserts columns to the left of the selection; the table keeps its width."));
        Add(commands, WriteCommandIds.TableInsertRight, T("Rechts einfügen", "Insert Right"), "column-insert", InTable, () => With(session => session.InsertTableColumns(right: true)), searchable: true,
            description: T("Fügt rechts der Markierung Spalten ein; die Tabelle bleibt so breit.", "Inserts columns to the right of the selection; the table keeps its width."));

        commands.Add(new OfficeCommand(WriteCommandIds.TableMerge, T("Zellen verbinden", "Merge Cells"), () => With(session => session.MergeTableCells()))
        {
            Icon = "merge-cells", CanExecute = () => Session()?.CanMergeTableCells == true,
            Description = T("Verbindet die markierten Zellen zu einer.", "Merges the selected cells into one."), Keywords = IsGerman ? ["verbinden", "zusammenführen", "zellen"] : ["merge", "combine", "cells"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.TableSplit, T("Zellen teilen …", "Split Cells …"), () => Editor() is { } editor ? SplitCellsDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "split-cells", CanExecute = InTable,
            Description = T("Teilt die Zelle in mehrere Spalten.", "Splits the cell into several columns."), Keywords = IsGerman ? ["teilen", "aufteilen", "zellen"] : ["split", "divide", "cells"],
        });

        Add(commands, WriteCommandIds.TableDistributeRows, T("Zeilen verteilen", "Distribute Rows"), "row-insert", InTable, () =>
        {
            if (Editor() is { } editor)
            {
                editor.Session.DistributeTableRows(editor.AverageRowHeight());
            }
        }, searchable: true, description: T("Gibt den markierten Zeilen dieselbe Höhe.", "Gives the selected rows the same height."));
        Add(commands, WriteCommandIds.TableDistributeColumns, T("Spalten verteilen", "Distribute Columns"), "columns", InTable, () => With(session => session.DistributeTableColumns()), searchable: true,
            description: T("Gibt den markierten Spalten (sonst allen) dieselbe Breite.", "Gives the selected columns (otherwise all) the same width."));

        foreach (var (id, label, vertical, horizontal) in CellAlignments)
        {
            var icon = horizontal switch { ParagraphAlignment.Center => "align-center", ParagraphAlignment.Right => "align-right", _ => "align-left" };
            commands.Add(new OfficeCommand($"{WriteCommandIds.TableAlign}.{id}", label, () => With(session => session.SetTableCellAlignment(vertical, horizontal)))
            {
                Icon = icon, CanExecute = InTable, IsSearchable = false,
                IsChecked = () => CaretAlignment(Session()) == (vertical, horizontal),
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.TableRepeatHeader, T("Überschriften wiederholen", "Repeat Header Rows"), () =>
        {
            With(session => session.SetRepeatHeaderRows(!IsHeaderRow(session)));
        })
        {
            Icon = "header", CanExecute = InTable, IsChecked = () => Session() is { } session && IsHeaderRow(session),
            Description = T("Wiederholt die markierten obersten Zeilen auf jeder Seite, über die die Tabelle läuft.", "Repeats the selected top rows on every page the table runs across."), Keywords = IsGerman ? ["kopfzeile", "überschrift", "wiederholen", "tabelle"] : ["header row", "heading", "repeat", "table"],
        });
    }

    private static void Add(OfficeCommandRegistry commands, string id, string label, string icon, Func<bool> canExecute, Action run, bool searchable = false, string? description = null) =>
        commands.Add(new OfficeCommand(id, label, run) { Icon = icon, CanExecute = canExecute, IsSearchable = searchable, Description = description });

    private static bool IsHeaderRow(EditingSession session) =>
        session.Document.ParagraphAt(session.Selection.Active.Block)?.Cell is { } cell && cell.Table.Rows[cell.Row].Properties.IsHeader;

    private static (CellVerticalAlignment, ParagraphAlignment)? CaretAlignment(EditingSession? session)
    {
        if (session?.Document.ParagraphAt(session.Selection.Active.Block) is not { Cell: { } cell } paragraph)
        {
            return null;
        }

        var vertical = cell.Table.CellAt(cell.Row, cell.Cell).VerticalAlignment ?? CellVerticalAlignment.Top;
        var horizontal = session.Resolver.ResolveParagraph(paragraph).Alignment;
        return (vertical, horizontal == ParagraphAlignment.Justify ? ParagraphAlignment.Left : horizontal);
    }
}
