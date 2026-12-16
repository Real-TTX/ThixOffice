using System.Globalization;
using Avalonia.Controls;
using ThixOffice.Core.Business;
using ThixOffice.Core.Commands;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Editing;
using ThixWrite.Core.Model;
using ThixWrite.Dialogs;

namespace ThixWrite.Editor;

/// <summary>
/// The commands of pictures: Einfügen › Bilder, and the contextual tab Bildformat (shown while a picture is selected):
/// Alternativtext, Bild ändern, Größe zurücksetzen, the alignment of its paragraph, Höhe and Breite (cm, the aspect ratio kept).
/// </summary>
public static class PictureCommands
{
    /// <summary>The context of the contextual tab (shown while one picture is selected).</summary>
    public const string Context = "picture";

    private const double PointsPerCm = 72 / 2.54;

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool HasEditor() => Editor() is not null;
        bool Selected() => Editor()?.Session.SelectedImage is not null;
        ImageInline? Picture() => Editor()?.Session.SelectedImage?.Image;

        var commands = window.Commands;
        commands.Add(new OfficeCommand(WriteCommandIds.InsertPicture, T("Bilder", "Pictures"), () => Editor()?.InsertPictureFromDialogAsync() ?? Task.CompletedTask)
        {
            Icon = "image", CanExecute = HasEditor,
            Description = T("Fügt ein Bild aus einer Datei ein (PNG, JPEG, GIF, BMP).", "Inserts a picture from a file (PNG, JPEG, GIF, BMP)."), Keywords = IsGerman ? ["bild", "foto", "grafik", "einfügen", "png", "jpeg"] : ["picture", "photo", "image", "insert", "png", "jpeg"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PictureAltText, T("Alternativtext", "Alt Text"), () => Editor() is { } editor ? AltTextDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "text-box", CanExecute = Selected,
            Description = T("Beschreibt das Bild für Menschen, die es nicht sehen (Bildschirmleser).", "Describes the picture for people who cannot see it (screen readers)."), Keywords = IsGerman ? ["barrierefreiheit", "beschreibung", "alt"] : ["accessibility", "description", "alt text"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PictureChange, T("Bild ändern", "Change Picture"), () => Editor()?.ChangePictureFromDialogAsync() ?? Task.CompletedTask)
        {
            Icon = "refresh", CanExecute = Selected,
            Description = T("Ersetzt das Bild durch ein anderes; die Breite bleibt.", "Replaces the picture with another one; the width stays."), Keywords = IsGerman ? ["ersetzen", "austauschen"] : ["replace", "swap"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PictureResetSize, T("Größe zurücksetzen", "Reset Size"), () => Editor()?.Session.ResetImageSize())
        {
            Icon = "restore", CanExecute = Selected,
            Description = T("Zeigt das Bild wieder in seiner eigenen Größe (höchstens so breit wie der Text).", "Shows the picture in its own size again (at most as wide as the text)."),
        });

        foreach (var (id, label, icon, alignment) in new[]
                 {
                     (WriteCommandIds.PictureAlignLeft, T("Links", "Left"), "align-left", ParagraphAlignment.Left),
                     (WriteCommandIds.PictureAlignCenter, T("Zentriert", "Center"), "align-center", ParagraphAlignment.Center),
                     (WriteCommandIds.PictureAlignRight, T("Rechts", "Right"), "align-right", ParagraphAlignment.Right),
                 })
        {
            commands.Add(new OfficeCommand(id, label, () => Editor()?.Session.SetAlignment(alignment))
            {
                Icon = icon, CanExecute = Selected, IsSearchable = false,
                IsChecked = () => Editor()?.Session.GetFormatting().Alignment is { IsMixed: false } current && current.Value == alignment,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.PictureWrap, T("Textumbruch", "Wrap Text"), () => Task.CompletedTask)
        {
            Icon = "wrap-text", CanExecute = Selected,
            Description = T("Legt fest, wie der Text um das Bild fließt: in der Zeile, rundherum, darüber und darunter, dahinter oder davor.", "Sets how the text flows around the picture: in line, around it, above and below, behind or in front."),
            Keywords = IsGerman ? ["umbruch", "layoutoptionen", "frei positionieren", "quadrat", "hinter den text", "vor den text"] : ["wrap", "layout options", "position freely", "square", "behind text", "in front of text"],
        });
        foreach (var (choiceId, label, icon, wrap) in WrapChoices)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.PictureWrap}.{choiceId}", label, () => SetWrap(Editor(), wrap))
            {
                Icon = icon, CanExecute = Selected, IsSearchable = false,
                IsChecked = () => Editor()?.Session.SelectedImageWrap == wrap,
            });
        }

        commands.Add(new OfficeValueCommand(WriteCommandIds.PictureHeight, T("Höhe", "Height"), OfficeValueKind.Number,
            () => Picture() is { } picture ? Centimetres(picture.Height) : null,
            value => Resize(Editor(), value, byWidth: false))
        {
            Icon = "", CanExecute = Selected, IsSearchable = false,
        });
        commands.Add(new OfficeValueCommand(WriteCommandIds.PictureWidth, T("Breite", "Width"), OfficeValueKind.Number,
            () => Picture() is { } picture ? Centimetres(picture.Width) : null,
            value => Resize(Editor(), value, byWidth: true))
        {
            Icon = "", CanExecute = Selected, IsSearchable = false,
        });
    }

    /// <summary>Word's "Textumbruch" choices: id, label, icon, wrap.</summary>
    public static IReadOnlyList<(string Id, string Label, string Icon, PictureWrap Wrap)> WrapChoices =>
    [
        ("inline", T("Mit Text in Zeile", "In Line with Text"), "type", PictureWrap.InLine),
        ("square", T("Quadrat", "Square"), "wrap-text", PictureWrap.Square),
        ("topBottom", T("Oben und unten", "Top and Bottom"), "row-insert", PictureWrap.TopAndBottom),
        ("behind", T("Hinter den Text", "Behind Text"), "layers", PictureWrap.BehindText),
        ("front", T("Vor den Text", "In Front of Text"), "layers", PictureWrap.InFrontOfText),
    ];

    /// <summary>A picture that starts to float stays where it was shown.</summary>
    private static void SetWrap(WriteEditor? editor, PictureWrap wrap)
    {
        if (editor?.Session.SelectedImage is not { } selected)
        {
            return;
        }

        var at = selected.Image.Anchor is null ? editor.Layout.InlineOffsetsOf(selected.Position) : null;
        editor.Session.SetImageWrap(wrap, at);
    }

    private static string Centimetres(double points) => Math.Round(points / PointsPerCm, 2).ToString(CultureInfo.InvariantCulture);

    /// <summary>A new height or width in cm; the other follows (the aspect ratio stays, as with Word's "Seitenverhältnis sperren").</summary>
    private static void Resize(WriteEditor? editor, string? value, bool byWidth)
    {
        if (editor?.Session.SelectedImage is not { } selected
            || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var centimetres) || centimetres <= 0)
        {
            return;
        }

        var image = selected.Image;
        var points = centimetres * PointsPerCm;
        var ratio = image.Height / image.Width;
        editor.Session.SetImageSize(byWidth ? points : points / ratio, byWidth ? points * ratio : points);
    }
}
