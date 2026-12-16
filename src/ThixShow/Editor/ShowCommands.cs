using System.Globalization;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Rendering;
using ThixOffice.Desktop.Shell;
using ThixShow.Core.Editing;
using ThixShow.Core.Model;
using ThixShow.Dialogs;
using ThixShow.Show;

namespace ThixShow.Editor;

/// <summary>
/// ThixShow's commands of the Start tab, the clipboard, the slides, the text and the arrangement (the shell's – Neu, Speichern,
/// Rückgängig, Zoom … – are there already). Each acts on the window's <see cref="ShowEditor"/> when it runs and reads its state from
/// the session (the formatting of the selection, cached by the core).
/// <para>
/// Shortcuts of the German PowerPoint: Strg+C/X/V, Strg+D duplizieren, Strg+M neue Folie, Strg+Umschalt+F / K / U fett / kursiv /
/// unterstrichen (also Strg+B, Strg+I, Strg+U), Strg+L / E / R / J ausrichten, Strg+Umschalt+&gt; / &lt; Schrift größer / kleiner,
/// Strg+Leertaste Zeichenformat löschen, Strg+G gruppieren, Strg+Umschalt+G Gruppierung aufheben, Strg+A alles markieren,
/// Strg+F Suchen, Strg+H Ersetzen, Strg+K Link, F5 / Umschalt+F5 Bildschirmpräsentation, Alt+F5 Referentenansicht testen, Alt+Umschalt+→/← Ebene, Entf löschen.
/// The Mac keeps ⌘ for Strg and uses ⇧⌘↩ / ⌘↩ / ⌥⌘↩ for the show.
/// </para>
/// </summary>
public static class ShowCommands
{
    /// <summary>The line spacings of Start › Zeilenabstand (100 000 = single).</summary>
    public static IReadOnlyList<(string Id, string Label, int Percent)> LineSpacings =>
    [
        ("1.0", T("1,0", "1.0"), 100000), ("1.5", T("1,5", "1.5"), 150000), ("2.0", T("2,0", "2.0"), 200000), ("2.5", T("2,5", "2.5"), 250000), ("3.0", T("3,0", "3.0"), 300000),
    ];

    public static IReadOnlyList<string> FontSizes =>
        ["8", "9", "10", T("10,5", "10.5"), "11", "12", "14", "16", "18", "20", "24", "28", "32", "36", "40", "44", "48", "54", "60", "66", "72", "80", "88", "96"];

    public static void Add(OfficeWindow window)
    {
        ShowEditor? Editor() => window.Editor as ShowEditor;
        bool HasEditor() => Editor() is not null;
        bool HasSlide() => Editor()?.Session.CurrentSlide is not null;
        bool HasShapes() => Editor() is { } editor && !editor.Session.Selection.Shapes.IsEmpty;
        bool HasText() => Editor() is { } editor && (editor.Session.Selection.Text is not null || !editor.Session.Selection.Shapes.IsEmpty);
        SelectionFormatting? Format() => Editor() is { } editor && HasText() ? editor.Session.GetFormatting() : null;
        void Run(string label, Action<ShowEditor> action)
        {
            if (Editor() is { } editor)
            {
                _ = editor.RunAsync(label, () => action(editor));
            }
        }

        var commands = window.Commands;

        // ===== Zwischenablage =====
        commands.Add(new OfficeCommand(ShowCommandIds.Paste, T("Einfügen", "Paste"), () => Editor()?.Clipboard.PasteAsync() ?? Task.CompletedTask)
        {
            Icon = "paste", Shortcut = "Ctrl+V", YieldsToTextField = true, CanExecute = HasEditor,
            Description = T("Fügt den Inhalt der Zwischenablage ein: Folien, Formen, Text oder ein Bild.", "Pastes the content of the Clipboard: slides, shapes, text or a picture."), Keywords = IsGerman ? ["zwischenablage", "einsetzen"] : ["clipboard", "insert"],
        });
        commands.Add(new OfficeCommand(ShowCommandIds.PasteText, T("Nur den Text übernehmen", "Keep Text Only"), () => Editor()?.Clipboard.PasteAsync(textOnly: true) ?? Task.CompletedTask)
        {
            Icon = "file-text", Shortcut = "Ctrl+Shift+V", CanExecute = HasEditor, IsSearchable = true,
            Description = T("Fügt nur den Text der Zwischenablage ein, ohne Formatierung.", "Pastes only the text of the Clipboard, without formatting."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Cut, T("Ausschneiden", "Cut"), () => Editor()?.Clipboard.CopyAsync(cut: true) ?? Task.CompletedTask)
        {
            Icon = "cut", Shortcut = "Ctrl+X", YieldsToTextField = true, CanExecute = HasEditor,
            Description = T("Verschiebt die Markierung an die Stelle, an der Sie sie einfügen.", "Moves the selection to where you paste it."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Copy, T("Kopieren", "Copy"), () => Editor()?.Clipboard.CopyAsync(cut: false) ?? Task.CompletedTask)
        {
            Icon = "copy", Shortcut = "Ctrl+C", YieldsToTextField = true, CanExecute = HasEditor,
            Description = T("Legt die Markierung in die Zwischenablage – den Text auch für andere Programme.", "Puts the selection on the Clipboard – the text also for other programs."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Duplicate, T("Duplizieren", "Duplicate"), () => Run(T("Duplizieren", "Duplicate"), editor =>
        {
            if (editor.FocusedArea == EditorArea.Slides || editor.Session.Selection.Shapes.IsEmpty)
            {
                editor.Session.DuplicateSlides(editor.SelectedSlideIds);
            }
            else
            {
                editor.Session.DuplicateShapes();
            }
        }))
        {
            Icon = "copy", Shortcut = "Ctrl+D", CanExecute = HasSlide,
            Description = T("Legt eine Kopie der markierten Formen (oder Folien) gleich daneben an.", "Makes a copy of the selected shapes (or slides) right next to them."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.SelectAll, T("Alle auswählen", "Select All"), () => Run(T("Markieren", "Select"), editor =>
        {
            if (editor.Session.Selection.Text is not null)
            {
                editor.Session.SelectAllText();
            }
            else if (editor.FocusedArea == EditorArea.Slides || editor.CurrentView == ShowView.Sorter)
            {
                editor.Session.SelectSlides(editor.Session.Presentation.Slides.Select(slide => slide.Id));
            }
            else
            {
                editor.Session.SelectAllShapes();
            }
        }))
        {
            Icon = "list-checks", Shortcut = "Ctrl+A", YieldsToTextField = true, CanExecute = HasSlide,
            Description = T("Markiert alle Formen der Folie (im Text: den ganzen Text; in den Miniaturen: alle Folien).", "Selects all shapes on the slide (in text: all the text; in the thumbnails: all slides)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Delete, T("Löschen", "Delete"), () => Editor() is { } editor && editor.FocusedArea == EditorArea.Slides ? editor.DeleteSlidesAsync() : RunTask(Editor(), T("Löschen", "Delete"), editor => editor.Session.DeleteShapes()))
        {
            Icon = "trash", CanExecute = () => HasShapes() || Editor()?.FocusedArea == EditorArea.Slides, IsSearchable = false,
            Description = T("Löscht die markierten Formen oder Folien.", "Deletes the selected shapes or slides."),
        });

        // ===== Folien =====
        commands.Add(new OfficeCommand(ShowCommandIds.NewSlide, T("Neue Folie", "New Slide"), () => Run(T("Neue Folie", "New Slide"), editor => editor.Session.AddSlide()))
        {
            Icon = "slide-add", Shortcut = "Ctrl+M", CanExecute = HasEditor,
            Description = T("Fügt nach der aktuellen Folie eine neue Folie mit dem passenden Layout ein.", "Adds a new slide with a matching layout after the current slide."), Keywords = IsGerman ? ["folie hinzufügen"] : ["add slide"],
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.NewSlideLayout, T("Neue Folie mit Layout", "New Slide with Layout"), OfficeValueKind.Choice, () => null,
            value => Run(T("Neue Folie", "New Slide"), editor => editor.Session.AddSlide(uint.TryParse(value, CultureInfo.InvariantCulture, out var id) ? id : null)))
        {
            Icon = "slide-add", CanExecute = HasEditor, IsSearchable = false,
            Description = T("Fügt eine neue Folie mit dem gewählten Layout ein.", "Adds a new slide with the chosen layout."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.Layout, "Layout", OfficeValueKind.Choice,
            () => Editor()?.Session.CurrentSlide?.LayoutId.ToString(CultureInfo.InvariantCulture),
            value => Run("Layout", editor =>
            {
                if (uint.TryParse(value, CultureInfo.InvariantCulture, out var id))
                {
                    editor.Session.ChangeLayout(editor.SelectedSlideIds, id);
                }
            }))
        {
            Icon = "template", CanExecute = HasSlide,
            Description = T("Gibt den markierten Folien ein anderes Layout; ihr Inhalt wandert in die passenden Platzhalter.", "Gives the selected slides another layout; their content moves into the matching placeholders."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.ResetSlide, T("Zurücksetzen", "Reset"), () => Run(T("Zurücksetzen", "Reset"), editor => editor.Session.ResetSlides(editor.SelectedSlideIds)))
        {
            Icon = "restore", CanExecute = HasSlide,
            Description = T("Setzt Position, Größe und Formatierung der Platzhalter auf die des Layouts zurück.", "Resets the position, size and formatting of the placeholders to those of the layout."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.DuplicateSlide, T("Folie duplizieren", "Duplicate Slide"), () => Run(T("Folie duplizieren", "Duplicate Slide"), editor => editor.Session.DuplicateSlides(editor.SelectedSlideIds)))
        {
            Icon = "copy", CanExecute = HasSlide, Description = T("Legt eine Kopie der markierten Folien direkt dahinter an.", "Makes a copy of the selected slides right after them."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.DeleteSlide, T("Folie löschen", "Delete Slide"), () => Editor()?.DeleteSlidesAsync() ?? Task.CompletedTask)
        {
            Icon = "trash", CanExecute = HasSlide, Description = T("Löscht die markierten Folien.", "Deletes the selected slides."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.HideSlide, T("Folie ausblenden", "Hide Slide"), () => Run(T("Folie ausblenden", "Hide Slide"), editor =>
        {
            var ids = editor.SelectedSlideIds;
            var hide = !ids.All(id => editor.Session.Presentation.FindSlide(id)?.Hidden == true);
            editor.Session.SetSlidesHidden(ids, hide);
        }))
        {
            Icon = "eye-off", CanExecute = HasSlide,
            IsChecked = () => Editor() is { } editor && editor.SelectedSlideIds.Count > 0 && editor.SelectedSlideIds.All(id => editor.Session.Presentation.FindSlide(id)?.Hidden == true),
            Description = T("Blendet die markierten Folien in der Bildschirmpräsentation aus (sie bleiben in der Datei).", "Hides the selected slides in the slide show (they stay in the file)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.AddSection, T("Abschnitt hinzufügen", "Add Section"), () => SectionDialogs.AddAsync(window, Editor()))
        {
            Icon = "list", CanExecute = HasSlide, Description = T("Beginnt vor der aktuellen Folie einen neuen Abschnitt.", "Starts a new section before the current slide."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.RenameSection, T("Abschnitt umbenennen", "Rename Section"), () => SectionDialogs.RenameAsync(window, Editor()))
        {
            Icon = "edit", CanExecute = () => Editor() is { } editor && editor.Session.Selection.CurrentSlide is { } id && editor.Session.Presentation.SectionOf(id) is not null,
            Description = T("Gibt dem Abschnitt der aktuellen Folie einen neuen Namen.", "Gives the section of the current slide a new name."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.RemoveSection, T("Abschnitt entfernen", "Remove Section"), () => Run(T("Abschnitt entfernen", "Remove Section"), editor =>
        {
            if (editor.Session.Selection.CurrentSlide is { } id && editor.Session.Presentation.SectionOf(id) is { } section)
            {
                editor.Session.RemoveSection(section.Id);
            }
        }))
        {
            Icon = "x", CanExecute = () => Editor() is { } editor && editor.Session.Selection.CurrentSlide is { } id && editor.Session.Presentation.SectionOf(id) is not null,
            Description = T("Entfernt den Abschnitt der aktuellen Folie (die Folien bleiben).", "Removes the section of the current slide (the slides stay)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Section, T("Abschnitt", "Section"), () => SectionDialogs.AddAsync(window, Editor()))
        {
            Icon = "list", CanExecute = HasSlide, IsSearchable = false, Description = T("Abschnitte gliedern die Folien.", "Sections organize the slides."),
        });

        // ===== Schriftart =====
        commands.Add(new OfficeValueCommand(ShowCommandIds.FontName, T("Schriftart", "Font"), OfficeValueKind.Text,
            () => Format()?.FontFamily is { IsMixed: false, Value: { } family } ? family : null,
            value => Run(T("Schriftart", "Font"), editor =>
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    editor.Session.SetFontFamily(value.Trim());
                }
            }))
        {
            Icon = "type", Options = OfficeFonts.Families, CanExecute = HasText, Shortcut = "Ctrl+Shift+A",
            Description = T("Wählt eine Schriftart für den markierten Text.", "Chooses a font for the selected text."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.FontSize, T("Schriftgrad", "Font Size"), OfficeValueKind.Text,
            () => Format()?.FontSize is { IsMixed: false, Value: var size and > 0 } ? size.ToString("0.#", IsGerman ? CultureInfo.GetCultureInfo("de-DE") : CultureInfo.InvariantCulture) : null,
            value => Run(T("Schriftgrad", "Font Size"), editor =>
            {
                if (double.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var points) && points > 0)
                {
                    editor.Session.SetFontSize(points);
                }
            }))
        {
            Icon = "type", Options = FontSizes, CanExecute = HasText, Shortcut = "Ctrl+Shift+P",
            Description = T("Ändert den Schriftgrad des markierten Texts.", "Changes the font size of the selected text."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.GrowFont, T("Schriftgrad vergrößern", "Increase Font Size"), () => Run(T("Schriftgrad", "Font Size"), editor => editor.Session.GrowFont(true)))
        {
            Icon = "font-grow", Shortcut = "Ctrl+Shift+OemPeriod", CanExecute = HasText, Description = T("Vergrößert den Text um einen Schritt.", "Makes the text one step larger."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.ShrinkFont, T("Schriftgrad verkleinern", "Decrease Font Size"), () => Run(T("Schriftgrad", "Font Size"), editor => editor.Session.GrowFont(false)))
        {
            Icon = "font-shrink", Shortcut = "Ctrl+Shift+OemComma", CanExecute = HasText, Description = T("Verkleinert den Text um einen Schritt.", "Makes the text one step smaller."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Bold, T("Fett", "Bold"), () => Run(T("Fett", "Bold"), editor => editor.Session.ToggleBold()))
        {
            Icon = "bold", Shortcut = "Ctrl+Shift+F", CanExecute = HasText, IsChecked = () => Format()?.Bold.Is(true) == true,
            Description = T("Formatiert den Text fett (auch Strg+B).", "Makes the text bold (also Ctrl+B)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Italic, T("Kursiv", "Italic"), () => Run(T("Kursiv", "Italic"), editor => editor.Session.ToggleItalic()))
        {
            Icon = "italic", Shortcut = "Ctrl+Shift+K", CanExecute = HasText, IsChecked = () => Format()?.Italic.Is(true) == true,
            Description = T("Formatiert den Text kursiv (auch Strg+I).", "Makes the text italic (also Ctrl+I)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Underline, T("Unterstrichen", "Underline"), () => Run(T("Unterstrichen", "Underline"), editor => editor.Session.ToggleUnderline()))
        {
            Icon = "underline", Shortcut = "Ctrl+U", CanExecute = HasText, IsChecked = () => Format()?.Underline.Is(true) == true,
            Description = T("Unterstreicht den Text.", "Underlines the text."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Strikethrough, T("Durchgestrichen", "Strikethrough"), () => Run(T("Durchgestrichen", "Strikethrough"), editor => editor.Session.ToggleStrikethrough()))
        {
            Icon = "strikethrough", CanExecute = HasText, IsChecked = () => Format()?.Strikethrough.Is(true) == true,
            Description = T("Streicht den Text durch.", "Draws a line through the text."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Superscript, T("Hochgestellt", "Superscript"), () => Run(T("Hochgestellt", "Superscript"), editor => editor.Session.SetBaseline(30000)))
        {
            Icon = "superscript", Shortcut = "Ctrl+OemPlus", CanExecute = HasText, Description = T("Stellt den Text klein über die Zeile.", "Puts the text small above the line."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Subscript, T("Tiefgestellt", "Subscript"), () => Run(T("Tiefgestellt", "Subscript"), editor => editor.Session.SetBaseline(-25000)))
        {
            Icon = "subscript", Shortcut = "Ctrl+Shift+OemPlus", CanExecute = HasText, Description = T("Stellt den Text klein unter die Zeile.", "Puts the text small below the line."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.FontColor, T("Schriftfarbe", "Font Color"), OfficeValueKind.Color, () => Editor()?.FontColor,
            value => Run(T("Schriftfarbe", "Font Color"), editor =>
            {
                editor.FontColor = value;
                editor.Session.SetTextColor(ShowPalette.ToColorSpec(value));
            }))
        {
            Icon = "font-colour", CanExecute = HasText, Description = T("Ändert die Farbe des Texts.", "Changes the color of the text."),
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.Highlight, T("Texthervorhebungsfarbe", "Text Highlight Color"), OfficeValueKind.Color, () => Editor()?.HighlightColor,
            value => Run(T("Texthervorhebungsfarbe", "Text Highlight Color"), editor =>
            {
                editor.HighlightColor = value;
                editor.Session.SetHighlight(ShowPalette.ToColorSpec(value));
            }))
        {
            Icon = "highlight", CanExecute = HasText, Description = T("Hinterlegt den Text farbig wie mit einem Textmarker.", "Colors the background of the text like a highlighter pen."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.ClearFormat, T("Alle Formatierungen löschen", "Clear All Formatting"), () => Run(T("Formatierung löschen", "Clear Formatting"), editor => editor.Session.ClearCharacterFormatting()))
        {
            Icon = "clear-format", Shortcut = "Ctrl+Space", CanExecute = HasText, Description = T("Entfernt die Zeichenformatierung des markierten Texts.", "Removes the character formatting of the selected text."),
        });

        // ===== Absatz =====
        commands.Add(new OfficeCommand(ShowCommandIds.Bullets, T("Aufzählungszeichen", "Bullets"), () => Run(T("Aufzählungszeichen", "Bullets"), editor => editor.Session.ToggleBullets()))
        {
            Icon = "list", CanExecute = HasText, IsChecked = () => Format()?.BulletKind.Is("bullet") == true,
            Description = T("Beginnt die Absätze mit Aufzählungszeichen.", "Starts the paragraphs with bullets."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Numbering, T("Nummerierung", "Numbering"), () => Run(T("Nummerierung", "Numbering"), editor => editor.Session.ToggleNumbering()))
        {
            Icon = "list-ordered", CanExecute = HasText, IsChecked = () => Format()?.BulletKind.Is("number") == true,
            Description = T("Nummeriert die Absätze.", "Numbers the paragraphs."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.DecreaseLevel, T("Listenebene verringern", "Decrease List Level"), () => Run(T("Ebene", "Level"), editor => editor.Session.HandleTab(shift: true)))
        {
            Icon = "outdent", Shortcut = "Alt+Shift+Left", CanExecute = () => Editor()?.Session.Selection.Text is not null,
            Description = T("Rückt die Absätze eine Ebene nach links (wie Umschalt+Tab am Zeilenanfang).", "Moves the paragraphs one level to the left (like Shift+Tab at the start of a line)."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.IncreaseLevel, T("Listenebene erhöhen", "Increase List Level"), () => Run(T("Ebene", "Level"), editor => editor.Session.HandleTab(shift: false)))
        {
            Icon = "indent", Shortcut = "Alt+Shift+Right", CanExecute = () => Editor()?.Session.Selection.Text is not null,
            Description = T("Rückt die Absätze eine Ebene nach rechts (wie Tab am Zeilenanfang).", "Moves the paragraphs one level to the right (like Tab at the start of a line)."),
        });
        foreach (var (id, label, icon, alignment, shortcut, description) in new (string, string, string, TextAlignment, string, string)[]
                 {
                     (ShowCommandIds.AlignLeft, T("Linksbündig", "Align Left"), "align-left", TextAlignment.Left, "Ctrl+L", T("Richtet die Absätze linksbündig aus.", "Aligns the paragraphs to the left.")),
                     (ShowCommandIds.AlignCenter, T("Zentriert", "Center"), "align-center", TextAlignment.Center, "Ctrl+E", T("Richtet die Absätze zentriert aus.", "Centers the paragraphs.")),
                     (ShowCommandIds.AlignRight, T("Rechtsbündig", "Align Right"), "align-right", TextAlignment.Right, "Ctrl+R", T("Richtet die Absätze rechtsbündig aus.", "Aligns the paragraphs to the right.")),
                     (ShowCommandIds.Justify, T("Blocksatz", "Justify"), "align-justify", TextAlignment.Justify, "Ctrl+J", T("Richtet die Absätze blocksatz aus.", "Justifies the paragraphs.")),
                 })
        {
            commands.Add(new OfficeCommand(id, label, () => Run(label, editor => editor.Session.SetAlignment(alignment)))
            {
                Icon = icon, Shortcut = shortcut, CanExecute = HasText, IsChecked = () => Format()?.Alignment.Is(alignment) == true,
                Description = description,
            });
        }

        commands.Add(new OfficeCommand(ShowCommandIds.LineSpacing, T("Zeilenabstand", "Line Spacing"), () => Task.CompletedTask)
        {
            Icon = "line-spacing", CanExecute = HasText, IsSearchable = false, Description = T("Legt den Abstand zwischen den Zeilen fest.", "Sets the space between the lines."),
        });
        foreach (var (spacingId, label, percent) in LineSpacings)
        {
            commands.Add(new OfficeCommand($"{ShowCommandIds.LineSpacing}.{spacingId}", label, () => Run(T("Zeilenabstand", "Line Spacing"), editor => editor.Session.SetLineSpacing(TextSpacing.Percent(percent))))
            {
                CanExecute = HasText, IsSearchable = false, Description = F("Zeilenabstand {0}.", "Line spacing {0}.", label),
            });
        }

        foreach (var (id, label, icon, anchor, description) in new (string, string, string, TextAnchor, string)[]
                 {
                     (ShowCommandIds.TextTop, T("Oben", "Top"), "arrow-up", TextAnchor.Top, T("Setzt den Text oben in die Form.", "Puts the text at the top of the shape.")),
                     (ShowCommandIds.TextMiddle, T("Mitte", "Middle"), "minus", TextAnchor.Center, T("Setzt den Text mitte in die Form.", "Puts the text in the middle of the shape.")),
                     (ShowCommandIds.TextBottom, T("Unten", "Bottom"), "arrow-down", TextAnchor.Bottom, T("Setzt den Text unten in die Form.", "Puts the text at the bottom of the shape.")),
                 })
        {
            commands.Add(new OfficeCommand(id, label, () => Run(T("Text ausrichten", "Align Text"), editor => editor.Session.SetBodyProperties(T("Text ausrichten", "Align Text"), body => body with { Anchor = anchor })))
            {
                Icon = icon, CanExecute = HasText, IsChecked = () => Format()?.Anchor.Is(anchor) == true, IsSearchable = false,
                Description = description,
            });
        }

        commands.Add(new OfficeCommand(ShowCommandIds.AlignText, T("Text ausrichten", "Align Text"), () => Task.CompletedTask)
        {
            Icon = "align-center", CanExecute = HasText, Description = T("Setzt den Text oben, in die Mitte oder unten in die Form.", "Puts the text at the top, in the middle or at the bottom of the shape."),
        });

        // ===== Bearbeiten =====
        commands.Add(new OfficeCommand(ShowCommandIds.Find, T("Suchen", "Find"), () => Editor()?.OpenFind(replace: false))
        {
            Icon = "search", Shortcut = "Ctrl+F", CanExecute = HasEditor, Description = T("Sucht Text auf allen Folien.", "Finds text on all slides."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Replace, T("Ersetzen", "Replace"), () => Editor()?.OpenFind(replace: true))
        {
            Icon = "replace", Shortcut = "Ctrl+H", MacShortcut = "Ctrl+Alt+F", CanExecute = HasEditor, Description = T("Ersetzt Text auf allen Folien.", "Replaces text on all slides."),
        });

        ShowDrawingCommands.Add(window, Editor, Run);
        ShowDesignCommands.Add(window, Editor, Run);
        ShowContextMenus.AddCommands(window, Editor, Run);
        ShowChartCommands.Add(window, Editor, Run);

        // ===== Bildschirmpräsentation =====
        commands.Add(new OfficeCommand(ShowCommandIds.StartShow, T("Von Beginn an", "From Beginning"), () => Editor() is { } editor ? SlideShowWindow.StartAsync(window, editor, fromCurrent: false) : Task.CompletedTask)
        {
            Icon = "present", Shortcut = "F5", MacShortcut = "Ctrl+Shift+Enter", CanExecute = () => Editor()?.Session.Presentation.SlideCount > 0,
            Description = T("Startet die Bildschirmpräsentation mit der ersten Folie.", "Starts the slide show from the first slide."), Keywords = IsGerman ? ["präsentieren", "vorführen"] : ["present", "show"],
        });
        commands.Add(new OfficeCommand(ShowCommandIds.StartFromCurrent, T("Ab aktueller Folie", "From Current Slide"), () => Editor() is { } editor ? SlideShowWindow.StartAsync(window, editor, fromCurrent: true) : Task.CompletedTask)
        {
            Icon = "play", Shortcut = "Shift+F5", MacShortcut = "Ctrl+Enter", CanExecute = HasSlide,
            Description = T("Startet die Bildschirmpräsentation mit der aktuellen Folie.", "Starts the slide show from the current slide."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.PresenterView, T("Referentenansicht verwenden", "Use Presenter View"), () => ShowSettings.UsePresenterView = !ShowSettings.UsePresenterView)
        {
            Icon = "monitor", IsChecked = () => ShowSettings.UsePresenterView,
            Description = T("Zeigt auf dem zweiten Bildschirm die Referentenansicht mit Notizen, nächster Folie und Zeitgeber.", "Shows Presenter View with notes, the next slide and a timer on the second screen."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.LoopShow, T("Wiederholen, bis „Esc“ gedrückt wird", "Loop Continuously until “Esc”"), () => ShowSettings.Loop = !ShowSettings.Loop)
        {
            Icon = "refresh", IsChecked = () => ShowSettings.Loop, Description = T("Beginnt nach der letzten Folie wieder mit der ersten.", "Starts again with the first slide after the last one."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.TestPresenterView, T("Referentenansicht testen", "Test Presenter View"), () => Editor() is { } editor ? SlideShowWindow.StartAsync(window, editor, fromCurrent: false, testPresenter: true) : Task.CompletedTask)
        {
            Icon = "presentation", Shortcut = "Alt+F5", MacShortcut = "Ctrl+Alt+Enter", CanExecute = () => Editor()?.Session.Presentation.SlideCount > 0,
            Description = T("Startet die Bildschirmpräsentation mit der Referentenansicht in einem Fenster – zum Ausprobieren ohne zweiten Bildschirm. „Anzeige tauschen“ zeigt die Präsentation selbst.", "Starts the slide show with Presenter View in a window – to try it out without a second screen. “Swap Displays” shows the presentation itself."),
            Keywords = IsGerman ? ["Referent", "Probe", "üben", "Beamer"] : ["presenter", "rehearse", "practice", "projector"],
        });
        commands.Add(new OfficeValueCommand(ShowCommandIds.ChooseScreen, T("Bildschirm", "Monitor"), OfficeValueKind.Text,
            () => ShowScreens.ChoiceOf(ShowScreens.All(window)),
            value => ShowSettings.AudienceScreen = ShowScreens.IndexOf(value))
        {
            Icon = "tv", Keywords = IsGerman ? ["Monitor", "Beamer", "Projektor"] : ["monitor", "screen", "projector"],
            Description = T("Wählt den Bildschirm, auf dem die Präsentation läuft. ", "Chooses the monitor the presentation runs on. ") + ShowScreens.AutomaticRule,
        });

        // ===== Ansicht =====
        foreach (var (id, label, icon, view) in new (string, string, string, ShowView)[]
                 {
                     (ShowCommandIds.ViewNormal, "Normal", "sidebar", ShowView.Normal),
                     (ShowCommandIds.ViewSorter, T("Foliensortierung", "Slide Sorter"), "grid", ShowView.Sorter),
                     (ShowCommandIds.ViewReading, T("Leseansicht", "Reading View"), "book", ShowView.Reading),
                 })
        {
            commands.Add(new OfficeCommand(id, label, () => Editor()?.SetView(view))
            {
                Icon = icon, CanExecute = HasEditor, IsChecked = () => Editor()?.CurrentView == view, Description = F("Zeigt die Präsentation in der Ansicht „{0}“.", "Shows the presentation in the {0} view.", label),
            });
        }

        commands.Add(new OfficeCommand(ShowCommandIds.ToggleNotes, T("Notizen", "Notes"), () =>
        {
            if (Editor() is { } editor)
            {
                editor.SetNotesVisible(!editor.NotesVisible);
            }
        })
        {
            Icon = "comment", CanExecute = HasEditor, IsChecked = () => Editor()?.NotesVisible == true, Description = T("Blendet den Notizenbereich unter der Folie ein oder aus.", "Shows or hides the notes pane below the slide."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.SmartGuides, T("Intelligente Führungslinien", "Smart Guides"), () =>
        {
            if (Editor() is { } editor)
            {
                editor.SmartGuides = !editor.SmartGuides;
            }
        })
        {
            Icon = "ruler", CanExecute = HasEditor, IsChecked = () => Editor()?.SmartGuides == true,
            Description = T("Zeigt beim Verschieben Linien, an denen Formen ausgerichtet einrasten.", "Shows lines while you move shapes, where they snap into alignment."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Gridlines, T("Am Raster ausrichten", "Snap to Grid"), () =>
        {
            if (Editor() is { } editor)
            {
                editor.SnapToGrid = !editor.SnapToGrid;
            }
        })
        {
            Icon = "grid", CanExecute = HasEditor, IsChecked = () => Editor()?.SnapToGrid == true,
            Description = T("Lässt Formen beim Verschieben an einem Raster von 0,2 cm einrasten.", "Snaps shapes to a 0.2 cm grid while you move them."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.FitToWindow, T("An Fenster anpassen", "Fit to Window"), () => Editor()?.FitToWindow())
        {
            Icon = "zoom-in", CanExecute = HasEditor, Description = T("Zeigt die ganze Folie im Fenster.", "Shows the whole slide in the window."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Zoom, "Zoom", () => Editor()?.RequestZoomLevel())
        {
            Icon = "zoom-in", CanExecute = HasEditor, Description = T("Wählt die Vergrößerung der Folie.", "Chooses the magnification of the slide."),
        });
        commands.Add(new OfficeCommand(ShowCommandIds.Print, T("Drucken", "Print"), () => window.ShowBackstage(Pages.ShowPrintPage.PageId))
        {
            Icon = "print", Shortcut = "Ctrl+P", CanExecute = HasEditor,
            Description = T("Druckt Folien, Notizenseiten oder Handzettel.", "Prints slides, notes pages or handouts."),
        });
    }

    /// <summary>
    /// The second places of commands in the ribbon (ids are unique in a definition): each alias runs, reads and enables like its
    /// command; Effektoptionen's entries apply one value of the direction commands. Called after every command exists.
    /// </summary>
    public static void AddAliases(OfficeWindow window)
    {
        var commands = window.Commands;
        foreach (var (alias, id) in new (string, string)[]
                 {
                     (ShowCommandIds.QuickStyles + ".format", ShowCommandIds.QuickStyles),
                     (ShowCommandIds.ShapeFill + ".format", ShowCommandIds.ShapeFill),
                     (ShowCommandIds.ShapeOutline + ".format", ShowCommandIds.ShapeOutline),
                     (ShowCommandIds.ShapeShadow + ".format", ShowCommandIds.ShapeShadow),
                     (ShowCommandIds.BringToFront + ".format", ShowCommandIds.BringToFront),
                     (ShowCommandIds.SendToBack + ".format", ShowCommandIds.SendToBack),
                     (ShowCommandIds.Group + ".format", ShowCommandIds.Group),
                     (ShowCommandIds.BringToFront + ".picture", ShowCommandIds.BringToFront),
                     (ShowCommandIds.SendToBack + ".picture", ShowCommandIds.SendToBack),
                     (ShowCommandIds.RotateRight + ".picture", ShowCommandIds.RotateRight),
                     (ShowCommandIds.BringToFront + ".chart", ShowCommandIds.BringToFront),
                     (ShowCommandIds.SendToBack + ".chart", ShowCommandIds.SendToBack),
                     (ShowContextMenus.Height + ".picture", ShowContextMenus.Height),
                     (ShowContextMenus.Width + ".picture", ShowContextMenus.Width),
                     (ShowCommandIds.AlignShapesLeft + ".menu", ShowCommandIds.AlignShapesLeft),
                     (ShowCommandIds.AlignShapesCenter + ".menu", ShowCommandIds.AlignShapesCenter),
                     (ShowCommandIds.AlignShapesRight + ".menu", ShowCommandIds.AlignShapesRight),
                     (ShowCommandIds.AlignShapesTop + ".menu", ShowCommandIds.AlignShapesTop),
                     (ShowCommandIds.AlignShapesMiddle + ".menu", ShowCommandIds.AlignShapesMiddle),
                     (ShowCommandIds.AlignShapesBottom + ".menu", ShowCommandIds.AlignShapesBottom),
                     (ShowCommandIds.DistributeHorizontally + ".menu", ShowCommandIds.DistributeHorizontally),
                     (ShowCommandIds.DistributeVertically + ".menu", ShowCommandIds.DistributeVertically),
                     (ShowCommandIds.RotateRight + ".menu", ShowCommandIds.RotateRight),
                     (ShowCommandIds.RotateLeft + ".menu", ShowCommandIds.RotateLeft),
                     (ShowCommandIds.FlipVertical + ".menu", ShowCommandIds.FlipVertical),
                     (ShowCommandIds.FlipHorizontal + ".menu", ShowCommandIds.FlipHorizontal),
                     (ShowContextMenus.DeleteRows + ".menu", ShowContextMenus.DeleteRows),
                     (ShowGalleries.NewSlideGallery, ShowCommandIds.NewSlide),
                     (ShowGalleries.NewSlideGallery + ".insert", ShowCommandIds.NewSlide),
                     (ShowGalleries.LayoutGallery, ShowCommandIds.Layout),
                     (ShowGalleries.ShapesGallery, ShowCommandIds.Shapes),
                     (ShowGalleries.ShapesGallery + ".insert", ShowCommandIds.Shapes),
                     (ShowGalleries.ShapesGallery + ".format", ShowCommandIds.Shapes),
                     (ShowGalleries.ShapesGallery + ".change", ShowCommandIds.ChangeShape),
                     (ShowGalleries.DesignGallery, ShowCommandIds.Design),
                     (ShowGalleries.TablePicker, ShowCommandIds.InsertTable),
                 })
        {
            if (commands.Find(id) is { } command)
            {
                commands.Add(Alias(alias, command));
            }
        }

        foreach (var (prefix, options) in new (string, IReadOnlyList<(string Id, string Label)>)[]
                 {
                     (ShowCommandIds.Transition, ShowDesignCommands.TransitionDirections),
                     (ShowCommandIds.Animation, [.. ShowDesignCommands.AnimationDirections.Select(entry => (entry.Id, entry.Label))]),
                 })
        {
            if (commands.Find(prefix + ".direction") is not OfficeValueCommand direction)
            {
                continue;
            }

            commands.Add(new OfficeCommand(prefix + ".options", T("Effektoptionen", "Effect Options"), () => Task.CompletedTask)
            {
                Icon = "sliders", CanExecute = () => direction.IsEnabled || commands.Find(prefix + ".byParagraph")?.IsEnabled == true, IsSearchable = false, Description = direction.Description,
            });
            foreach (var (value, label) in options)
            {
                commands.Add(new OfficeCommand($"{prefix}.direction.{value}", label, () => direction.ApplyAsync(value))
                {
                    CanExecute = () => direction.IsEnabled, IsChecked = () => direction.Value == value, IsSearchable = false, Description = F("Effektoptionen: {0}.", "Effect Options: {0}.", label),
                });
            }
        }
    }

    private static OfficeCommand Alias(string id, OfficeCommand command) => command switch
    {
        OfficeValueCommand value => new OfficeValueCommand(id, value.Label, value.Kind, () => value.Value, chosen => value.ApplyAsync(chosen))
        {
            Icon = value.Icon, CanExecute = () => value.IsEnabled, Options = value.Options, Description = value.Description, IsSearchable = false,
        },
        _ => new OfficeCommand(id, command.Label, () => command.ExecuteAsync())
        {
            Icon = command.Icon, CanExecute = () => command.IsEnabled, IsChecked = command.IsChecked, Description = command.Description, IsSearchable = false,
        },
    };

    /// <summary>Runs a session command and returns its task (for commands whose execution is awaited).</summary>
    internal static Task RunTask(ShowEditor? editor, string label, Action<ShowEditor> action) =>
        editor is null ? Task.CompletedTask : editor.RunAsync(label, () => action(editor));
}
