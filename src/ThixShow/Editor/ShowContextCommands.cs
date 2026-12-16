using System.Globalization;
using Avalonia.Controls;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;
using ThixShow.Core.Editing;
using ThixShow.Core.Model;

namespace ThixShow.Editor;

/// <summary>
/// The commands of the contextual tabs: Formformat / Bildformat (Höhe, Breite in cm, Alternativtext) and Tabellenentwurf / Layout
/// (rows and columns, merge and split, Schattierung, the style options), plus the context menus of the slide and the thumbnails and
/// which contextual tabs show for the selection.
/// </summary>
internal static class ShowContextMenus
{
    public const string ShapeContext = "shape";
    public const string PictureContext = "picture";
    public const string TableContext = "table";
    public const string TextContext = "text";

    public const string ShapeFormatTab = "shapeFormat";
    public const string PictureFormatTab = "pictureFormat";
    public const string TableDesignTab = "tableDesign";
    public const string TableLayoutTab = "tableLayout";

    public const string Height = "show.size.height";
    public const string Width = "show.size.width";
    public const string AltText = "show.altText";
    public const string Crop = "show.crop";
    public const string RowAbove = "show.table.rowAbove";
    public const string RowBelow = "show.table.rowBelow";
    public const string ColumnLeft = "show.table.columnLeft";
    public const string ColumnRight = "show.table.columnRight";
    public const string DeleteRows = "show.table.deleteRows";
    public const string DeleteColumns = "show.table.deleteColumns";
    public const string DeleteTable = "show.table.delete";
    public const string MergeCells = "show.table.merge";
    public const string SplitCell = "show.table.split";
    public const string Shading = "show.table.shading";
    public const string HeaderRow = "show.table.headerRow";
    public const string TotalRow = "show.table.totalRow";
    public const string BandedRows = "show.table.bandedRows";
    public const string FirstColumn = "show.table.firstColumn";
    public const string LastColumn = "show.table.lastColumn";
    public const string BandedColumns = "show.table.bandedColumns";

    /// <summary>Which contextual tabs show: Formformat for shapes, Bildformat for pictures, Tabellenentwurf and Layout in a table.</summary>
    public static void UpdateContextTabs(OfficeWindow window, ShowEditor editor)
    {
        var definition = window.RibbonDefinition;
        var slide = editor.Session.CurrentSlide;
        var shapes = slide is null ? [] : editor.Session.Selection.Shapes.Select(id => slide.FindShape(id)).OfType<SlideElement>().ToList();
        void Show(string context, bool shown)
        {
            if (shown)
            {
                definition.ShowContext(context);
            }
            else
            {
                definition.HideContext(context);
            }
        }

        var normal = editor.CurrentView == ShowView.Normal;
        Show(ShapeContext, normal && shapes.Any(shape => shape is AutoShape or ConnectorShape or GroupShape));
        Show(PictureContext, normal && shapes.Count > 0 && shapes.All(shape => shape is PictureShape));
        Show(TableContext, normal && shapes.Count == 1 && shapes[0] is GraphicFrame { Table: not null });
        Show(ShowChartCommands.Context, normal && ShowChartCommands.SelectedChart(editor) is not null);
    }

    /// <summary>The menu of the slide area: clipboard, then what applies to the selection (order, group, text), the slide's layout.</summary>
    public static ContextMenu ForSlideCanvas(OfficeWindow window, EditingSession session)
    {
        if (session.Selection.Text is not null)
        {
            return OfficeCommandMenu.Create(window,
            [
                ShowCommandIds.Cut, ShowCommandIds.Copy, ShowCommandIds.Paste, ShowCommandIds.PasteText, null,
                ShowCommandIds.Bullets, ShowCommandIds.Numbering, ShowCommandIds.InsertLink,
            ]);
        }

        if (!session.Selection.Shapes.IsEmpty)
        {
            return OfficeCommandMenu.Create(window,
            [
                ShowCommandIds.Cut, ShowCommandIds.Copy, ShowCommandIds.Paste, null,
                ShowCommandIds.Group, ShowCommandIds.Ungroup, ShowCommandIds.BringToFront, ShowCommandIds.SendToBack, null,
                AltText, ShowCommandIds.Delete,
            ],
            [ShowCommandIds.Group, ShowCommandIds.Ungroup]);
        }

        return OfficeCommandMenu.Create(window,
        [
            ShowCommandIds.Paste, null,
            ShowCommandIds.NewSlide, ShowCommandIds.ResetSlide, ShowCommandIds.FormatBackground, null,
            ShowCommandIds.SmartGuides, ShowCommandIds.Gridlines,
        ]);
    }

    /// <summary>The menu of the thumbnails and the sorter: PowerPoint's slide menu.</summary>
    public static ContextMenu ForSlides(OfficeWindow window) => OfficeCommandMenu.Create(window,
    [
        ShowCommandIds.Cut, ShowCommandIds.Copy, ShowCommandIds.Paste, null,
        ShowCommandIds.NewSlide, ShowCommandIds.DuplicateSlide, ShowCommandIds.DeleteSlide, null,
        ShowCommandIds.AddSection, ShowCommandIds.RenameSection, ShowCommandIds.RemoveSection, null,
        ShowCommandIds.ResetSlide, ShowCommandIds.HideSlide,
    ],
    [ShowCommandIds.RenameSection, ShowCommandIds.RemoveSection]);

    public static void AddCommands(OfficeWindow window, Func<ShowEditor?> editorOf, Action<string, Action<ShowEditor>> run)
    {
        var commands = window.Commands;
        bool SingleShape() => editorOf() is { } editor && editor.Session.Selection.Shapes.Count == 1;
        (int ShapeId, int Row, int Column, Table Table)? Cell()
        {
            if (editorOf() is not { } editor || editor.Session.CurrentSlide is not { } slide || editor.Session.Selection.Shapes.Count != 1
                || slide.FindShape(editor.Session.Selection.Shapes[0]) is not GraphicFrame { Table: { } table } frame)
            {
                return null;
            }

            var target = editor.Session.Selection.Text?.Target;
            return (frame.Id, target?.Row ?? 0, target?.Column ?? 0, table);
        }

        bool InTable() => Cell() is not null;
        Transform2D? Box() => editorOf() is { } editor && SingleShape() && editor.Session.CurrentSlide?.FindShape(editor.Session.Selection.Shapes[0])?.Transform is { } transform ? transform : null;

        // ===== Größe =====
        commands.Add(new OfficeValueCommand(Height, T("Höhe", "Height"), OfficeValueKind.Number,
            () => Box() is { } box ? Units.EmuToCentimeters(box.Height).ToString("0.##", CultureInfo.InvariantCulture) : null,
            value => run(T("Größe", "Size"), editor => Resize(editor, value, height: true)))
        {
            Icon = "line-spacing", CanExecute = () => Box() is not null, Description = T("Die Höhe der markierten Form (cm).", "The height of the selected shape (cm)."),
        });
        commands.Add(new OfficeValueCommand(Width, T("Breite", "Width"), OfficeValueKind.Number,
            () => Box() is { } box ? Units.EmuToCentimeters(box.Width).ToString("0.##", CultureInfo.InvariantCulture) : null,
            value => run(T("Größe", "Size"), editor => Resize(editor, value, height: false)))
        {
            Icon = "columns", CanExecute = () => Box() is not null, Description = T("Die Breite der markierten Form (cm).", "The width of the selected shape (cm)."),
        });
        commands.Add(new OfficeCommand(Crop, T("Zuschneiden", "Crop"), () =>
            editorOf() is { } editor && editor.Session.Selection.Shapes.Count == 1 && editor.Session.CurrentSlide?.FindShape(editor.Session.Selection.Shapes[0]) is PictureShape picture
                ? ThixShow.Dialogs.CropDialog.ShowAsync(window, editor, picture)
                : Task.CompletedTask)
        {
            Icon = "crop", CanExecute = () => editorOf() is { } editor && editor.Session.Selection.Shapes.Count == 1 && editor.Session.CurrentSlide?.FindShape(editor.Session.Selection.Shapes[0]) is PictureShape,
            Description = T("Schneidet Ränder des Bilds ab; der sichtbare Teil bleibt an seinem Platz.", "Cuts off edges of the picture; the visible part stays where it is."),
        });
        commands.Add(new OfficeCommand(AltText, T("Alternativtext", "Alt Text"), async () =>
        {
            if (editorOf() is not { } editor || editor.Session.CurrentSlide?.FindShape(editor.Session.Selection.Shapes[0]) is not { } shape)
            {
                return;
            }

            var text = await TextInputDialog.AskAsync(window, T("Alternativtext", "Alt Text"), T("Beschreibung für Personen, die die Folie nicht sehen", "Description for people who cannot see the slide"), shape.Description ?? "", "OK");
            if (text is not null)
            {
                await editor.RunAsync(T("Alternativtext", "Alt Text"), () => editor.Session.SetAlternativeText(shape.Id, text.Trim()));
            }
        })
        {
            Icon = "accessibility", CanExecute = SingleShape, Description = T("Beschreibt die Form für Bildschirmsprachausgaben.", "Describes the shape for screen readers."),
        });

        // ===== Tabelle: Layout =====
        commands.Add(new OfficeCommand(RowAbove, T("Oberhalb einfügen", "Insert Above"), () => run(T("Zeile einfügen", "Insert Row"), editor => { if (Cell() is { } c) { editor.Session.InsertTableRow(c.ShapeId, c.Row, below: false); } }))
        {
            Icon = "row-insert", CanExecute = InTable, Description = T("Fügt über der Zeile mit dem Cursor eine Zeile ein.", "Inserts a row above the row with the cursor."),
        });
        commands.Add(new OfficeCommand(RowBelow, T("Unterhalb einfügen", "Insert Below"), () => run(T("Zeile einfügen", "Insert Row"), editor => { if (Cell() is { } c) { editor.Session.InsertTableRow(c.ShapeId, c.Row, below: true); } }))
        {
            Icon = "row-insert", CanExecute = InTable, Description = T("Fügt unter der Zeile mit dem Cursor eine Zeile ein.", "Inserts a row below the row with the cursor."),
        });
        commands.Add(new OfficeCommand(ColumnLeft, T("Links einfügen", "Insert Left"), () => run(T("Spalte einfügen", "Insert Column"), editor => { if (Cell() is { } c) { editor.Session.InsertTableColumn(c.ShapeId, c.Column, right: false); } }))
        {
            Icon = "column-insert", CanExecute = InTable, Description = T("Fügt links der Spalte mit dem Cursor eine Spalte ein.", "Inserts a column to the left of the column with the cursor."),
        });
        commands.Add(new OfficeCommand(ColumnRight, T("Rechts einfügen", "Insert Right"), () => run(T("Spalte einfügen", "Insert Column"), editor => { if (Cell() is { } c) { editor.Session.InsertTableColumn(c.ShapeId, c.Column, right: true); } }))
        {
            Icon = "column-insert", CanExecute = InTable, Description = T("Fügt rechts der Spalte mit dem Cursor eine Spalte ein.", "Inserts a column to the right of the column with the cursor."),
        });
        commands.Add(new OfficeCommand(DeleteRows, T("Zeilen löschen", "Delete Rows"), () => run(T("Zeilen löschen", "Delete Rows"), editor => { if (Cell() is { } c) { editor.Session.DeleteTableRows(c.ShapeId, c.Row, 1); } }))
        {
            Icon = "trash", CanExecute = () => Cell() is { Table.RowCount: > 1 }, Description = T("Löscht die Zeile mit dem Cursor.", "Deletes the row with the cursor."),
        });
        commands.Add(new OfficeCommand(DeleteColumns, T("Spalten löschen", "Delete Columns"), () => run(T("Spalten löschen", "Delete Columns"), editor => { if (Cell() is { } c) { editor.Session.DeleteTableColumns(c.ShapeId, c.Column, 1); } }))
        {
            Icon = "trash", CanExecute = () => Cell() is { Table.ColumnCount: > 1 }, Description = T("Löscht die Spalte mit dem Cursor.", "Deletes the column with the cursor."),
        });
        commands.Add(new OfficeCommand(DeleteTable, T("Tabelle löschen", "Delete Table"), () => run(T("Tabelle löschen", "Delete Table"), editor =>
        {
            if (Cell() is { } c)
            {
                editor.Session.EndTextEditing();
                editor.Session.DeleteShapes([c.ShapeId]);
            }
        }))
        {
            Icon = "trash", CanExecute = InTable, Description = T("Löscht die ganze Tabelle.", "Deletes the whole table."),
        });
        commands.Add(new OfficeCommand(MergeCells, T("Zellen verbinden", "Merge Cells"), () => run(T("Zellen verbinden", "Merge Cells"), editor =>
        {
            if (Cell() is { } c && editor.Session.Selection.Text is { } text)
            {
                var (row, column) = (c.Row, c.Column);
                editor.Session.MergeTableCells(c.ShapeId, row, column, Math.Min(row + 1, c.Table.RowCount - 1), column);
            }
        }))
        {
            Icon = "merge-cells", CanExecute = () => Cell() is { } c && c.Row < c.Table.RowCount - 1, Description = T("Verbindet die Zelle mit der darunter.", "Merges the cell with the one below it."),
        });
        commands.Add(new OfficeCommand(SplitCell, T("Zellen teilen", "Split Cells"), () => run(T("Zellen teilen", "Split Cells"), editor => { if (Cell() is { } c) { editor.Session.SplitTableCell(c.ShapeId, c.Row, c.Column); } }))
        {
            Icon = "split-cells", CanExecute = () => Cell() is { } c && c.Table.CellAt(c.Row, c.Column) is { } cell && (cell.GridSpan > 1 || cell.RowSpan > 1),
            Description = T("Teilt eine verbundene Zelle wieder auf.", "Splits a merged cell again."),
        });

        // ===== Tabelle: Entwurf =====
        commands.Add(new OfficeValueCommand(Shading, T("Schattierung", "Shading"), OfficeValueKind.Color, () => editorOf()?.FillColor, value => run(T("Schattierung", "Shading"), editor =>
        {
            if (Cell() is { } c)
            {
                editor.FillColor = value;
                editor.Session.SetTableCellFill(c.ShapeId, [(c.Row, c.Column)], ShowPalette.ToColorSpec(value) is { } color ? new SolidFill(color) : NoFill.Instance);
            }
        }))
        {
            Icon = "fill", CanExecute = InTable, Description = T("Füllt die Zelle mit dem Cursor mit einer Farbe.", "Fills the cell with the cursor with a color."),
        });
        foreach (var (id, label, read, write) in new (string, string, Func<TableProperties, bool>, Func<TableProperties, bool, TableProperties>)[]
                 {
                     (HeaderRow, T("Kopfzeile", "Header Row"), p => p.FirstRow, (p, v) => p with { FirstRow = v }),
                     (TotalRow, T("Ergebniszeile", "Total Row"), p => p.LastRow, (p, v) => p with { LastRow = v }),
                     (BandedRows, T("Gebänderte Zeilen", "Banded Rows"), p => p.BandRows, (p, v) => p with { BandRows = v }),
                     (FirstColumn, T("Erste Spalte", "First Column"), p => p.FirstColumn, (p, v) => p with { FirstColumn = v }),
                     (LastColumn, T("Letzte Spalte", "Last Column"), p => p.LastColumn, (p, v) => p with { LastColumn = v }),
                     (BandedColumns, T("Gebänderte Spalten", "Banded Columns"), p => p.BandColumns, (p, v) => p with { BandColumns = v }),
                 })
        {
            commands.Add(new OfficeCommand(id, label, () => run(label, editor =>
            {
                if (Cell() is { } c)
                {
                    editor.Session.SetTableStyleOptions(c.ShapeId, properties => write(properties, !read(properties)));
                }
            }))
            {
                Icon = "check-square", CanExecute = InTable, IsChecked = () => Cell() is { } c && read(c.Table.Properties), Description = F("Formatvorlagenoption „{0}“ der Tabelle.", "Table style option “{0}”.", label),
            });
        }
    }

    /// <summary>Höhe / Breite (cm): the box keeps its top-left corner.</summary>
    private static void Resize(ShowEditor editor, string? value, bool height)
    {
        if (!double.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var centimetres) || centimetres <= 0
            || editor.Session.Selection.Shapes.Count != 1 || editor.Session.CurrentSlide?.FindShape(editor.Session.Selection.Shapes[0]) is not { Transform: { } box } shape)
        {
            return;
        }

        var size = Units.CentimetersToEmu(Math.Min(centimetres, 142));
        editor.Session.SetBounds(shape.Id, new EmuRect(box.X, box.Y, height ? box.Width : size, height ? size : box.Height));
    }
}
