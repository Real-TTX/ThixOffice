using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Model;
using ThixWrite.Dialogs;

namespace ThixWrite.Editor;

/// <summary>Entwurf › Dokumentformatierung (Designs, Farben, Schriftarten) and Seitenhintergrund › Wasserzeichen.</summary>
public static class DesignCommands
{
    public static string DesignId(int index) => $"{WriteCommandIds.Design}.{index}";

    public static string ColorsId(int index) => $"{WriteCommandIds.ThemeColors}.{index}";

    public static string FontsId(int index) => $"{WriteCommandIds.ThemeFonts}.{index}";

    public static string WatermarkId(int index) => $"{WriteCommandIds.Watermark}.{index}";

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool HasEditor() => Editor() is not null;
        var commands = window.Commands;

        commands.Add(new OfficeCommand(WriteCommandIds.Design, T("Designs", "Themes"), () => Task.CompletedTask)
        {
            Icon = "sparkles", CanExecute = HasEditor,
            Description = T("Gibt dem ganzen Dokument andere Designfarben und -schriftarten; Überschriften und Formatvorlagen folgen.", "Gives the whole document other theme colors and fonts; headings and styles follow."),
            Keywords = IsGerman ? ["design", "thema", "theme", "aussehen"] : ["design", "theme", "look"],
        });
        for (var index = 0; index < DocumentDesign.All.Count; index++)
        {
            var design = DocumentDesign.All[index];
            commands.Add(new OfficeCommand(DesignId(index), design.Name, () => Editor()?.Session.ApplyDesign(design))
            {
                Icon = "sparkles", CanExecute = HasEditor, IsSearchable = false,
                IsChecked = () => Editor()?.Session is { } session && session.CurrentThemeColors == design.Colors && session.CurrentThemeFonts == design.Fonts,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.ThemeColors, T("Farben", "Colors"), () => Task.CompletedTask)
        {
            Icon = "palette", CanExecute = HasEditor,
            Description = T("Wählt die Designfarben des Dokuments (Akzentfarben der Überschriften, Tabellen und Formen).", "Chooses the theme colors of the document (accent colors of headings, tables and shapes)."),
            Keywords = IsGerman ? ["farben", "designfarben", "farbschema"] : ["colors", "theme colors", "color scheme"],
        });
        for (var index = 0; index < ThemeColorSet.All.Count; index++)
        {
            var colors = ThemeColorSet.All[index];
            commands.Add(new OfficeCommand(ColorsId(index), colors.Name, () => Editor()?.Session.SetThemeColors(colors))
            {
                Icon = "palette", CanExecute = HasEditor, IsSearchable = false,
                IsChecked = () => Editor()?.Session.CurrentThemeColors == colors,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.ThemeFonts, T("Schriftarten", "Fonts"), () => Task.CompletedTask)
        {
            Icon = "type", CanExecute = HasEditor,
            Description = T("Wählt die Designschriftarten des Dokuments: eine für Überschriften, eine für den Text.", "Chooses the theme fonts of the document: one for headings, one for the text."),
            Keywords = IsGerman ? ["schriftarten", "designschriftarten", "fonts"] : ["fonts", "theme fonts"],
        });
        for (var index = 0; index < ThemeFontSet.All.Count; index++)
        {
            var fonts = ThemeFontSet.All[index];
            commands.Add(new OfficeCommand(FontsId(index), $"{fonts.Name} ({fonts.Heading} / {fonts.Body})", () => Editor()?.Session.SetThemeFonts(fonts))
            {
                Icon = "type", CanExecute = HasEditor, IsSearchable = false,
                IsChecked = () => Editor()?.Session.CurrentThemeFonts == fonts,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.Watermark, T("Wasserzeichen", "Watermark"), () => Task.CompletedTask)
        {
            Icon = "layers", CanExecute = HasEditor,
            Description = T("Legt einen Text wie „VERTRAULICH“ oder ein Bild blass hinter den Text jeder Seite.", "Puts a text like “CONFIDENTIAL” or a picture faintly behind the text of every page."),
            Keywords = IsGerman ? ["wasserzeichen", "vertraulich", "entwurf", "hintergrund"] : ["watermark", "confidential", "draft", "background"],
        });
        for (var index = 0; index < Watermark.Texts.Count; index++)
        {
            var text = Watermark.Texts[index];
            commands.Add(new OfficeCommand(WatermarkId(index), text, () => Editor()?.Session.SetWatermark(new Watermark { Text = text, FontFamily = Editor()!.Session.Document.Theme.MinorFont }))
            {
                Icon = "type", CanExecute = HasEditor, IsSearchable = false,
                IsChecked = () => Editor()?.Session.CurrentWatermark?.Text == text,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.WatermarkCustom, T("Benutzerdefiniertes Wasserzeichen …", "Custom Watermark …"), () => Editor() is { } editor ? WatermarkDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "edit", CanExecute = HasEditor,
            Description = T("Eigener Text, Schriftart und Farbe oder ein Bild als Wasserzeichen.", "Your own text, font and color or a picture as a watermark."), Keywords = IsGerman ? ["wasserzeichen", "bildwasserzeichen", "textwasserzeichen"] : ["watermark", "picture watermark", "text watermark"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.WatermarkRemove, T("Wasserzeichen entfernen", "Remove Watermark"), () => Editor()?.Session.SetWatermark(null))
        {
            Icon = "trash", CanExecute = () => Editor()?.Session.CurrentWatermark is not null,
            Description = T("Nimmt das Wasserzeichen aus allen Kopfzeilen.", "Takes the watermark out of every header."), Keywords = IsGerman ? ["wasserzeichen", "entfernen"] : ["watermark", "remove"],
        });
    }
}
