using System.Globalization;
using ThixOffice.Core.Business;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Shell;
using ThixShow.Core.Editing;
using ThixShow.Core.Model;
using ThixShow.Dialogs;

namespace ThixShow.Editor;

/// <summary>
/// The commands of Start › Zeichnen, Einfügen and the contextual tab Formformat: shapes drawn by drag, text boxes, pictures, tables,
/// links and symbols; Anordnen (order, group, align, distribute, rotate, flip); Schnellformatvorlagen, Fülleffekt, Formkontur,
/// Formeffekte (shadow), Form ändern. Strg+G / Strg+Umschalt+G group and ungroup like PowerPoint.
/// </summary>
internal static class ShowDrawingCommands
{
    /// <summary>The symbols of Einfügen › Symbol (the frequent ones; they go in as text).</summary>
    public static IReadOnlyList<string> Symbols { get; } = ["€", "©", "®", "™", "°", "±", "×", "÷", "→", "←", "✓", "•", "…", "§", "¶", "∞", "≈", "≠", "≤", "≥"];

    /// <summary>The quick styles (Schnellformatvorlagen): an accent fill with a darker outline, or the accent as outline only.</summary>
    public static IReadOnlyList<(string Id, string Label)> QuickStyles =>
    [
        .. Enumerable.Range(1, 6).Select(index => ($"fill{index}", F("Farbige Füllung – Akzent {0}", "Colored Fill – Accent {0}", index))),
        .. Enumerable.Range(1, 6).Select(index => ($"outline{index}", F("Farbige Kontur – Akzent {0}", "Colored Outline – Accent {0}", index))),
    ];

    /// <summary>The effects of a shape that can have them (shapes, lines, pictures, groups).</summary>
    private static ShapeEffects? EffectsOf(SlideElement? shape) => shape switch
    {
        AutoShape auto => auto.Effects,
        ConnectorShape connector => connector.Effects,
        PictureShape picture => picture.Effects,
        GroupShape group => group.Effects,
        _ => null,
    };

    public static void Add(OfficeWindow window, Func<ShowEditor?> editorOf, Action<string, Action<ShowEditor>> run)
    {
        var commands = window.Commands;
        bool HasSlide() => editorOf()?.Session.CurrentSlide is not null;
        bool HasShapes() => editorOf() is { } editor && !editor.Session.Selection.Shapes.IsEmpty;
        bool HasSeveral() => editorOf() is { } editor && editor.Session.Selection.Shapes.Count > 1;

        // ===== Zeichnen / Einfügen =====
        commands.Add(new OfficeValueCommand(ShowCommandIds.Shapes, T("Formen", "Shapes"), OfficeValueKind.Choice, () => null, value =>
        {
            if (editorOf() is { } editor && !string.IsNullOrEmpty(value))
            {
                editor.Canvas.BeginDraw(value);
            }
        })
        {
            Icon = "shapes", CanExecute = HasSlide, Description = T("Zeichnet eine Form: wählen Sie sie aus und ziehen Sie auf der Folie.", "Draws a shape: choose it and drag on the slide."), Keywords = IsGerman ? ["rechteck", "kreis", "pfeil", "linie"] : ["rectangle", "circle", "arrow", "line"],
        });
        commands.Add(new OfficeCommand(ShowCommandIds.TextBox, T("Textfeld", "Text Box"), () => editorOf()?.Canvas.BeginDraw("textBox"))
        {
            Icon = "text-box", CanExecute = HasSlide, Description = T("Zeichnet ein Textfeld: ziehen Sie auf der Folie oder klicken Sie.", "Draws a text box: drag on the slide or click."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.InsertPicture, T("Bilder", "Pictures"), async () =>
        {
            if (editorOf() is not { } editor || await OfficeApplication.FileDialogs.PickPictureAsync(window, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)) is not { } path)
            {
                return;
            }

            await editor.InsertPicturesAsync([path]);
        })
        {
            Icon = "image", CanExecute = HasSlide, Description = T("Fügt ein Bild aus einer Datei ein (PNG, JPEG, GIF, BMP).", "Inserts a picture from a file (PNG, JPEG, GIF, BMP)."), Keywords = IsGerman ? ["foto", "grafik"] : ["photo", "image"],
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.InsertTable, T("Tabelle", "Table"), OfficeValueKind.Choice, () => null, value => run(T("Tabelle einfügen", "Insert Table"), editor =>
        {
            var parts = (value ?? "").Split('x', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var rows) && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var columns))
            {
                editor.Session.InsertTable(Math.Clamp(rows, 1, 75), Math.Clamp(columns, 1, 75));
            }
        }))
        {
            Icon = "table", CanExecute = HasSlide, Description = T("Fügt eine Tabelle ein: wählen Sie Zeilen und Spalten im Raster.", "Inserts a table: choose the rows and columns in the grid."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.InsertLink, "Link", () => LinkDialog.ShowAsync(window, editorOf()))
        {
            Icon = "link", Shortcut = "Ctrl+K", CanExecute = () => editorOf()?.Session.Selection.Text is { IsCollapsed: false },
            Description = T("Macht den markierten Text zu einem Link auf eine Webseite oder E-Mail-Adresse.", "Turns the selected text into a link to a web page or an email address."),
        });
        foreach (var (id, label, icon, date, number, description) in new (string, string, string, bool, bool, string)[]
                 {
                     (ShowCommandIds.HeaderFooter, T("Kopf- und Fußzeile", "Header & Footer"), "footer", false, false, T("Datum, Foliennummer und Fußzeile auf den Folien.", "Date, slide number and footer on the slides.")),
                     (ShowCommandIds.InsertDate, T("Datum und Uhrzeit", "Date & Time"), "calendar", true, false, T("Zeigt das Datum unten auf den Folien (automatisch aktualisiert oder fest).", "Shows the date at the bottom of the slides (updated automatically or fixed).")),
                     (ShowCommandIds.InsertSlideNumber, T("Foliennummer", "Slide Number"), "page-number", false, true, T("Nummeriert die Folien unten rechts.", "Numbers the slides at the bottom right.")),
                 })
        {
            commands.Add(new OfficeCommand(id, label, () => editorOf() is { } editor ? HeaderFooterDialog.ShowAsync(window, editor, date, number) : Task.CompletedTask)
            {
                Icon = icon, CanExecute = HasSlide, Description = description, Keywords = IsGerman ? ["fußzeile", "seitenzahl", "datum"] : ["footer", "page number", "date"],
            });
        }

        commands.Add(new OfficeCommand(ShowCommandIds.InsertSymbol, "Symbol", () => Task.CompletedTask)
        {
            Icon = "symbol", CanExecute = () => editorOf()?.Session.Selection.Text is not null, IsSearchable = false,
            Description = T("Fügt ein Symbol in den Text ein.", "Inserts a symbol into the text."),
        });
        for (var index = 0; index < Symbols.Count; index++)
        {
            var symbol = Symbols[index];
            commands.Add(new OfficeCommand($"{ShowCommandIds.InsertSymbol}.{index}", symbol, () => run("Symbol", editor => editor.Session.InsertText(symbol)))
            {
                CanExecute = () => editorOf()?.Session.Selection.Text is not null, IsSearchable = false, Description = F("Fügt „{0}“ ein.", "Inserts “{0}”.", symbol),
            });
        }

        // ===== Anordnen =====
        commands.Add(new OfficeCommand(ShowCommandIds.Arrange, T("Anordnen", "Arrange"), () => Task.CompletedTask)
        {
            Icon = "layers", CanExecute = HasShapes, IsSearchable = false, Description = T("Reihenfolge, Gruppierung, Ausrichtung und Drehung der Formen.", "Order, grouping, alignment and rotation of the shapes."),
        });
        foreach (var (id, label, move, shortcut) in new (string, string, ZOrderMove, string?)[]
                 {
                     (ShowCommandIds.BringToFront, T("In den Vordergrund", "Bring to Front"), ZOrderMove.BringToFront, "Ctrl+Shift+OemPlus"),
                     (ShowCommandIds.BringForward, T("Ebene nach vorne", "Bring Forward"), ZOrderMove.BringForward, null),
                     (ShowCommandIds.SendBackward, T("Ebene nach hinten", "Send Backward"), ZOrderMove.SendBackward, null),
                     (ShowCommandIds.SendToBack, T("In den Hintergrund", "Send to Back"), ZOrderMove.SendToBack, "Ctrl+Shift+OemMinus"),
                 })
        {
            commands.Add(new OfficeCommand(id, label, () => run(label, editor => editor.Session.Arrange(move)))
            {
                Icon = "layers", CanExecute = HasShapes, Description = F("{0}: ändert die Reihenfolge der markierten Formen.", "{0}: changes the order of the selected shapes.", label),
            });
        }

        commands.Add(new OfficeCommand(ShowCommandIds.Group, T("Gruppieren", "Group"), () => run(T("Gruppieren", "Group"), editor => editor.Session.GroupShapes()))
        {
            Icon = "layers", Shortcut = "Ctrl+G", CanExecute = HasSeveral, Description = T("Fasst die markierten Formen zu einer Gruppe zusammen.", "Combines the selected shapes into a group."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Ungroup, T("Gruppierung aufheben", "Ungroup"), () => run(T("Gruppierung aufheben", "Ungroup"), editor => editor.Session.Ungroup()))
        {
            Icon = "layers", Shortcut = "Ctrl+Shift+G",
            CanExecute = () => editorOf() is { } editor && editor.Session.CurrentSlide is { } slide && editor.Session.Selection.Shapes.Any(id => slide.FindShape(id) is GroupShape),
            Description = T("Löst die markierte Gruppe in ihre Formen auf.", "Breaks the selected group into its shapes."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.AlignShapes, T("Ausrichten", "Align"), () => Task.CompletedTask)
        {
            Icon = "align-left", CanExecute = HasShapes, IsSearchable = false, Description = T("Richtet die markierten Formen aneinander oder an der Folie aus.", "Aligns the selected shapes to each other or to the slide."),
        });
        foreach (var (id, label, icon, kind) in new (string, string, string, AlignKind)[]
                 {
                     (ShowCommandIds.AlignShapesLeft, T("Linksbündig ausrichten", "Align Left"), "align-left", AlignKind.Left),
                     (ShowCommandIds.AlignShapesCenter, T("Horizontal zentrieren", "Align Center"), "align-center", AlignKind.Center),
                     (ShowCommandIds.AlignShapesRight, T("Rechtsbündig ausrichten", "Align Right"), "align-right", AlignKind.Right),
                     (ShowCommandIds.AlignShapesTop, T("Oben ausrichten", "Align Top"), "arrow-up", AlignKind.Top),
                     (ShowCommandIds.AlignShapesMiddle, T("Vertikal zentrieren", "Align Middle"), "minus", AlignKind.Middle),
                     (ShowCommandIds.AlignShapesBottom, T("Unten ausrichten", "Align Bottom"), "arrow-down", AlignKind.Bottom),
                 })
        {
            commands.Add(new OfficeCommand(id, label, () => run(label, editor => editor.Session.Align(kind, toSlide: editor.Session.Selection.Shapes.Count == 1)))
            {
                Icon = icon, CanExecute = HasShapes, Description = F("{0} (eine einzelne Form an der Folie).", "{0} (a single shape to the slide).", label),
            });
        }

        commands.Add(new OfficeCommand(ShowCommandIds.DistributeHorizontally, T("Horizontal verteilen", "Distribute Horizontally"), () => run(T("Verteilen", "Distribute"), editor => editor.Session.Distribute(horizontal: true, toSlide: editor.Session.Selection.Shapes.Count < 3)))
        {
            Icon = "columns", CanExecute = HasSeveral, Description = T("Verteilt die markierten Formen in gleichen Abständen nebeneinander.", "Spaces the selected shapes evenly side by side."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.DistributeVertically, T("Vertikal verteilen", "Distribute Vertically"), () => run(T("Verteilen", "Distribute"), editor => editor.Session.Distribute(horizontal: false, toSlide: editor.Session.Selection.Shapes.Count < 3)))
        {
            Icon = "line-spacing", CanExecute = HasSeveral, Description = T("Verteilt die markierten Formen in gleichen Abständen untereinander.", "Spaces the selected shapes evenly one below the other."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Rotate, T("Drehen", "Rotate"), () => Task.CompletedTask)
        {
            Icon = "refresh", CanExecute = HasShapes, IsSearchable = false, Description = T("Dreht oder spiegelt die markierten Formen.", "Rotates or flips the selected shapes."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.RotateRight, T("Rechtsdrehung 90°", "Rotate Right 90°"), () => run(T("Drehen", "Rotate"), editor => editor.Session.Rotate(90, relative: true)))
        {
            Icon = "refresh", CanExecute = HasShapes, Description = T("Dreht die markierten Formen um 90° im Uhrzeigersinn.", "Rotates the selected shapes 90° clockwise."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.RotateLeft, T("Linksdrehung 90°", "Rotate Left 90°"), () => run(T("Drehen", "Rotate"), editor => editor.Session.Rotate(-90, relative: true)))
        {
            Icon = "undo", CanExecute = HasShapes, Description = T("Dreht die markierten Formen um 90° gegen den Uhrzeigersinn.", "Rotates the selected shapes 90° counterclockwise."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.FlipHorizontal, T("Horizontal spiegeln", "Flip Horizontal"), () => run(T("Spiegeln", "Flip"), editor => editor.Session.Flip(horizontal: true)))
        {
            Icon = "columns", CanExecute = HasShapes, Description = T("Spiegelt die markierten Formen von links nach rechts.", "Flips the selected shapes from left to right."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.FlipVertical, T("Vertikal spiegeln", "Flip Vertical"), () => run(T("Spiegeln", "Flip"), editor => editor.Session.Flip(horizontal: false)))
        {
            Icon = "line-spacing", CanExecute = HasShapes, Description = T("Spiegelt die markierten Formen von oben nach unten.", "Flips the selected shapes upside down."),
        });

        // ===== Formformat =====
        commands.Add(new OfficeValueCommand(ShowCommandIds.QuickStyles, T("Schnellformatvorlagen", "Quick Styles"), OfficeValueKind.Choice, () => null, value => run(T("Schnellformatvorlage", "Quick Style"), editor =>
        {
            if (value is not { Length: > 0 } || !int.TryParse(value[^1..], CultureInfo.InvariantCulture, out var accent))
            {
                return;
            }

            var color = ColorSpec.Scheme($"accent{accent}");
            editor.Session.Group(T("Schnellformatvorlage", "Quick Style"), () =>
            {
                if (value.StartsWith("fill", StringComparison.Ordinal))
                {
                    editor.Session.SetFill(new SolidFill(color));
                    editor.Session.SetOutline(outline => outline with { Fill = new SolidFill(color.LumMod(50000)), Width = 12700 });
                }
                else
                {
                    editor.Session.SetFill(NoFill.Instance);
                    editor.Session.SetOutline(outline => outline with { Fill = new SolidFill(color), Width = 19050 });
                }
            });
        }))
        {
            Icon = "palette", CanExecute = HasShapes, Description = T("Gibt den Formen Füllung und Kontur in einer Akzentfarbe des Designs.", "Gives the shapes a fill and an outline in an accent color of the theme."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.ShapeFill, T("Fülleffekt", "Shape Fill"), OfficeValueKind.Color, () => editorOf()?.FillColor, value => run(T("Fülleffekt", "Shape Fill"), editor =>
        {
            editor.FillColor = value;
            editor.Session.SetFill(ShowPalette.ToColorSpec(value) is { } color ? new SolidFill(color) : NoFill.Instance);
        }))
        {
            Icon = "fill", CanExecute = HasShapes, Description = T("Füllt die markierten Formen mit einer Farbe.", "Fills the selected shapes with a color."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.ShapeOutline, T("Formkontur", "Shape Outline"), OfficeValueKind.Color, () => editorOf()?.OutlineColor, value => run(T("Formkontur", "Shape Outline"), editor =>
        {
            editor.OutlineColor = value;
            editor.Session.SetOutline(outline => outline with { Fill = ShowPalette.ToColorSpec(value) is { } color ? new SolidFill(color) : NoFill.Instance });
        }))
        {
            Icon = "edit", CanExecute = HasShapes, Description = T("Gibt den markierten Formen eine Kontur in einer Farbe.", "Gives the selected shapes an outline in a color."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.ShapeShadow, T("Schatten", "Shadow"), () => run(T("Formeffekte", "Shape Effects"), editor =>
        {
            var hasShadow = editor.Session.CurrentSlide is { } slide && editor.Session.Selection.Shapes.Any(id => EffectsOf(slide.FindShape(id))?.Shadow is not null);
            editor.Session.SetShadow(hasShadow ? null : new OuterShadow(50800, 38100, 2700000, ColorSpec.Rgb("000000").Alpha(40000), "tl", false));
        }))
        {
            Icon = "layers", CanExecute = HasShapes,
            IsChecked = () => editorOf() is { } editor && editor.Session.CurrentSlide is { } slide && editor.Session.Selection.Shapes.Any(id => EffectsOf(slide.FindShape(id))?.Shadow is not null),
            Description = T("Formeffekte: ein weicher Schatten unter den markierten Formen.", "Shape Effects: a soft shadow under the selected shapes."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.ChangeShape, T("Form ändern", "Change Shape"), OfficeValueKind.Choice, () => null, value => run(T("Form ändern", "Change Shape"), editor =>
        {
            if (!string.IsNullOrEmpty(value) && !ShapeCatalog.IsLine(value))
            {
                editor.Session.SetGeometry(value);
            }
        }))
        {
            Icon = "shapes", CanExecute = () => editorOf() is { } editor && editor.Session.CurrentSlide is { } slide && editor.Session.Selection.Shapes.Any(id => slide.FindShape(id) is AutoShape),
            Description = T("Gibt den markierten Formen eine andere Form; Text und Formatierung bleiben.", "Gives the selected shapes another shape; text and formatting stay."),
        });
    }
}
