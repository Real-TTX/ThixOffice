using System.Globalization;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Editing;
using ThixWrite.Core.Model;

namespace ThixWrite.Editor;

/// <summary>
/// Einfügen › Formen (the presets of the shared geometry, drawn by dragging) and Textfeld, and the contextual tab Formformat (shown while
/// a shape is selected): Fülleffekt, Formkontur, Text bearbeiten, Textumbruch, Höhe and Breite.
/// </summary>
public static class ShapeCommands
{
    /// <summary>The context of the contextual tab.</summary>
    public const string Context = "shape";

    private const double PointsPerCm = 72 / 2.54;

    /// <summary>The shapes Einfügen › Formen offers (preset of the shared geometry, German name), in Word's order.</summary>
    public static IReadOnlyList<(string Preset, string Label)> Presets =>
    [
        ("rect", T("Rechteck", "Rectangle")), ("roundRect", T("Abgerundetes Rechteck", "Rectangle: Rounded Corners")), ("ellipse", T("Ellipse", "Oval")), ("triangle", T("Gleichschenkliges Dreieck", "Isosceles Triangle")),
        ("rtTriangle", T("Rechtwinkliges Dreieck", "Right Triangle")), ("diamond", T("Raute", "Diamond")), ("pentagon", T("Fünfeck", "Pentagon")), ("hexagon", T("Sechseck", "Hexagon")), ("octagon", T("Achteck", "Octagon")),
        ("parallelogram", T("Parallelogramm", "Parallelogram")), ("trapezoid", T("Trapez", "Trapezoid")), ("can", T("Zylinder", "Cylinder")), ("cube", T("Würfel", "Cube")), ("heart", T("Herz", "Heart")), ("smileyFace", T("Smiley", "Smiley Face")),
        ("rightArrow", T("Pfeil: nach rechts", "Arrow: Right")), ("leftArrow", T("Pfeil: nach links", "Arrow: Left")), ("upArrow", T("Pfeil: nach oben", "Arrow: Up")), ("downArrow", T("Pfeil: nach unten", "Arrow: Down")),
        ("leftRightArrow", T("Pfeil: nach links und rechts", "Arrow: Left-Right")), ("chevron", T("Pfeil: Chevron", "Arrow: Chevron")), ("star5", T("Stern: 5 Zacken", "Star: 5 Points")), ("star8", T("Stern: 8 Zacken", "Star: 8 Points")),
        ("wedgeRectCallout", T("Sprechblase: rechteckig", "Speech Bubble: Rectangle")), ("wedgeEllipseCallout", T("Sprechblase: oval", "Speech Bubble: Oval")),
        ("flowChartProcess", T("Flussdiagramm: Prozess", "Flowchart: Process")), ("flowChartDecision", T("Flussdiagramm: Verzweigung", "Flowchart: Decision")), ("flowChartTerminator", T("Flussdiagramm: Grenzstelle", "Flowchart: Terminator")),
    ];

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool HasEditor() => Editor() is not null;
        bool Selected() => Editor()?.Session.SelectedShape is not null;
        ShapeInline? Shape() => Editor()?.Session.SelectedShape;
        var commands = window.Commands;

        commands.Add(new OfficeValueCommand(WriteCommandIds.InsertShape, T("Formen", "Shapes"), OfficeValueKind.Choice, () => null, value =>
        {
            if (!string.IsNullOrEmpty(value))
            {
                Editor()?.BeginDrawShape(value, textBox: false);
            }
        })
        {
            Icon = "shapes", CanExecute = HasEditor, Options = [.. Presets.Select(preset => preset.Preset)],
            Description = T("Zeichnet eine Form (Rechteck, Kreis, Pfeil, Stern …): wählen und auf der Seite aufziehen.", "Draws a shape (rectangle, circle, arrow, star …): choose it and drag it out on the page."), Keywords = IsGerman ? ["form", "rechteck", "kreis", "pfeil", "stern", "zeichnen"] : ["shape", "rectangle", "circle", "arrow", "star", "draw"],
        });
        foreach (var (preset, label) in Presets)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.InsertShape}.{preset}", label, () => Editor()?.BeginDrawShape(preset, textBox: false))
            {
                Icon = IconOf(preset), CanExecute = HasEditor, IsSearchable = false,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.InsertTextBox, T("Textfeld", "Text Box"), () => Editor()?.BeginDrawShape("rect", textBox: true))
        {
            Icon = "text-box", CanExecute = HasEditor,
            Description = T("Zeichnet ein Textfeld, das frei auf der Seite steht.", "Draws a text box that stands freely on the page."), Keywords = IsGerman ? ["textfeld", "kasten", "textbox"] : ["text box", "box", "textbox"],
        });

        commands.Add(new OfficeValueCommand(WriteCommandIds.ShapeFill, T("Fülleffekt", "Shape Fill"), OfficeValueKind.Color,
            () => Shape()?.Shape.Fill?.Color?.Rgb is { } rgb ? "#" + rgb : null,
            value => Editor()?.Session.SetShapeFill(string.IsNullOrEmpty(value) ? null : new DrawingFill(DrawingColor.Of(value.TrimStart('#').ToUpperInvariant()))))
        {
            Icon = "fill", CanExecute = Selected,
            Description = T("Füllt die Form mit einer Farbe – oder lässt sie leer.", "Fills the shape with a color – or leaves it empty."), Keywords = IsGerman ? ["füllfarbe", "farbe", "form"] : ["fill color", "color", "shape"],
        });
        commands.Add(new OfficeValueCommand(WriteCommandIds.ShapeLine, T("Formkontur", "Shape Outline"), OfficeValueKind.Color,
            () => Shape()?.Shape.Line?.Color.Rgb is { } rgb ? "#" + rgb : null,
            value => Editor()?.Session.SetShapeLine(string.IsNullOrEmpty(value) ? null
                : new DrawingLine(DrawingColor.Of(value.TrimStart('#').ToUpperInvariant()), Shape()?.Shape.Line?.Width ?? 1)))
        {
            Icon = "edit", CanExecute = Selected,
            Description = T("Die Farbe der Linie um die Form – oder keine Linie.", "The color of the line around the shape – or no line."), Keywords = IsGerman ? ["kontur", "rahmen", "linie", "form"] : ["outline", "border", "line", "shape"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ShapeEditText, T("Text bearbeiten", "Edit Text"), () =>
        {
            if (Editor() is { } editor && editor.Session.SelectedObject is { } selected)
            {
                editor.EditShapeText(selected.Position);
            }
        })
        {
            Icon = "type", CanExecute = Selected,
            Description = T("Schreibt Text in die Form (auch: Doppelklick auf die Form).", "Writes text into the shape (also: double-click the shape)."), Keywords = IsGerman ? ["text", "beschriften", "form"] : ["text", "label", "shape"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ShapeWrap, T("Textumbruch", "Wrap Text"), () => Task.CompletedTask)
        {
            Icon = "wrap-text", CanExecute = Selected,
            Description = T("Legt fest, wie der Text um die Form fließt.", "Sets how the text flows around the shape."), Keywords = IsGerman ? ["umbruch", "layoutoptionen", "hinter den text", "vor den text"] : ["wrap", "layout options", "behind text", "in front of text"],
        });
        foreach (var (choiceId, label, icon, wrap) in PictureCommands.WrapChoices)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.ShapeWrap}.{choiceId}", label, () =>
            {
                if (Editor() is { } editor && editor.Session.SelectedObject is { } selected)
                {
                    var at = EditingSession.Frame(selected.Object).Anchor is null ? editor.Layout.InlineOffsetsOf(selected.Position) : null;
                    editor.Session.SetObjectWrap(wrap, at);
                }
            })
            {
                Icon = icon, CanExecute = Selected, IsSearchable = false,
                IsChecked = () => Editor()?.Session.SelectedObjectWrap == wrap && Selected(),
            });
        }

        commands.Add(new OfficeValueCommand(WriteCommandIds.ShapeHeight, T("Höhe", "Height"), OfficeValueKind.Number,
            () => Shape() is { } shape ? Centimetres(shape.Height) : null,
            value => Resize(Editor(), value, byWidth: false))
        {
            Icon = "", CanExecute = Selected, IsSearchable = false,
        });
        commands.Add(new OfficeValueCommand(WriteCommandIds.ShapeWidth, T("Breite", "Width"), OfficeValueKind.Number,
            () => Shape() is { } shape ? Centimetres(shape.Width) : null,
            value => Resize(Editor(), value, byWidth: true))
        {
            Icon = "", CanExecute = Selected, IsSearchable = false,
        });
    }

    /// <summary>The nearest icon of the sprite for a preset (the sprite has no picture of every shape).</summary>
    private static string IconOf(string preset) => preset switch
    {
        "rect" or "roundRect" or "flowChartProcess" or "flowChartTerminator" or "cube" => "box",
        "ellipse" or "smileyFace" => "circle",
        "star5" or "star8" => "star",
        "heart" => "heart",
        "rightArrow" or "chevron" => "arrow-right",
        "leftArrow" => "back",
        "upArrow" => "arrow-up",
        "downArrow" => "arrow-down",
        "wedgeRectCallout" or "wedgeEllipseCallout" => "message-square",
        _ => "shapes",
    };

    private static string Centimetres(double points) => Math.Round(points / PointsPerCm, 2).ToString(CultureInfo.InvariantCulture);

    /// <summary>A shape's height or width alone (a shape has no fixed proportions, as in Word).</summary>
    private static void Resize(WriteEditor? editor, string? value, bool byWidth)
    {
        if (editor?.Session.SelectedShape is not { } shape
            || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var centimetres) || centimetres <= 0)
        {
            return;
        }

        var points = centimetres * PointsPerCm;
        editor.Session.SetObjectSize(byWidth ? points : shape.Width, byWidth ? shape.Height : points);
    }
}
