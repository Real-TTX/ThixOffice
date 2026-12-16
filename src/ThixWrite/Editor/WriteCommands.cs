using System.Globalization;
using ThixOffice.Core.Commands;
using ThixOffice.Core.Models;
using ThixOffice.Desktop.Shell;
using ThixWrite.Core.Editing;
using ThixWrite.Core.Model;
using ThixWrite.Dialogs;

namespace ThixWrite.Editor;

/// <summary>
/// ThixWrite's commands of a window (the shell's – Neu, Speichern, Rückgängig, Zoom … – are there already). Each acts on the
/// window's <see cref="WriteEditor"/> at the time it runs (opening a file into the window brings a new editor) and reads its
/// state from the session's cached <see cref="EditingSession.GetFormatting"/>; mixed values show as unchecked / empty.
/// <para>
/// Shortcuts, as in the German Word where they do not collide: Strg+Umschalt+F/K/U fett/kursiv/unterstrichen with Strg+B/I/U as
/// aliases (Strg+B is therefore not Blocksatz: Blocksatz is Strg+J), Strg+L/E/R links/zentriert/rechts, Strg+F Suchen, Strg+H
/// Ersetzen (⌥⌘F on the Mac, where ⌘H hides the app), Strg+A, Strg+Eingabe Seitenumbruch, Strg+Leertaste Formatierung
/// löschen (⇧⌘Leertaste on the Mac, where ⌘Leertaste is Spotlight), Strg+Umschalt+V Nur Text einfügen, Alt+Umschalt+D Datum
/// und Uhrzeit, Strg+P Exportieren (until printing exists). Grow/shrink font and the formatting marks have no key: their
/// German Word keys (Strg+&lt;, Strg+Umschalt+*) depend on the keyboard layout.
/// </para>
/// </summary>
public static class WriteCommands
{
    private const double PointsPerCm = 72 / 2.54;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>The line spacings of the menu (multiples), as Word offers them.</summary>
    public static IReadOnlyList<double> LineSpacings { get; } = [1, 1.15, 1.5, 2, 2.5, 3];

    /// <summary>The margin presets of Layout › Seitenränder (cm: top, bottom, left, right), as the German Word names them.</summary>
    public static IReadOnlyList<(string Id, string Label, double Top, double Bottom, double Left, double Right)> MarginPresets =>
    [
        ("normal", "Normal", 2.5, 2, 2.5, 2.5),
        ("narrow", T("Schmal", "Narrow"), 1.27, 1.27, 1.27, 1.27),
        ("moderate", T("Mittel", "Moderate"), 2.54, 2.54, 1.91, 1.91),
        ("wide", T("Breit", "Wide"), 2.54, 2.54, 5.08, 5.08),
    ];

    /// <summary>The paper sizes of Layout › Format (points, portrait).</summary>
    public static IReadOnlyList<(string Id, string Label, double Width, double Height)> PaperSizes =>
    [
        ("a4", T("A4 (21 × 29,7 cm)", "A4 (21 × 29.7 cm)"), 595.3, 841.9),
        ("a5", T("A5 (14,8 × 21 cm)", "A5 (14.8 × 21 cm)"), 419.55, 595.3),
        ("a3", T("A3 (29,7 × 42 cm)", "A3 (29.7 × 42 cm)"), 841.9, 1190.55),
        ("letter", T("Letter (21,59 × 27,94 cm)", "Letter (21.59 × 27.94 cm)"), 612, 792),
        ("legal", T("Legal (21,59 × 35,56 cm)", "Legal (21.59 × 35.56 cm)"), 612, 1008),
    ];

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        SelectionFormatting? Format() => Editor()?.Session.GetFormatting();
        bool HasEditor() => Editor() is not null;
        void With(Action<EditingSession> action)
        {
            if (Editor() is { } editor)
            {
                action(editor.Session);
            }
        }

        var commands = window.Commands;

        // Zwischenablage
        commands.Add(new OfficeCommand(WriteCommandIds.Paste, T("Einfügen", "Paste"), () => Editor()?.PasteAsync() ?? Task.CompletedTask)
        {
            Icon = "paste", Shortcut = "Ctrl+V", YieldsToTextField = true,
            Description = T("Fügt den Inhalt der Zwischenablage an der Einfügemarke ein.", "Pastes the content of the clipboard at the insertion point."), Keywords = IsGerman ? ["zwischenablage", "einsetzen"] : ["clipboard", "paste"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PasteText, T("Nur Text einfügen", "Keep Text Only"), () => Editor()?.PasteAsync(textOnly: true) ?? Task.CompletedTask)
        {
            Icon = "file-text", Shortcut = "Ctrl+Shift+V", YieldsToTextField = true,
            Description = T("Fügt den Inhalt der Zwischenablage ohne Formatierung ein.", "Pastes the content of the clipboard without formatting."), Keywords = IsGerman ? ["unformatiert", "zwischenablage"] : ["unformatted", "plain text", "clipboard"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.Cut, T("Ausschneiden", "Cut"), () => Editor()?.CutAsync() ?? Task.CompletedTask)
        {
            Icon = "cut", Shortcut = "Ctrl+X", YieldsToTextField = true, CanExecute = () => Editor()?.Session.Selection.IsCollapsed == false,
            Description = T("Entfernt die Auswahl und legt sie in die Zwischenablage.", "Removes the selection and puts it on the clipboard."),
        });
        commands.Add(new OfficeCommand(WriteCommandIds.Copy, T("Kopieren", "Copy"), () => Editor()?.CopyAsync() ?? Task.CompletedTask)
        {
            Icon = "copy", Shortcut = "Ctrl+C", YieldsToTextField = true, CanExecute = () => Editor()?.Session.Selection.IsCollapsed == false,
            Description = T("Legt die Auswahl in die Zwischenablage.", "Puts the selection on the clipboard."),
        });

        // Schriftart
        commands.Add(new OfficeValueCommand(WriteCommandIds.FontName, T("Schriftart", "Font"), OfficeValueKind.Text,
            () => Format()?.FontFamily is { IsMixed: false } family ? family.Value : null,
            value =>
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    With(session => session.SetFontFamily(value.Trim()));
                }
            })
        {
            Icon = "type", Options = WriteFonts.Families, CanExecute = HasEditor,
            Description = T("Wählt die Schriftart der Auswahl.", "Chooses the font of the selection."), Keywords = IsGerman ? ["font", "schrift"] : ["font", "typeface"],
        });
        commands.Add(new OfficeValueCommand(WriteCommandIds.FontSize, T("Schriftgrad", "Font Size"), OfficeValueKind.Text,
            () => Format()?.FontSize is { IsMixed: false } size ? FormatSize(size.Value) : null,
            value => With(session => session.SetFontSize(ParseSize(value))))
        {
            Icon = "type", Options = [.. FontSizes.Standard.Select(FormatSize)], CanExecute = HasEditor,
            Description = T("Legt die Größe der Schrift in Punkt fest.", "Sets the size of the text in points."), Keywords = IsGerman ? ["größe", "schriftgröße", "punkt"] : ["size", "font size", "point"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.GrowFont, T("Schriftgrad vergrößern", "Increase Font Size"), () => With(session => session.GrowFont()))
        {
            Icon = "font-grow", CanExecute = HasEditor,
            Description = T("Macht die Schrift eine Stufe größer.", "Makes the text one step bigger."), Keywords = IsGerman ? ["größer", "schrift"] : ["bigger", "larger", "font"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ShrinkFont, T("Schriftgrad verkleinern", "Decrease Font Size"), () => With(session => session.GrowFont(false)))
        {
            Icon = "font-shrink", CanExecute = HasEditor,
            Description = T("Macht die Schrift eine Stufe kleiner.", "Makes the text one step smaller."), Keywords = IsGerman ? ["kleiner", "schrift"] : ["smaller", "font"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ClearFormatting, T("Formatierung löschen", "Clear All Formatting"), () => With(session => session.ClearFormatting()))
        {
            Icon = "clear-format", Shortcut = "Ctrl+Space", MacShortcut = "Ctrl+Shift+Space", CanExecute = HasEditor,
            Description = T("Entfernt die Formatierung der Auswahl: Standardtext ohne Zeichenformat.", "Removes the formatting of the selection: plain Normal text."), Keywords = IsGerman ? ["zurücksetzen", "standard", "entfernen"] : ["reset", "normal", "remove", "clear"],
        });
        AddToggle(commands, WriteCommandIds.Bold, T("Fett", "Bold"), "bold", "Ctrl+Shift+F", "Ctrl+B", () => With(session => session.ToggleBold()), () => Format()?.Bold.Is(true) == true, HasEditor, T("Formatiert die Auswahl fett.", "Makes the selection bold."), crossAlias: false);
        AddToggle(commands, WriteCommandIds.Italic, T("Kursiv", "Italic"), "italic", "Ctrl+Shift+K", "Ctrl+I", () => With(session => session.ToggleItalic()), () => Format()?.Italic.Is(true) == true, HasEditor, T("Formatiert die Auswahl kursiv.", "Makes the selection italic."), crossAlias: false);
        AddToggle(commands, WriteCommandIds.Underline, T("Unterstrichen", "Underline"), "underline", "Ctrl+Shift+U", "Ctrl+U", () => With(session => session.ToggleUnderline()),
            () => Format()?.Underline is { IsMixed: false } underline && underline.Value != UnderlineStyle.None, HasEditor, T("Unterstreicht die Auswahl.", "Underlines the selection."), crossAlias: false);
        AddToggle(commands, WriteCommandIds.Strikethrough, T("Durchgestrichen", "Strikethrough"), "strikethrough", null, null, () => With(session => session.ToggleStrikethrough()), () => Format()?.Strikethrough.Is(true) == true, HasEditor, T("Streicht die Auswahl durch.", "Draws a line through the selection."));
        AddToggle(commands, WriteCommandIds.Subscript, T("Tiefgestellt", "Subscript"), "subscript", null, null, () => With(session => session.ToggleSubscript()), () => Format()?.Subscript.Is(true) == true, HasEditor, T("Setzt die Auswahl klein unter die Grundlinie.", "Sets the selection in small letters below the baseline."));
        AddToggle(commands, WriteCommandIds.Superscript, T("Hochgestellt", "Superscript"), "superscript", null, null, () => With(session => session.ToggleSuperscript()), () => Format()?.Superscript.Is(true) == true, HasEditor, T("Setzt die Auswahl klein über die Grundlinie.", "Sets the selection in small letters above the baseline."));
        commands.Add(new OfficeValueCommand(WriteCommandIds.FontColor, T("Schriftfarbe", "Font Color"), OfficeValueKind.Color,
            () => Editor()?.FontColor,
            value =>
            {
                if (Editor() is not { } editor)
                {
                    return;
                }

                editor.FontColor = value;
                editor.Session.SetTextColor(value?.TrimStart('#'));
            })
        {
            Icon = "font-colour", CanExecute = HasEditor,
            Description = T("Färbt den Text der Auswahl.", "Colors the text of the selection."), Keywords = IsGerman ? ["farbe", "textfarbe", "rot", "blau"] : ["color", "text color", "red", "blue"],
        });
        commands.Add(new OfficeValueCommand(WriteCommandIds.Highlight, T("Texthervorhebungsfarbe", "Text Highlight Color"), OfficeValueKind.Color,
            () => Editor()?.HighlightColor,
            value =>
            {
                if (Editor() is not { } editor)
                {
                    return;
                }

                editor.HighlightColor = value;
                editor.Session.SetHighlight(DocumentPalette.HighlightOf(value));
            })
        {
            Icon = "highlight", CanExecute = HasEditor,
            Description = T("Hebt die Auswahl wie mit einem Textmarker hervor.", "Highlights the selection as with a marker pen."), Keywords = IsGerman ? ["markieren", "textmarker", "gelb"] : ["highlight", "marker", "yellow"],
        });

        // Absatz
        AddToggle(commands, WriteCommandIds.Bullets, T("Aufzählungszeichen", "Bullets"), "list", null, null, () => With(session => session.ToggleList(ListKind.Bullet)),
            () => Format()?.List is { IsMixed: false, Value: ListKind.Bullet }, HasEditor, T("Macht die Absätze zu einer Aufzählung mit Punkten.", "Turns the paragraphs into a bulleted list."), IsGerman ? ["liste", "punkte", "aufzählung"] : ["list", "bullets", "bulleted list"]);
        AddToggle(commands, WriteCommandIds.Numbering, T("Nummerierung", "Numbering"), "list-ordered", null, null, () => With(session => session.ToggleList(ListKind.Numbered)),
            () => Format()?.List is { IsMixed: false, Value: ListKind.Numbered }, HasEditor, T("Nummeriert die Absätze (1., 2., 3.).", "Numbers the paragraphs (1., 2., 3.)."), IsGerman ? ["liste", "nummern", "zahlen"] : ["list", "numbers", "numbered list"]);
        commands.Add(new OfficeCommand(WriteCommandIds.DecreaseIndent, T("Einzug verkleinern", "Decrease Indent"), () => With(session => session.DecreaseIndent()))
        {
            Icon = "outdent", CanExecute = HasEditor, Description = T("Rückt die Absätze weniger weit ein (in Listen: eine Ebene höher).", "Moves the paragraphs closer to the margin (in lists: one level up)."), Keywords = IsGerman ? ["einzug", "links"] : ["indent", "left"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.IncreaseIndent, T("Einzug vergrößern", "Increase Indent"), () => With(session => session.IncreaseIndent()))
        {
            Icon = "indent", CanExecute = HasEditor, Description = T("Rückt die Absätze weiter ein (in Listen: eine Ebene tiefer).", "Moves the paragraphs further from the margin (in lists: one level down)."), Keywords = IsGerman ? ["einzug", "einrücken"] : ["indent", "indentation"],
        });
        AddToggle(commands, WriteCommandIds.AlignLeft, T("Linksbündig", "Align Left"), "align-left", "Ctrl+L", null, () => With(session => session.SetAlignment(ParagraphAlignment.Left)),
            () => Format()?.Alignment.Is(ParagraphAlignment.Left) == true, HasEditor, T("Richtet die Absätze am linken Rand aus.", "Aligns the paragraphs with the left margin."), IsGerman ? ["ausrichtung", "links"] : ["alignment", "left"]);
        AddToggle(commands, WriteCommandIds.AlignCenter, T("Zentriert", "Center"), "align-center", "Ctrl+E", null, () => With(session => session.SetAlignment(ParagraphAlignment.Center)),
            () => Format()?.Alignment.Is(ParagraphAlignment.Center) == true, HasEditor, T("Zentriert die Absätze.", "Centers the paragraphs."), IsGerman ? ["ausrichtung", "mitte"] : ["alignment", "center", "middle"]);
        AddToggle(commands, WriteCommandIds.AlignRight, T("Rechtsbündig", "Align Right"), "align-right", "Ctrl+R", null, () => With(session => session.SetAlignment(ParagraphAlignment.Right)),
            () => Format()?.Alignment.Is(ParagraphAlignment.Right) == true, HasEditor, T("Richtet die Absätze am rechten Rand aus.", "Aligns the paragraphs with the right margin."), IsGerman ? ["ausrichtung", "rechts"] : ["alignment", "right"]);
        AddToggle(commands, WriteCommandIds.Justify, T("Blocksatz", "Justify"), "align-justify", "Ctrl+B", "Ctrl+J", () => With(session => session.SetAlignment(ParagraphAlignment.Justify)),
            () => Format()?.Alignment.Is(ParagraphAlignment.Justify) == true, HasEditor, T("Verteilt den Text gleichmäßig zwischen den Rändern.", "Distributes the text evenly between the margins."), IsGerman ? ["ausrichtung", "block"] : ["alignment", "justified", "block"], crossAlias: false);
        commands.Add(new OfficeValueCommand(WriteCommandIds.LineSpacing, T("Zeilenabstand", "Line Spacing"), OfficeValueKind.Choice,
            () => Format()?.LineSpacing is { IsMixed: false, Value: { Rule: LineSpacingRule.Multiple } spacing } ? spacing.Value.ToString(CultureInfo.InvariantCulture) : null,
            value =>
            {
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var multiple))
                {
                    With(session => session.SetLineSpacing(new LineSpacing(LineSpacingRule.Multiple, multiple)));
                }
            })
        {
            Icon = "line-spacing", CanExecute = HasEditor, Options = [.. LineSpacings.Select(spacing => spacing.ToString(CultureInfo.InvariantCulture))],
            Description = T("Legt den Abstand zwischen den Zeilen fest.", "Sets the space between the lines."), Keywords = IsGerman ? ["zeilen", "abstand", "doppelt"] : ["lines", "spacing", "double"],
        });
        foreach (var spacing in LineSpacings)
        {
            var value = spacing;
            commands.Add(new OfficeCommand(LineSpacingId(value), value.ToString("0.0#", MatDesktop.MatLanguage.Culture), () => With(session => session.SetLineSpacing(new LineSpacing(LineSpacingRule.Multiple, value))))
            {
                IsSearchable = false, CanExecute = HasEditor,
                IsChecked = () => Format()?.LineSpacing is { IsMixed: false, Value: { Rule: LineSpacingRule.Multiple } current } && Math.Abs(current.Value - value) < 0.01,
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.ShowMarks, T("Formatierungszeichen", "Show/Hide ¶"), () => ToggleMarks(Editor()))
        {
            Icon = "pilcrow", CanExecute = HasEditor, IsChecked = () => Editor()?.ShowMarks == true,
            Description = T("Zeigt Absatzmarken, Leerzeichen und Tabstopps an – oder blendet sie aus.", "Shows paragraph marks, spaces and tabs – or hides them."), Keywords = IsGerman ? ["absatzmarke", "pilcrow", "steuerzeichen", "¶"] : ["paragraph mark", "pilcrow", "formatting marks", "hidden characters", "¶"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ShowMarksView, T("Formatierungszeichen", "Show/Hide ¶"), () => ToggleMarks(Editor()))
        {
            Icon = "pilcrow", CanExecute = HasEditor, IsChecked = () => Editor()?.ShowMarks == true, IsSearchable = false,
        });

        // Formatvorlagen
        commands.Add(new OfficeValueCommand(WriteCommandIds.Styles, T("Formatvorlagen", "Styles"), OfficeValueKind.Choice,
            () => Format()?.ParagraphStyleId is { IsMixed: false } style ? style.Value : null,
            value =>
            {
                if (!string.IsNullOrEmpty(value))
                {
                    With(session => session.ApplyStyle(value));
                }
            })
        {
            Icon = "template", CanExecute = HasEditor, Options = [.. BuiltInStyles.GalleryOrder],
            Description = T("Formatiert die Absätze mit einer Formatvorlage (Überschrift 1, Titel, Zitat …).", "Formats the paragraphs with a style (Heading 1, Title, Quote …)."), Keywords = IsGerman ? ["überschrift", "titel", "vorlage", "stil"] : ["heading", "title", "style", "quick style"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.StyleFromSelection, T("Auswahl als neue Schnellformatvorlage …", "Create a Style …"), () => Editor()?.StyleFromSelectionAsync() ?? Task.CompletedTask)
        {
            Icon = "plus", CanExecute = HasEditor,
            Description = T("Macht aus der Formatierung der Auswahl eine Formatvorlage im Katalog.", "Makes a style in the gallery from the formatting of the selection."), Keywords = IsGerman ? ["formatvorlage erstellen", "schnellformatvorlage", "stil"] : ["create style", "quick style", "style"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.StyleNew, T("Neue Formatvorlage …", "New Style …"), () => Editor()?.NewStyleAsync() ?? Task.CompletedTask)
        {
            Icon = "template", CanExecute = HasEditor,
            Description = T("Legt eine neue Formatvorlage an: Name, Basis, Folgeabsatz, Schrift und Absatz.", "Creates a new style: name, based on, following paragraph, font and paragraph."), Keywords = IsGerman ? ["formatvorlage", "erstellen", "stil"] : ["style", "create", "new style"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.StyleModify, T("Formatvorlage ändern …", "Modify Style …"), () => Editor()?.ModifyStyleAsync() ?? Task.CompletedTask)
        {
            Icon = "edit", CanExecute = HasEditor,
            Description = T("Ändert die Formatvorlage des Absatzes; alle Absätze mit ihr ändern sich mit.", "Modifies the style of the paragraph; every paragraph with this style changes with it."), Keywords = IsGerman ? ["formatvorlage", "ändern", "anpassen", "stil"] : ["style", "modify", "change", "customize"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.StylesPane, T("Formatvorlagen anzeigen", "Show Styles"), () =>
        {
            if (Editor() is { } editor)
            {
                editor.ShowStyles = !editor.ShowStyles;
            }
        })
        {
            Icon = "sidebar", Shortcut = "Ctrl+Alt+Shift+S", CanExecute = HasEditor, IsChecked = () => Editor()?.ShowStyles == true,
            Description = T("Zeigt alle Formatvorlagen in einem Bereich rechts neben dem Text.", "Shows every style in a pane to the right of the text."), Keywords = IsGerman ? ["formatvorlagenbereich", "stile", "liste"] : ["styles pane", "styles", "list"],
        });

        // Bearbeiten
        commands.Add(new OfficeCommand(WriteCommandIds.Find, T("Suchen", "Find"), () => Editor()?.FindBar.Open(replace: false))
        {
            Icon = "search", Shortcut = "Ctrl+F", CanExecute = HasEditor,
            Description = T("Sucht Text im Dokument.", "Finds text in the document."), Keywords = IsGerman ? ["finden", "text"] : ["find", "search", "text"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.Replace, T("Ersetzen", "Replace"), () => Editor()?.FindBar.Open(replace: true))
        {
            Icon = "replace", Shortcut = "Ctrl+H", MacShortcut = "Ctrl+Alt+F", CanExecute = HasEditor,
            Description = T("Sucht Text und ersetzt ihn durch anderen.", "Finds text and replaces it with other text."), Keywords = IsGerman ? ["austauschen", "suchen"] : ["replace", "exchange", "find"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.SelectAll, T("Alles markieren", "Select All"), () => With(session => session.SelectAll()))
        {
            Icon = "text-box", Shortcut = "Ctrl+A", YieldsToTextField = true, CanExecute = HasEditor,
            Description = T("Markiert das ganze Dokument.", "Selects the whole document."), Keywords = IsGerman ? ["auswahl", "alles", "markieren"] : ["selection", "all", "select"],
        });

        // Einfügen
        commands.Add(new OfficeCommand(WriteCommandIds.PageBreak, T("Seitenumbruch", "Page Break"), () => With(session => session.InsertPageBreak()))
        {
            Icon = "page-break", Shortcut = "Ctrl+Enter", CanExecute = HasEditor,
            Description = T("Beginnt an der Einfügemarke eine neue Seite.", "Starts a new page at the insertion point."), Keywords = IsGerman ? ["umbruch", "neue seite"] : ["break", "new page"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.InsertDateTime, T("Datum und Uhrzeit", "Date & Time"), () =>
            With(session => session.PasteText(IsGerman ? DateTime.Now.ToString("dd.MM.yyyy HH:mm", German) : DateTime.Now.ToString("g", MatDesktop.MatLanguage.Culture))))
        {
            Icon = "clock", Shortcut = "Alt+Shift+D", CanExecute = HasEditor,
            Description = T("Fügt das heutige Datum und die Uhrzeit an der Einfügemarke ein.", "Inserts today's date and the time at the insertion point."), Keywords = IsGerman ? ["datum", "uhrzeit", "heute", "einfügen", "zeit"] : ["date", "time", "today", "insert", "now"],
        });

        // Layout
        AddPageSetupCommands(window, Editor, HasEditor);
        AddNumber(commands, WriteCommandIds.IndentLeft, T("Einzug links", "Indent Left"), "indent", T("Rückt die Absätze links ein (cm).", "Indents the paragraphs from the left (cm)."),
            () => Format()?.IndentLeft, points => With(session => session.SetIndents(points, null, null)), PointsPerCm, HasEditor);
        AddNumber(commands, WriteCommandIds.IndentRight, T("Einzug rechts", "Indent Right"), "outdent", T("Rückt die Absätze rechts ein (cm).", "Indents the paragraphs from the right (cm)."),
            () => Format()?.IndentRight, points => With(session => session.SetIndents(null, points, null)), PointsPerCm, HasEditor);
        AddNumber(commands, WriteCommandIds.SpacingBefore, T("Abstand vor", "Spacing Before"), "arrow-up", T("Abstand über den Absätzen (Punkt).", "Space above the paragraphs (points)."),
            () => Format()?.SpacingBefore, points => With(session => session.SetSpacing(points, null)), 1, HasEditor);
        AddNumber(commands, WriteCommandIds.SpacingAfter, T("Abstand nach", "Spacing After"), "arrow-down", T("Abstand unter den Absätzen (Punkt).", "Space below the paragraphs (points)."),
            () => Format()?.SpacingAfter, points => With(session => session.SetSpacing(null, points)), 1, HasEditor);

        // Ansicht
        commands.Add(new OfficeCommand(WriteCommandIds.ZoomDialog, "Zoom", () => Editor() is { } editor ? ZoomDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "zoom-in", CanExecute = HasEditor, Description = T("Wählt die Vergrößerung des Dokuments.", "Chooses the magnification of the document."), Keywords = IsGerman ? ["vergrößerung", "prozent", "lupe"] : ["magnification", "percent", "magnifier"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ZoomPageWidth, T("Seitenbreite", "Page Width"), () => Editor()?.ZoomToPageWidth())
        {
            Icon = "columns", CanExecute = HasEditor, Description = T("Zeigt die Seite so groß, dass sie die Fensterbreite füllt.", "Shows the page as large as the width of the window."), Keywords = IsGerman ? ["zoom", "breite", "anpassen"] : ["zoom", "width", "fit"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ZoomWholePage, T("Eine Seite", "One Page"), () => Editor()?.ZoomToWholePage())
        {
            Icon = "file", CanExecute = HasEditor, Description = T("Zeigt eine ganze Seite im Fenster.", "Shows a whole page in the window."), Keywords = IsGerman ? ["zoom", "seite", "ganze seite", "anpassen"] : ["zoom", "page", "whole page", "fit"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ZoomMultiplePages, T("Mehrere Seiten", "Multiple Pages"), () => Editor()?.ZoomToMultiplePages())
        {
            Icon = "copy", CanExecute = HasEditor, Description = T("Zeigt zwei ganze Seiten nebeneinander im Fenster.", "Shows two whole pages side by side in the window."), Keywords = IsGerman ? ["zoom", "seiten", "nebeneinander", "zwei"] : ["zoom", "pages", "side by side", "two"],
        });
    }

    /// <summary>The id of the command of one line spacing of the menu.</summary>
    public static string LineSpacingId(double spacing) => $"{WriteCommandIds.LineSpacing}.{spacing.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>A font size as the German ribbon shows it ("10,5").</summary>
    public static string FormatSize(double size) => size.ToString("0.#", MatDesktop.MatLanguage.Culture);

    /// <summary>A typed font size ("10,5", "10.5", "12 pt"), held to Word's 1–1638 pt; refused with a message otherwise.</summary>
    public static double ParseSize(string? text)
    {
        var cleaned = (text ?? "").Replace("pt", "", StringComparison.OrdinalIgnoreCase).Trim().Replace(',', '.');
        if (!double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) || size < 1 || size > 1638)
        {
            throw new BusinessException(T("Bitte geben Sie einen Schriftgrad zwischen 1 und 1638 Punkt ein.", "Please enter a font size between 1 and 1638 points."), "FontSize");
        }

        return Math.Round(size * 2) / 2;
    }

    private static void ToggleMarks(WriteEditor? editor)
    {
        if (editor is not null)
        {
            editor.ShowMarks = !editor.ShowMarks;
        }
    }

    private static void AddPageSetupCommands(OfficeWindow window, Func<WriteEditor?> editor, Func<bool> hasEditor)
    {
        var commands = window.Commands;
        SectionProperties? Setup() => editor()?.Document.Content.FinalSection;
        void Change(Func<SectionProperties, SectionProperties> change) => editor()?.Session.SetPageSetup(change);

        commands.Add(new OfficeCommand(WriteCommandIds.PageSetup, T("Seite einrichten", "Page Setup"), () => editor() is { } current ? PageSetupDialog.ShowAsync(window, current) : Task.CompletedTask)
        {
            Icon = "settings", CanExecute = hasEditor,
            Description = T("Seitenränder, Ausrichtung und Papierformat des Dokuments.", "Margins, orientation and paper size of the document."), Keywords = IsGerman ? ["ränder", "papier", "format", "seite"] : ["margins", "paper", "size", "page"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PageMargins, T("Seitenränder", "Margins"), () => editor() is { } current ? PageSetupDialog.ShowAsync(window, current) : Task.CompletedTask)
        {
            Icon = "margins", CanExecute = hasEditor,
            Description = T("Wählt die Ränder der Seiten.", "Chooses the margins of the pages."), Keywords = IsGerman ? ["ränder", "rand", "seite"] : ["margins", "margin", "page"],
        });
        foreach (var preset in MarginPresets)
        {
            var (id, label, top, bottom, left, right) = preset;
            commands.Add(new OfficeCommand($"{WriteCommandIds.PageMargins}.{id}", label, () => Change(setup => setup with
            {
                MarginTop = top * PointsPerCm,
                MarginBottom = bottom * PointsPerCm,
                MarginLeft = left * PointsPerCm,
                MarginRight = right * PointsPerCm,
            }))
            {
                Icon = "margins", CanExecute = hasEditor, IsSearchable = false,
                Description = F("Oben {0}, unten {1}, links {2}, rechts {3}", "Top {0}, bottom {1}, left {2}, right {3}", Cm(top), Cm(bottom), Cm(left), Cm(right)),
                IsChecked = () => Setup() is { } setup && Near(setup.MarginTop, top) && Near(setup.MarginBottom, bottom) && Near(setup.MarginLeft, left) && Near(setup.MarginRight, right),
            });
        }

        commands.Add(new OfficeCommand(WriteCommandIds.PageMarginsCustom, T("Benutzerdefinierte Seitenränder …", "Custom Margins …"), () => editor() is { } current ? PageSetupDialog.ShowAsync(window, current) : Task.CompletedTask)
        {
            Icon = "sliders", CanExecute = hasEditor, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PageOrientation, T("Ausrichtung", "Orientation"), () => Change(setup => setup.WithOrientation(setup.Orientation == PageOrientation.Portrait ? PageOrientation.Landscape : PageOrientation.Portrait)))
        {
            Icon = "orientation", CanExecute = hasEditor,
            Description = T("Hochformat oder Querformat.", "Portrait or landscape."), Keywords = IsGerman ? ["hochformat", "querformat", "drehen"] : ["portrait", "landscape", "rotate"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.Portrait, T("Hochformat", "Portrait"), () => Change(setup => setup.WithOrientation(PageOrientation.Portrait)))
        {
            Icon = "file", CanExecute = hasEditor, IsSearchable = false, IsChecked = () => Setup()?.Orientation == PageOrientation.Portrait,
        });
        commands.Add(new OfficeCommand(WriteCommandIds.Landscape, T("Querformat", "Landscape"), () => Change(setup => setup.WithOrientation(PageOrientation.Landscape)))
        {
            Icon = "orientation", CanExecute = hasEditor, IsSearchable = false, IsChecked = () => Setup()?.Orientation == PageOrientation.Landscape,
        });
        commands.Add(new OfficeCommand(WriteCommandIds.PageSize, T("Format", "Size"), () => editor() is { } current ? PageSetupDialog.ShowAsync(window, current, PageSetupDialog.PaperTab) : Task.CompletedTask)
        {
            Icon = "file-text", CanExecute = hasEditor,
            Description = T("Wählt das Papierformat (A4, A5, Letter …).", "Chooses the paper size (A4, A5, Letter …)."), Keywords = IsGerman ? ["papier", "papierformat", "größe", "a4"] : ["paper", "paper size", "size", "a4"],
        });
        foreach (var (id, label, width, height) in PaperSizes)
        {
            commands.Add(new OfficeCommand($"{WriteCommandIds.PageSize}.{id}", label, () => Change(setup => WithPaper(setup, width, height)))
            {
                Icon = "file-text", CanExecute = hasEditor, IsSearchable = false,
                IsChecked = () => Setup() is { } setup && IsPaper(setup, width, height),
            });
        }
    }

    /// <summary>The page setup with a paper of <paramref name="width"/> × <paramref name="height"/> (portrait points) in its orientation.</summary>
    public static SectionProperties WithPaper(SectionProperties setup, double width, double height) =>
        setup.Orientation == PageOrientation.Landscape ? setup with { PageWidth = height, PageHeight = width } : setup with { PageWidth = width, PageHeight = height };

    /// <summary>Whether the page setup has that paper (either orientation).</summary>
    public static bool IsPaper(SectionProperties setup, double width, double height) =>
        Math.Abs(Math.Min(setup.PageWidth, setup.PageHeight) - width) < 2 && Math.Abs(Math.Max(setup.PageWidth, setup.PageHeight) - height) < 2;

    private static bool Near(double points, double centimetres) => Math.Abs(points - (centimetres * PointsPerCm)) < 1;

    private static string Cm(double centimetres) => $"{centimetres.ToString("0.##", MatDesktop.MatLanguage.Culture)} cm";

    private static void AddToggle(OfficeCommandRegistry commands, string id, string label, string icon, string? shortcut, string? alias,
        Action run, Func<bool> isChecked, Func<bool> canExecute, string description, IReadOnlyList<string>? keywords = null, bool crossAlias = true)
    {
        commands.Add(new OfficeCommand(id, label, run)
        {
            Icon = icon,
            Shortcut = shortcut,
            MacShortcut = alias,
            CanExecute = canExecute,
            IsChecked = isChecked,
            Description = description,
            Keywords = keywords ?? [],
        });
        if (alias is not null && crossAlias)
        {
            // The other key of the same command (Strg+B beside Strg+Umschalt+F; ⇧⌘F beside ⌘B on the Mac): not offered by the search.
            commands.Add(new OfficeCommand(id + ".alias", label, run) { Shortcut = alias, MacShortcut = shortcut, CanExecute = canExecute, IsSearchable = false });
        }
    }

    private static void AddNumber(OfficeCommandRegistry commands, string id, string label, string icon, string description,
        Func<FormatState<double>?> read, Action<double> apply, double pointsPerUnit, Func<bool> canExecute)
    {
        commands.Add(new OfficeValueCommand(id, label, OfficeValueKind.Number,
            () => read() is { IsMixed: false } state ? Math.Round(state.Value / pointsPerUnit, 2).ToString(CultureInfo.InvariantCulture) : null,
            value =>
            {
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    apply(Math.Max(0, number) * pointsPerUnit);
                }
            })
        {
            Icon = icon, CanExecute = canExecute, Description = description, Keywords = IsGerman ? ["absatz", "einzug", "abstand"] : ["paragraph", "indent", "spacing"],
        });
    }
}
