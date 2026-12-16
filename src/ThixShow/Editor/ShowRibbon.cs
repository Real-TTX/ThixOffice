using MatDesktop;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixShow.Core.Documents;
using ThixShow.Core.Model;
using static ThixOffice.Desktop.Shell.OfficeRibbonItems;

namespace ThixShow.Editor;

/// <summary>
/// ThixShow's ribbon – Datei | Start | Einfügen | Entwurf | Übergänge | Animationen | Bildschirmpräsentation | Überprüfen | Ansicht, like the German
/// PowerPoint, plus the contextual tabs Formformat, Bildformat, Tabellenentwurf and Layout – as a MatDesktop definition. Every item's
/// id is a command id (<see cref="ShowCommandIds"/>); galleries with pictures are controls of their own (<see cref="ShowGalleries"/>).
/// Überprüfen holds only Schützen (Mit Kennwort verschlüsseln) until ThixShow has spelling and comments (no dead buttons).
/// </summary>
public static class ShowRibbon
{
    public static MatRibbonDefinition Create(OfficeWindow window)
    {
        var presentation = (window.Document as ShowDocument)?.Presentation ?? MasterFactory.CreatePresentation();
        var palette = ShowPalette.Colors(presentation);
        var definition = new MatRibbonDefinition { FileLabel = T("Datei", "File") };
        definition.Add(HomeTab(palette), InsertTab(), DesignTab(palette), TransitionsTab(), AnimationsTab(), SlideShowTab(), ReviewTab(), ViewTab(),
            ShapeFormatTab(palette), PictureFormatTab(), TableDesignTab(palette), TableLayoutTab(), ChartDesignTab());
        return definition;
    }

    private static MatRibbonTab HomeTab(IReadOnlyList<string> palette) =>
        new MatRibbonTab("home", T("Start", "Home")).Add(
            new MatRibbonGroup("clipboard", T("Zwischenablage", "Clipboard")) { Icon = "paste", ShrinkOrder = 1 }.Add(
                new MatRibbonSplitButton(ShowCommandIds.Paste, "", menu: [Button(ShowCommandIds.PasteText)]) { Size = MatRibbonSize.Large, MinSize = MatRibbonSize.Large },
                Button(ShowCommandIds.Cut),
                Button(ShowCommandIds.Copy),
                Button(ShowCommandIds.Duplicate)),
            new MatRibbonGroup("slides", T("Folien", "Slides")) { Icon = "slide-add", ShrinkOrder = 3 }.Add(
                new MatRibbonCustom(ShowGalleries.NewSlideGallery, T("Neue Folie", "New Slide")) { IsTall = true },
                new MatRibbonStack("slides-rows",
                    new MatRibbonCustom(ShowGalleries.LayoutGallery, "Layout"),
                    Button(ShowCommandIds.ResetSlide, MatRibbonSize.Medium),
                    new MatRibbonMenuButton(ShowCommandIds.Section, "", menu:
                    [
                        Button(ShowCommandIds.AddSection), Button(ShowCommandIds.RenameSection), Button(ShowCommandIds.RemoveSection),
                    ]))),
            new MatRibbonGroup("font", T("Schriftart", "Font")) { Icon = "type", ShrinkOrder = 5 }.Add(
                new MatRibbonStack("font-rows",
                    new MatRibbonRow("font-row-1",
                        ComboBox(ShowCommandIds.FontName, width: 136, isEditable: true),
                        ComboBox(ShowCommandIds.FontSize, width: 60, isEditable: true),
                        Button(ShowCommandIds.GrowFont, MatRibbonSize.Small),
                        Button(ShowCommandIds.ShrinkFont, MatRibbonSize.Small),
                        Button(ShowCommandIds.ClearFormat, MatRibbonSize.Small)),
                    new MatRibbonRow("font-row-2",
                        Toggle(ShowCommandIds.Bold, size: MatRibbonSize.Small),
                        Toggle(ShowCommandIds.Italic, size: MatRibbonSize.Small),
                        Toggle(ShowCommandIds.Underline, size: MatRibbonSize.Small),
                        Toggle(ShowCommandIds.Strikethrough, size: MatRibbonSize.Small),
                        Button(ShowCommandIds.Superscript, MatRibbonSize.Small),
                        Button(ShowCommandIds.Subscript, MatRibbonSize.Small),
                        new MatRibbonSeparator("font-separator"),
                        ColorPicker(ShowCommandIds.Highlight, palette, T("Keine Farbe", "No Color")),
                        ColorPicker(ShowCommandIds.FontColor, palette)))),
            new MatRibbonGroup("paragraph", T("Absatz", "Paragraph")) { Icon = "align-left", ShrinkOrder = 4 }.Add(
                new MatRibbonStack("paragraph-rows",
                    new MatRibbonRow("paragraph-row-1",
                        Toggle(ShowCommandIds.Bullets, size: MatRibbonSize.Small),
                        Toggle(ShowCommandIds.Numbering, size: MatRibbonSize.Small),
                        Button(ShowCommandIds.DecreaseLevel, MatRibbonSize.Small),
                        Button(ShowCommandIds.IncreaseLevel, MatRibbonSize.Small),
                        new MatRibbonMenuButton(ShowCommandIds.LineSpacing, "", menu: [.. ShowCommands.LineSpacings.Select(spacing => Button($"{ShowCommandIds.LineSpacing}.{spacing.Id}"))]) { Size = MatRibbonSize.Small }),
                    new MatRibbonRow("paragraph-row-2",
                        Toggle(ShowCommandIds.AlignLeft, "align", MatRibbonSize.Small),
                        Toggle(ShowCommandIds.AlignCenter, "align", MatRibbonSize.Small),
                        Toggle(ShowCommandIds.AlignRight, "align", MatRibbonSize.Small),
                        Toggle(ShowCommandIds.Justify, "align", MatRibbonSize.Small),
                        new MatRibbonMenuButton(ShowCommandIds.AlignText, "", menu:
                        [
                            Toggle(ShowCommandIds.TextTop, "anchor"), Toggle(ShowCommandIds.TextMiddle, "anchor"), Toggle(ShowCommandIds.TextBottom, "anchor"),
                        ]) { Size = MatRibbonSize.Small }))),
            new MatRibbonGroup("drawing", T("Zeichnen", "Drawing")) { Icon = "shapes", ShrinkOrder = 2 }.Add(
                new MatRibbonCustom(ShowGalleries.ShapesGallery, T("Formen", "Shapes")) { IsTall = true },
                ArrangeMenu(),
                Gallery(ShowCommandIds.QuickStyles, [.. ShowDrawingCommands.QuickStyles.Select(style => new MatRibbonGalleryEntry(style.Id, style.Label) { Icon = "palette" })]),
                new MatRibbonStack("drawing-format",
                    ColorPicker(ShowCommandIds.ShapeFill, palette, T("Keine Füllung", "No Fill")),
                    ColorPicker(ShowCommandIds.ShapeOutline, palette, T("Keine Kontur", "No Outline")),
                    Toggle(ShowCommandIds.ShapeShadow))),
            new MatRibbonGroup("editing", T("Bearbeiten", "Editing")) { Icon = "search", ShrinkOrder = 6 }.Add(
                new MatRibbonStack("editing-rows",
                    Button(ShowCommandIds.Find),
                    Button(ShowCommandIds.Replace),
                    Button(ShowCommandIds.SelectAll))));

    private static MatRibbonMenuButton ArrangeMenu() =>
        new(ShowCommandIds.Arrange, "", menu:
        [
            Button(ShowCommandIds.BringToFront), Button(ShowCommandIds.BringForward), Button(ShowCommandIds.SendBackward), Button(ShowCommandIds.SendToBack),
            new MatRibbonSeparator(),
            Button(ShowCommandIds.Group), Button(ShowCommandIds.Ungroup),
            new MatRibbonSeparator(),
            Button(ShowCommandIds.AlignShapesLeft), Button(ShowCommandIds.AlignShapesCenter), Button(ShowCommandIds.AlignShapesRight),
            Button(ShowCommandIds.AlignShapesTop), Button(ShowCommandIds.AlignShapesMiddle), Button(ShowCommandIds.AlignShapesBottom),
            Button(ShowCommandIds.DistributeHorizontally), Button(ShowCommandIds.DistributeVertically),
            new MatRibbonSeparator(),
            Button(ShowCommandIds.RotateRight), Button(ShowCommandIds.RotateLeft), Button(ShowCommandIds.FlipVertical), Button(ShowCommandIds.FlipHorizontal),
        ]) { Size = MatRibbonSize.Large };

    private static MatRibbonTab InsertTab() =>
        new MatRibbonTab("insert", T("Einfügen", "Insert")).Add(
            new MatRibbonGroup("insert-slides", T("Folien", "Slides")) { Icon = "slide-add" }.Add(
                new MatRibbonCustom(ShowGalleries.NewSlideGallery + ".insert", T("Neue Folie", "New Slide")) { IsTall = true }),
            new MatRibbonGroup("tables", T("Tabellen", "Tables")) { Icon = "table" }.Add(
                new MatRibbonCustom(ShowGalleries.TablePicker, T("Tabelle", "Table")) { IsTall = true }),
            new MatRibbonGroup("images", T("Bilder", "Images")) { Icon = "image" }.Add(
                Button(ShowCommandIds.InsertPicture, MatRibbonSize.Large)),
            new MatRibbonGroup("illustrations", T("Illustrationen", "Illustrations")) { Icon = "shapes" }.Add(
                new MatRibbonCustom(ShowGalleries.ShapesGallery + ".insert", T("Formen", "Shapes")) { IsTall = true },
                new MatRibbonMenuButton(ShowChartCommands.Insert, "", menu: [.. ShowChartCommands.Types.Select(type => Button($"{ShowChartCommands.Insert}.{type.Id}"))]) { Size = MatRibbonSize.Large }),
            new MatRibbonGroup("links", "Links") { Icon = "link" }.Add(
                Button(ShowCommandIds.InsertLink, MatRibbonSize.Large)),
            new MatRibbonGroup("text", "Text") { Icon = "text-box" }.Add(
                Button(ShowCommandIds.TextBox, MatRibbonSize.Large),
                Button(ShowCommandIds.HeaderFooter, MatRibbonSize.Large),
                new MatRibbonStack("text-fields",
                    Button(ShowCommandIds.InsertDate),
                    Button(ShowCommandIds.InsertSlideNumber))),
            new MatRibbonGroup("symbols", T("Symbole", "Symbols")) { Icon = "symbol" }.Add(
                new MatRibbonMenuButton(ShowCommandIds.InsertSymbol, "", menu: [.. Enumerable.Range(0, ShowDrawingCommands.Symbols.Count).Select(index => Button($"{ShowCommandIds.InsertSymbol}.{index}"))]) { Size = MatRibbonSize.Large }));

    private static MatRibbonTab DesignTab(IReadOnlyList<string> palette) =>
        new MatRibbonTab("design", T("Entwurf", "Design")).Add(
            new MatRibbonGroup("themes", T("Designs", "Themes")) { Icon = "palette" }.Add(
                new MatRibbonCustom(ShowGalleries.DesignGallery, T("Designs", "Themes")) { IsTall = true }),
            new MatRibbonGroup("customize", T("Anpassen", "Customize")) { Icon = "orientation" }.Add(
                new MatRibbonMenuButton(ShowCommandIds.SlideSize, "", menu:
                [
                    Toggle(ShowCommandIds.SlideSizeStandard, "size"), Toggle(ShowCommandIds.SlideSizeWidescreen, "size"), new MatRibbonSeparator(), Button(ShowCommandIds.SlideSizeCustom),
                ]) { Size = MatRibbonSize.Large },
                ColorPicker(ShowCommandIds.FormatBackground, palette, T("Automatisch", "Automatic"))));

    private static MatRibbonTab TransitionsTab() =>
        new MatRibbonTab("transitions", T("Übergänge", "Transitions")).Add(
            new MatRibbonGroup("preview", T("Vorschau", "Preview")) { Icon = "play" }.Add(
                Button(ShowCommandIds.PreviewTransition, MatRibbonSize.Large)),
            new MatRibbonGroup("transition", T("Übergang zu dieser Folie", "Transition to This Slide")) { Icon = "transition" }.Add(
                new MatRibbonGallery(ShowCommandIds.Transition, "", "transition", ShowDesignCommands.Transitions.Select(entry => new MatRibbonGalleryEntry(entry.Id, entry.Label) { Icon = entry.Id == "none" ? "x" : "transition" })) { InlineCount = 6 },
                new MatRibbonMenuButton(ShowCommandIds.Transition + ".options", T("Effektoptionen", "Effect Options"), "sliders", [.. ShowDesignCommands.TransitionDirections.Select(direction => Button($"{ShowCommandIds.Transition}.direction.{direction.Id}"))]) { Size = MatRibbonSize.Large }),
            new MatRibbonGroup("timing", T("Anzeigedauer", "Timing")) { Icon = "clock" }.Add(
                new MatRibbonStack("timing-1",
                    Number(ShowCommandIds.TransitionDuration, 0.01, 59, 0.25, "s", 2),
                    Button(ShowCommandIds.ApplyToAll)),
                new MatRibbonStack("timing-2",
                    Toggle(ShowCommandIds.AdvanceOnClick),
                    Number(ShowCommandIds.AdvanceAfter, 0, 86399, 1, "s", 2))));

    private static MatRibbonTab AnimationsTab() =>
        new MatRibbonTab("animations", T("Animationen", "Animations")).Add(
            new MatRibbonGroup("animation-preview", T("Vorschau", "Preview")) { Icon = "play" }.Add(
                Button(ShowCommandIds.PreviewAnimation, MatRibbonSize.Large)),
            new MatRibbonGroup("animation", "Animation") { Icon = "animation" }.Add(
                new MatRibbonGallery(ShowCommandIds.Animation, "", "animation",
                    [
                        new MatRibbonGalleryEntry("none", T("Keine", "None")) { Icon = "x" },
                        .. ShowDesignCommands.AnimationGroups.SelectMany((group, index) => group.Presets.Select(preset => new MatRibbonGalleryEntry(preset.ToString(), AnimationPresets.Label(preset))
                        {
                            Icon = index switch { 0 => "sparkles", 1 => "star", 2 => "logout", _ => "route" },
                        })),
                    ]) { InlineCount = 6 },
                new MatRibbonMenuButton(ShowCommandIds.Animation + ".options", T("Effektoptionen", "Effect Options"), "sliders", [.. ShowDesignCommands.AnimationDirections.Select(direction => Button($"{ShowCommandIds.Animation}.direction.{direction.Id}")), new MatRibbonSeparator(), Toggle(ShowCommandIds.Animation + ".asObject", "sequence"), Toggle(ShowCommandIds.Animation + ".byParagraph", "sequence")]) { Size = MatRibbonSize.Large }),
            new MatRibbonGroup("advanced", T("Erweiterte Animation", "Advanced Animation")) { Icon = "list" }.Add(
                Toggle(ShowCommandIds.AnimationPane, size: MatRibbonSize.Large)),
            new MatRibbonGroup("animation-timing", T("Anzeigedauer", "Timing")) { Icon = "clock" }.Add(
                new MatRibbonStack("animation-timing-rows",
                    ComboBox(ShowCommandIds.AnimationStart, width: 140),
                    Number(ShowCommandIds.AnimationDuration, 0.01, 59, 0.25, "s", 2),
                    Number(ShowCommandIds.AnimationDelay, 0, 59, 0.25, "s", 2))));

    private static MatRibbonTab SlideShowTab() =>
        new MatRibbonTab("slideShow", T("Bildschirmpräsentation", "Slide Show")).Add(
            new MatRibbonGroup("start", T("Bildschirmpräsentation starten", "Start Slide Show")) { Icon = "present" }.Add(
                Button(ShowCommandIds.StartShow, MatRibbonSize.Large),
                Button(ShowCommandIds.StartFromCurrent, MatRibbonSize.Large)),
            new MatRibbonGroup("setup", T("Einrichten", "Set Up")) { Icon = "settings" }.Add(
                new MatRibbonStack("setup-rows",
                    Toggle(ShowCommandIds.LoopShow))),
            new MatRibbonGroup("monitors", T("Bildschirme", "Monitors")) { Icon = "monitor" }.Add(
                new MatRibbonStack("monitor-rows",
                    new MatRibbonCustom(ShowGalleries.ScreenChoice, T("Bildschirm", "Monitor")),
                    Toggle(ShowCommandIds.PresenterView),
                    Button(ShowCommandIds.TestPresenterView, MatRibbonSize.Medium))));

    private static MatRibbonTab ReviewTab() =>
        new MatRibbonTab("review", T("Überprüfen", "Review")).Add(
            new MatRibbonGroup("protect", T("Schützen", "Protect")) { Icon = "lock" }.Add(
                Toggle(CommonCommandIds.Encrypt, size: MatRibbonSize.Large)));

    private static MatRibbonTab ViewTab() =>
        new MatRibbonTab("view", T("Ansicht", "View")).Add(
            new MatRibbonGroup("views", T("Präsentationsansichten", "Presentation Views")) { Icon = "sidebar" }.Add(
                Toggle(ShowCommandIds.ViewNormal, "view", MatRibbonSize.Large),
                Toggle(ShowCommandIds.ViewSorter, "view", MatRibbonSize.Large),
                Toggle(ShowCommandIds.ViewReading, "view", MatRibbonSize.Large)),
            new MatRibbonGroup("show", T("Anzeigen", "Show")) { Icon = "eye" }.Add(
                new MatRibbonStack("show-rows",
                    Toggle(ShowCommandIds.ToggleNotes),
                    Toggle(ShowCommandIds.SmartGuides),
                    Toggle(ShowCommandIds.Gridlines))),
            new MatRibbonGroup("zoom", "Zoom") { Icon = "zoom-in" }.Add(
                Button(ShowCommandIds.Zoom, MatRibbonSize.Large),
                Button(ShowCommandIds.FitToWindow, MatRibbonSize.Large)));

    private static MatRibbonTab ShapeFormatTab(IReadOnlyList<string> palette) =>
        new MatRibbonTab(ShowContextMenus.ShapeFormatTab, T("Formformat", "Shape Format")) { Context = ShowContextMenus.ShapeContext }.Add(
            new MatRibbonGroup("insert-shapes", T("Formen einfügen", "Insert Shapes")) { Icon = "shapes" }.Add(
                new MatRibbonCustom(ShowGalleries.ShapesGallery + ".format", T("Formen", "Shapes")) { IsTall = true },
                new MatRibbonCustom(ShowGalleries.ShapesGallery + ".change", T("Form ändern", "Change Shape")) { IsTall = true },
                Button(ShowCommandIds.TextBox, MatRibbonSize.Large)),
            new MatRibbonGroup("shape-styles", T("Formenarten", "Shape Styles")) { Icon = "palette" }.Add(
                Gallery(ShowCommandIds.QuickStyles + ".format", [.. ShowDrawingCommands.QuickStyles.Select(style => new MatRibbonGalleryEntry(style.Id, style.Label) { Icon = "palette" })]),
                new MatRibbonStack("shape-style-rows",
                    ColorPicker(ShowCommandIds.ShapeFill + ".format", palette, T("Keine Füllung", "No Fill")),
                    ColorPicker(ShowCommandIds.ShapeOutline + ".format", palette, T("Keine Kontur", "No Outline")),
                    Toggle(ShowCommandIds.ShapeShadow + ".format"))),
            new MatRibbonGroup("arrange", T("Anordnen", "Arrange")) { Icon = "layers" }.Add(
                new MatRibbonStack("arrange-rows",
                    Button(ShowCommandIds.BringToFront + ".format"),
                    Button(ShowCommandIds.SendToBack + ".format"),
                    Button(ShowCommandIds.Group + ".format")),
                new MatRibbonMenuButton(ShowCommandIds.AlignShapes, "", menu:
                [
                    Button(ShowCommandIds.AlignShapesLeft + ".menu"), Button(ShowCommandIds.AlignShapesCenter + ".menu"), Button(ShowCommandIds.AlignShapesRight + ".menu"),
                    Button(ShowCommandIds.AlignShapesTop + ".menu"), Button(ShowCommandIds.AlignShapesMiddle + ".menu"), Button(ShowCommandIds.AlignShapesBottom + ".menu"),
                    Button(ShowCommandIds.DistributeHorizontally + ".menu"), Button(ShowCommandIds.DistributeVertically + ".menu"),
                ]),
                new MatRibbonMenuButton(ShowCommandIds.Rotate, "", menu:
                [
                    Button(ShowCommandIds.RotateRight + ".menu"), Button(ShowCommandIds.RotateLeft + ".menu"), Button(ShowCommandIds.FlipVertical + ".menu"), Button(ShowCommandIds.FlipHorizontal + ".menu"),
                ])),
            new MatRibbonGroup("size", T("Größe", "Size")) { Icon = "orientation" }.Add(
                new MatRibbonStack("size-rows",
                    Number(ShowContextMenus.Height, 0.01, 142, 0.1, "cm", 2),
                    Number(ShowContextMenus.Width, 0.01, 142, 0.1, "cm", 2))));

    private static MatRibbonTab PictureFormatTab() =>
        new MatRibbonTab(ShowContextMenus.PictureFormatTab, T("Bildformat", "Picture Format")) { Context = ShowContextMenus.PictureContext }.Add(
            new MatRibbonGroup("accessibility", T("Barrierefreiheit", "Accessibility")) { Icon = "accessibility" }.Add(
                Button(ShowContextMenus.AltText, MatRibbonSize.Large)),
            new MatRibbonGroup("picture-arrange", T("Anordnen", "Arrange")) { Icon = "layers" }.Add(
                new MatRibbonStack("picture-arrange-rows",
                    Button(ShowCommandIds.BringToFront + ".picture"),
                    Button(ShowCommandIds.SendToBack + ".picture"),
                    Button(ShowCommandIds.RotateRight + ".picture"))),
            new MatRibbonGroup("picture-size", T("Größe", "Size")) { Icon = "orientation" }.Add(
                Button(ShowContextMenus.Crop, MatRibbonSize.Large),
                new MatRibbonStack("picture-size-rows",
                    Number(ShowContextMenus.Height + ".picture", 0.01, 142, 0.1, "cm", 2),
                    Number(ShowContextMenus.Width + ".picture", 0.01, 142, 0.1, "cm", 2))));

    private static MatRibbonTab TableDesignTab(IReadOnlyList<string> palette) =>
        new MatRibbonTab(ShowContextMenus.TableDesignTab, T("Tabellenentwurf", "Table Design")) { Context = ShowContextMenus.TableContext }.Add(
            new MatRibbonGroup("table-options", T("Optionen für Tabellenformat", "Table Style Options")) { Icon = "check-square" }.Add(
                new MatRibbonStack("table-options-1", Toggle(ShowContextMenus.HeaderRow), Toggle(ShowContextMenus.TotalRow), Toggle(ShowContextMenus.BandedRows)),
                new MatRibbonStack("table-options-2", Toggle(ShowContextMenus.FirstColumn), Toggle(ShowContextMenus.LastColumn), Toggle(ShowContextMenus.BandedColumns))),
            new MatRibbonGroup("table-styles", T("Tabellenformatvorlagen", "Table Styles")) { Icon = "fill" }.Add(
                ColorPicker(ShowContextMenus.Shading, palette, T("Keine Füllung", "No Fill"))));

    private static MatRibbonTab ChartDesignTab() =>
        new MatRibbonTab(ShowChartCommands.DesignTab, T("Diagrammentwurf", "Chart Design")) { Context = ShowChartCommands.Context }.Add(
            new MatRibbonGroup("chart-type", T("Typ", "Type")) { Icon = "chart-column" }.Add(
                new MatRibbonMenuButton(ShowChartCommands.ChangeType, "", menu: [.. ShowChartCommands.Types.Select(type => Button($"{ShowChartCommands.ChangeType}.{type.Id}"))]) { Size = MatRibbonSize.Large }),
            new MatRibbonGroup("chart-data", T("Daten", "Data")) { Icon = "table" }.Add(
                Button(ShowChartCommands.EditData, MatRibbonSize.Large)),
            new MatRibbonGroup("chart-arrange", T("Anordnen", "Arrange")) { Icon = "layers" }.Add(
                new MatRibbonStack("chart-arrange-rows",
                    Button(ShowCommandIds.BringToFront + ".chart"),
                    Button(ShowCommandIds.SendToBack + ".chart"))));

    private static MatRibbonTab TableLayoutTab() =>
        new MatRibbonTab(ShowContextMenus.TableLayoutTab, "Layout") { Context = ShowContextMenus.TableContext }.Add(
            new MatRibbonGroup("rows-columns", T("Zeilen und Spalten", "Rows & Columns")) { Icon = "row-insert" }.Add(
                new MatRibbonMenuButton(ShowContextMenus.DeleteRows + ".menu", T("Löschen", "Delete"), "trash", Button(ShowContextMenus.DeleteRows), Button(ShowContextMenus.DeleteColumns), Button(ShowContextMenus.DeleteTable)) { Size = MatRibbonSize.Large },
                Button(ShowContextMenus.RowAbove, MatRibbonSize.Large),
                new MatRibbonStack("insert-rows", Button(ShowContextMenus.RowBelow), Button(ShowContextMenus.ColumnLeft), Button(ShowContextMenus.ColumnRight))),
            new MatRibbonGroup("merge", T("Zusammenführen", "Merge")) { Icon = "merge-cells" }.Add(
                Button(ShowContextMenus.MergeCells, MatRibbonSize.Large),
                Button(ShowContextMenus.SplitCell, MatRibbonSize.Large)));
}
