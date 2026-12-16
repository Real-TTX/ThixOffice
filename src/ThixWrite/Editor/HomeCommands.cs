using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Editing;
using ThixWrite.Core.Model;
using ThixWrite.Dialogs;

namespace ThixWrite.Editor;

/// <summary>
/// Start › Absatz: Sortieren, Rahmen (menu and "Rahmen und Schattierung …"), Schattierung, Mehrstufige Liste with "Listenebene ändern";
/// Entwurf › Seitenränder; Word's keys Strg+Umschalt+Q/D, Strg+Plus/#, Strg+0, Strg+T/Strg+Umschalt+T, Strg+Q.
/// </summary>
public static class HomeCommands
{
    /// <summary>The border menu: id, label, borders (null: Kein Rahmen).</summary>
    public static IReadOnlyList<(string Id, string Label, Func<BorderSet?> Borders)> BorderChoices =>
    [
        ("bottom", T("Rahmenlinie unten", "Bottom Border"), () => new BorderSet(Bottom: new BorderLine("single", 0.5, "auto", 1))),
        ("top", T("Rahmenlinie oben", "Top Border"), () => new BorderSet(Top: new BorderLine("single", 0.5, "auto", 1))),
        ("box", T("Rahmenlinien außen", "Outside Borders"), () => BorderSet.All(new BorderLine("single", 0.5, "auto", 1)) with { InsideHorizontal = null, InsideVertical = null }),
        ("none", T("Kein Rahmen", "No Border"), () => null),
    ];

    /// <summary>The gallery of Mehrstufige Liste: id, label.</summary>
    public static readonly IReadOnlyList<(string Id, string Label)> MultilevelChoices =
        [("outline", "1. 1.1. 1.1.1."), ("parenthesis", "1) a) i)"), ("bullets", "• o ▪")];

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool HasEditor() => Editor() is not null;
        void With(Action<EditingSession> action)
        {
            if (Editor() is { } editor)
            {
                action(editor.Session);
            }
        }

        var commands = window.Commands;
        commands.Add(new OfficeCommand(WriteCommandIds.Sort, T("Sortieren", "Sort"), () => Editor() is { } editor ? SortDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "sort", CanExecute = HasEditor,
            Description = T("Sortiert die markierten Absätze oder die Zeilen der Tabelle – alphabetisch, nach Zahl oder Datum.", "Sorts the selected paragraphs or the rows of the table – alphabetically, by number or by date."), Keywords = IsGerman ? ["sortieren", "alphabetisch", "ordnen"] : ["sort", "alphabetical", "order"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.Borders, T("Rahmen", "Borders"), () => Task.CompletedTask)
        {
            Icon = "borders", CanExecute = HasEditor,
            Description = T("Linien um die markierten Absätze.", "Lines around the selected paragraphs."), Keywords = IsGerman ? ["rahmen", "linie", "absatzrahmen"] : ["borders", "line", "paragraph border"],
        });
        foreach (var (id, label, borders) in BorderChoices)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.Borders}.{id}", label, () => With(session => session.SetParagraphBorders(borders())))
            {
                Icon = "borders", CanExecute = HasEditor, IsSearchable = false,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.BordersDialog, T("Rahmen und Schattierung …", "Borders and Shading …"), () => Editor() is { } editor ? BordersDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "borders", CanExecute = HasEditor,
            Description = T("Rahmen, Seitenrand und Schattierung im Dialog.", "Borders, page border and shading in a dialog."), Keywords = IsGerman ? ["rahmen und schattierung", "seitenrand", "schattierung"] : ["borders and shading", "page border", "shading"],
        });
        commands.Add(new OfficeValueCommand(WriteCommandIds.ParagraphShading, T("Schattierung", "Shading"), OfficeValueKind.Color,
            () => Editor()?.Session is { } session && session.Document.ParagraphAt(session.Selection.Start.Block) is { } paragraph
                ? session.Resolver.ResolveParagraph(paragraph).ShadingFill is { } fill ? "#" + fill : null
                : null,
            value => With(session => session.SetParagraphShading(string.IsNullOrEmpty(value) ? null : value)))
        {
            Icon = "fill", CanExecute = HasEditor,
            Description = T("Färbt den Hintergrund der markierten Absätze.", "Colors the background of the selected paragraphs."), Keywords = IsGerman ? ["schattierung", "hintergrund", "absatzfarbe"] : ["shading", "background", "paragraph color"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PageBorders, T("Seitenränder", "Page Borders"), () => Editor() is { } editor ? BordersDialog.ShowAsync(window, editor, BordersDialog.PageTab) : Task.CompletedTask)
        {
            Icon = "margins", CanExecute = HasEditor,
            Description = T("Ein Rahmen um jede Seite des Abschnitts.", "A border around every page of the section."), Keywords = IsGerman ? ["seitenrand", "seitenrahmen", "rahmen um die seite"] : ["page border", "page frame", "border around the page"],
        });

        commands.Add(new OfficeCommand(WriteCommandIds.Multilevel, T("Liste mit mehreren Ebenen", "Multilevel List"), () => Task.CompletedTask)
        {
            Icon = "list-ordered", CanExecute = HasEditor,
            Description = T("Eine Liste mit Nummern für jede Ebene (1., 1.1., 1.1.1. …).", "A list with numbers for every level (1., 1.1., 1.1.1. …)."), Keywords = IsGerman ? ["mehrstufige liste", "gliederung", "ebenen"] : ["multilevel list", "outline", "levels"],
        });
        foreach (var (id, label) in MultilevelChoices)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.Multilevel}.{id}", label, () => With(session => session.ApplyMultilevelList(id)))
            {
                Icon = "list-ordered", CanExecute = HasEditor, IsSearchable = false,
            });
        }

        for (var level = 1; level <= 9; level++)
        {
            var zeroBased = level - 1;
            commands.Add(new OfficeCommand($"{WriteCommandIds.ListLevel}.{level}", F("Listenebene {0}", "List Level {0}", level), () => With(session => session.SetListLevel(zeroBased)))
            {
                Icon = "indent", IsSearchable = false, CanExecute = () => Editor()?.Session.CurrentListLevel is not null,
                IsChecked = () => Editor()?.Session.CurrentListLevel == zeroBased,
            });
        }

        void Key(string id, string label, string shortcut, string? mac, Action<EditingSession> action) =>
            commands.Add(new OfficeCommand(id, label, () => With(action)) { Shortcut = shortcut, MacShortcut = mac, CanExecute = HasEditor, IsSearchable = false });

        Key(WriteCommandIds.KeySmallCaps, T("Kapitälchen", "Small Caps"), "Ctrl+Shift+Q", "Ctrl+Shift+K", session => session.ToggleSmallCaps());
        Key(WriteCommandIds.KeyDoubleUnderline, T("Doppelt unterstrichen", "Double Underline"), "Ctrl+Shift+D", null, session => session.ToggleDoubleUnderline());
        Key(WriteCommandIds.KeySuperscript, T("Hochgestellt", "Superscript"), "Ctrl+OemPlus", "Ctrl+Shift+OemPlus", session => session.ToggleSuperscript());
        Key(WriteCommandIds.KeySubscript, T("Tiefgestellt", "Subscript"), "Ctrl+OemQuestion", "Ctrl+OemPlus", session => session.ToggleSubscript());
        Key(WriteCommandIds.KeySpaceBefore, T("Abstand vor", "Space Before"), "Ctrl+D0", null, session => session.ToggleSpaceBefore());
        Key(WriteCommandIds.KeyHanging, T("Hängender Einzug", "Hanging Indent"), "Ctrl+T", null, session => session.ChangeHangingIndent(1));
        Key(WriteCommandIds.KeyUnhang, T("Hängenden Einzug verkleinern", "Reduce Hanging Indent"), "Ctrl+Shift+T", null, session => session.ChangeHangingIndent(-1));
        Key(WriteCommandIds.KeyResetParagraph, T("Absatzformat zurücksetzen", "Reset Paragraph Formatting"), "Ctrl+Q", "Ctrl+Alt+Q", session => session.ResetParagraphFormatting());
    }
}
