using System.Globalization;
using SortKey = ThixCalc.Core.Editing.SortKey;
using ThixCalc.Core.Editing;
using ThixCalc.Core.Formatting;
using ThixCalc.Core.Model;
using ThixCalc.Dialogs;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;
using HorizontalAlignment = ThixCalc.Core.Model.HorizontalAlignment;
using VerticalAlignment = ThixCalc.Core.Model.VerticalAlignment;

namespace ThixCalc.Editor;

/// <summary>
/// ThixCalc's commands of the Start tab, the clipboard, the view and the sheets (the shell's – Neu, Speichern, Rückgängig,
/// Zoom … – are there already). Each acts on the window's <see cref="CalcEditor"/> when it runs and reads its state from the
/// active cell's style (Excel's ribbon does the same). While a cell is being edited, commands that change cells first end the
/// input (as clicking the ribbon does in Excel).
/// <para>
/// Shortcuts of the German Excel: Strg+C/X/V, Strg+1 Zellen formatieren, Strg+Umschalt+F / K / U fett / kursiv /
/// unterstrichen (Strg+2 / 3 / 4 as Excel's aliases), Strg+5 durchgestrichen, Strg+U nach unten ausfüllen, Strg+R nach rechts
/// ausfüllen, Strg+Umschalt+4 Währung, Strg+Umschalt+5 Prozent, Strg+Umschalt+1 Zahl (#.##0,00), Strg+Umschalt+6
/// Wissenschaft, Strg+F Suchen, Strg+H Ersetzen (⌥⌘F on the Mac), F5 / Strg+G Gehe zu, Strg+A alles markieren,
/// Alt+Umschalt+0 AutoSumme, Strg+Bild ab / auf nächstes / vorheriges Blatt, Umschalt+F11 neues Blatt, Strg+9 / Strg+0 Zeilen
/// / Spalten ausblenden. In the grid: F2 bearbeiten, F4 $ in Bezügen, Entf Inhalte löschen, Strg+Leertaste / Umschalt+
/// Leertaste Spalte / Zeile markieren.
/// </para>
/// </summary>
public static class CalcCommands
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>The formats of Start › Zahl's list, as German Excel names them (codes in the German notation).</summary>
    public static IReadOnlyList<(string Label, string? LocalCode)> NumberFormats =>
    [
        (T("Standard", "General"), null),
        (T("Zahl", "Number"), "0,00"),
        (T("Währung", "Currency"), "#.##0,00 €"),
        (T("Buchhaltung", "Accounting"), "_-* #.##0,00 €_-;-* #.##0,00 €_-;_-* \"-\"?? €_-;_-@_-"),
        (T("Datum, kurz", "Short Date"), "TT.MM.JJJJ"),
        (T("Datum, lang", "Long Date"), "TTTT, T. MMMM JJJJ"),
        (T("Uhrzeit", "Time"), "hh:mm:ss"),
        (T("Prozent", "Percentage"), "0,00%"),
        (T("Bruch", "Fraction"), "# ?/?"),
        (T("Wissenschaft", "Scientific"), "0,00E+00"),
        (T("Text", "Text"), "@"),
    ];

    /// <summary>The entries of Start › Rahmen, in Excel's order.</summary>
    public static IReadOnlyList<(string Id, string Label, BorderPreset Preset)> BorderChoices =>
    [
        ("bottom", T("Rahmenlinie unten", "Bottom Border"), BorderPreset.Bottom),
        ("top", T("Rahmenlinie oben", "Top Border"), BorderPreset.Top),
        ("left", T("Rahmenlinie links", "Left Border"), BorderPreset.Left),
        ("right", T("Rahmenlinie rechts", "Right Border"), BorderPreset.Right),
        ("none", T("Kein Rahmen", "No Border"), BorderPreset.None),
        ("all", T("Alle Rahmenlinien", "All Borders"), BorderPreset.All),
        ("outside", T("Rahmenlinien außen", "Outside Borders"), BorderPreset.Outside),
        ("thickOutside", T("Dicke Rahmenlinien außen", "Thick Outside Borders"), BorderPreset.ThickOutside),
        ("doubleBottom", T("Doppelte Rahmenlinie unten", "Bottom Double Border"), BorderPreset.DoubleBottom),
        ("thickBottom", T("Dicke Rahmenlinie unten", "Thick Bottom Border"), BorderPreset.ThickBottom),
        ("topBottom", T("Rahmenlinie oben und unten", "Top and Bottom Border"), BorderPreset.TopAndBottom),
        ("topThickBottom", T("Rahmenlinie oben und dicke Rahmenlinie unten", "Top and Thick Bottom Border"), BorderPreset.TopAndThickBottom),
        ("topDoubleBottom", T("Rahmenlinie oben und doppelte Rahmenlinie unten", "Top and Double Bottom Border"), BorderPreset.TopAndDoubleBottom),
        ("inside", T("Rahmenlinien innen", "Inside Borders"), BorderPreset.Inside),
    ];

    /// <summary>The functions of AutoSumme's menu: canonical name and German label.</summary>
    public static IReadOnlyList<(string Function, string Label)> AutoSumFunctions =>
    [
        ("SUM", T("Summe", "Sum")), ("AVERAGE", T("Mittelwert", "Average")), ("COUNT", T("Anzahl", "Count Numbers")), ("MAX", T("Max", "Max")), ("MIN", T("Min", "Min")),
    ];

    public static void Add(OfficeWindow window)
    {
        CalcEditor? Editor() => window.Editor as CalcEditor;
        CellStyle? Style() => Editor()?.Session.ActiveStyle;
        bool Ready() => Editor() is { Editing.IsEditing: false };
        bool HasEditor() => Editor() is not null;

        // Runs a session command after ending an input (a refused input keeps the cell open and the command does not run).
        void With(Action<EditingSession> action)
        {
            if (Editor() is not { } editor || !editor.Editing.Commit())
            {
                return;
            }

            action(editor.Session);
        }

        var commands = window.Commands;

        // ===== Zwischenablage =====
        commands.Add(new OfficeCommand(CalcCommandIds.Paste, T("Einfügen", "Paste"), () => Editor()?.Clipboard.PasteAsync() ?? Task.CompletedTask)
        {
            Icon = "paste", Shortcut = "Ctrl+V", YieldsToTextField = true, CanExecute = HasEditor,
            Description = T("Fügt den Inhalt der Zwischenablage in die markierten Zellen ein.", "Pastes the contents of the clipboard into the selected cells."), Keywords = IsGerman ? ["zwischenablage", "einsetzen"] : ["clipboard", "insert"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Cut, T("Ausschneiden", "Cut"), () => Editor()?.Clipboard.CopyAsync(cut: true) ?? Task.CompletedTask)
        {
            Icon = "cut", Shortcut = "Ctrl+X", YieldsToTextField = true, CanExecute = Ready,
            Description = T("Verschiebt die markierten Zellen an die Stelle, an der Sie sie einfügen.", "Moves the selected cells to where you paste them."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Copy, T("Kopieren", "Copy"), () => Editor()?.Clipboard.CopyAsync(cut: false) ?? Task.CompletedTask)
        {
            Icon = "copy", Shortcut = "Ctrl+C", YieldsToTextField = true, CanExecute = Ready,
            Description = T("Legt die markierten Zellen in die Zwischenablage – auch für andere Programme (Text und HTML-Tabelle).", "Puts the selected cells on the clipboard – also for other programs (text and HTML table)."),
        });
        foreach (var (id, label, icon, mode, transpose) in new (string, string, string, PasteMode, bool)[]
                 {
                     (CalcCommandIds.PasteValues, T("Werte einfügen", "Paste Values"), "file-text", PasteMode.Values, false),
                     (CalcCommandIds.PasteFormulas, T("Formeln einfügen", "Paste Formulas"), "code", PasteMode.Formulas, false),
                     (CalcCommandIds.PasteFormats, T("Formatierung einfügen", "Paste Formatting"), "format-painter", PasteMode.Formats, false),
                     (CalcCommandIds.PasteValuesAndFormats, T("Werte und Zahlenformate einfügen", "Paste Values & Number Formatting"), "percent", PasteMode.ValuesAndNumberFormats, false),
                     (CalcCommandIds.PasteNoBorders, T("Ohne Rahmen einfügen", "Paste No Borders"), "borders", PasteMode.AllExceptBorders, false),
                     (CalcCommandIds.PasteTranspose, T("Transponieren", "Transpose"), "refresh", PasteMode.All, true),
                 })
        {
            var options = new PasteOptions(mode, transpose);
            commands.Add(new OfficeCommand(id, label, () => Editor()?.Clipboard.PasteAsync(options) ?? Task.CompletedTask)
            {
                Icon = icon, CanExecute = () => Ready() && Editor()!.Clipboard.HasOwnContent, IsSearchable = true,
                Description = F("Inhalte einfügen: {0}.", "Paste Special: {0}.", label), Keywords = IsGerman ? ["inhalte einfügen", "einfügen", "werte"] : ["paste special", "paste", "values"],
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.PasteText, T("Nur Text einfügen", "Paste Text Only"), () => Editor()?.Clipboard.PasteAsync(textOnly: true) ?? Task.CompletedTask)
        {
            Icon = "file-text", Shortcut = "Ctrl+Shift+V", CanExecute = Ready,
            Description = T("Fügt den Text der Zwischenablage ein – jede Zeile in eine Zeile, Tabulatoren trennen die Spalten.", "Pastes the text of the clipboard – each line into a row, tabs separate the columns."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.FormatPainter, T("Format übertragen", "Format Painter"), () => Editor()?.ToggleFormatPainter())
        {
            Icon = "format-painter", CanExecute = Ready, IsChecked = () => Editor()?.IsPainting == true,
            Description = T("Übernimmt das Format der markierten Zelle; die nächste Markierung erhält es.", "Picks up the format of the selected cell; the next selection gets it."), Keywords = IsGerman ? ["pinsel", "format kopieren"] : ["brush", "copy format"],
        });

        // ===== Schriftart =====
        commands.Add(new OfficeValueCommand(CalcCommandIds.FontName, T("Schriftart", "Font"), OfficeValueKind.Text,
            () => Style()?.Font.Name,
            value =>
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    With(session => session.SetFont(value.Trim(), session.ActiveStyle.Font.Size));
                }
            })
        {
            Icon = "type", Options = CalcFonts.Families, CanExecute = Ready,
            Description = T("Wählt die Schriftart der markierten Zellen.", "Chooses the font of the selected cells."), Keywords = IsGerman ? ["font", "schrift"] : ["font", "typeface"],
        });
        commands.Add(new OfficeValueCommand(CalcCommandIds.FontSize, T("Schriftgrad", "Font Size"), OfficeValueKind.Text,
            () => Style() is { } style ? style.Font.Size.ToString("0.#", German) : null,
            value =>
            {
                if (double.TryParse(value?.Replace('.', ','), NumberStyles.Float, German, out var size) && size is >= 1 and <= 409)
                {
                    With(session => session.SetFont(session.ActiveStyle.Font.Name, size));
                }
            })
        {
            Icon = "type", Options = [.. EditingSession.FontSizeSteps.Select(size => size.ToString("0.#", German))], CanExecute = Ready,
            Description = T("Legt die Größe der Schrift in Punkt fest.", "Sets the size of the text in points."), Keywords = IsGerman ? ["größe", "schriftgröße", "punkt"] : ["size", "font size", "point"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.GrowFont, T("Schriftgrad vergrößern", "Increase Font Size"), () => With(session => session.ChangeFontSize(grow: true)))
        {
            Icon = "font-grow", CanExecute = Ready, Keywords = IsGerman ? ["größer"] : ["bigger", "larger"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ShrinkFont, T("Schriftgrad verkleinern", "Decrease Font Size"), () => With(session => session.ChangeFontSize(grow: false)))
        {
            Icon = "font-shrink", CanExecute = Ready, Keywords = IsGerman ? ["kleiner"] : ["smaller"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Bold, T("Fett", "Bold"), () => With(session => session.SetBold(!session.ActiveStyle.Font.Bold)))
        {
            Icon = "bold", Shortcut = "Ctrl+Shift+F", MacShortcut = "Ctrl+B", CanExecute = Ready, IsChecked = () => Style()?.Font.Bold == true,
            Description = T("Formatiert die markierten Zellen fett.", "Makes the selected cells bold."), Keywords = IsGerman ? ["dick", "hervorheben"] : ["strong", "emphasize"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Italic, T("Kursiv", "Italic"), () => With(session => session.SetItalic(!session.ActiveStyle.Font.Italic)))
        {
            Icon = "italic", Shortcut = "Ctrl+Shift+K", MacShortcut = "Ctrl+I", CanExecute = Ready, IsChecked = () => Style()?.Font.Italic == true,
            Description = T("Formatiert die markierten Zellen kursiv.", "Makes the selected cells italic."), Keywords = IsGerman ? ["schräg"] : ["slanted"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Underline, T("Unterstrichen", "Underline"),
            () => With(session => session.SetUnderline(session.ActiveStyle.Font.Underline == UnderlineKind.None ? UnderlineKind.Single : UnderlineKind.None)))
        {
            Icon = "underline", Shortcut = "Ctrl+Shift+U", MacShortcut = "Ctrl+U", CanExecute = Ready, IsChecked = () => Style() is { } style && style.Font.Underline != UnderlineKind.None,
            Description = T("Unterstreicht den Inhalt der markierten Zellen.", "Underlines the content of the selected cells."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Strikethrough, T("Durchgestrichen", "Strikethrough"), () => With(session => session.SetStrikethrough(!session.ActiveStyle.Font.Strikethrough)))
        {
            Icon = "strikethrough", Shortcut = "Ctrl+5", CanExecute = Ready, IsChecked = () => Style()?.Font.Strikethrough == true,
            Description = T("Streicht den Inhalt der markierten Zellen durch.", "Draws a line through the content of the selected cells."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Borders, T("Rahmen", "Borders"), () => With(session => session.SetBorderPreset(BorderPreset.Bottom)))
        {
            Icon = "borders", CanExecute = Ready,
            Description = T("Zeichnet Rahmenlinien um die markierten Zellen.", "Draws borders around the selected cells."), Keywords = IsGerman ? ["linie", "umrandung", "gitter"] : ["line", "outline", "grid"],
        });
        foreach (var (id, label, preset) in BorderChoices)
        {
            commands.Add(new OfficeCommand($"{CalcCommandIds.Borders}.{id}", label, () => With(session => session.SetBorderPreset(preset)))
            {
                Icon = preset == BorderPreset.None ? "x" : "borders", CanExecute = Ready, Keywords = IsGerman ? ["rahmen", "linie"] : ["border", "line"],
            });
        }

        commands.Add(new OfficeValueCommand(CalcCommandIds.FillColor, T("Füllfarbe", "Fill Color"), OfficeValueKind.Color,
            () => Editor()?.FillColor,
            value =>
            {
                if (Editor() is { } editor)
                {
                    editor.FillColor = value;
                    With(session => session.SetFill(GridPalette.ToCalc(value)));
                }
            })
        {
            Icon = "fill", CanExecute = Ready, Description = T("Färbt den Hintergrund der markierten Zellen.", "Colors the background of the selected cells."), Keywords = IsGerman ? ["hintergrund", "farbe", "schattierung"] : ["background", "color", "shading"],
        });
        commands.Add(new OfficeValueCommand(CalcCommandIds.FontColor, T("Schriftfarbe", "Font Color"), OfficeValueKind.Color,
            () => Editor()?.FontColor,
            value =>
            {
                if (Editor() is { } editor)
                {
                    editor.FontColor = value;
                    With(session => session.SetFontColor(GridPalette.ToCalc(value)));
                }
            })
        {
            Icon = "font-colour", CanExecute = Ready, Description = T("Färbt den Text der markierten Zellen.", "Colors the text of the selected cells."), Keywords = IsGerman ? ["farbe", "textfarbe"] : ["color", "text color"],
        });

        // ===== Ausrichtung =====
        void Vertical(string id, string label, string icon, VerticalAlignment alignment) =>
            commands.Add(new OfficeCommand(id, label, () => With(session => session.SetVerticalAlignment(alignment)))
            {
                Icon = icon, CanExecute = Ready, IsChecked = () => Style()?.Alignment.Vertical == alignment, Keywords = IsGerman ? ["ausrichtung", "vertikal"] : ["alignment", "vertical"],
            });
        Vertical(CalcCommandIds.AlignTop, T("Oben ausrichten", "Top Align"), "arrow-up", VerticalAlignment.Top);
        Vertical(CalcCommandIds.AlignMiddle, T("Zentriert ausrichten", "Middle Align"), "minus", VerticalAlignment.Center);
        Vertical(CalcCommandIds.AlignBottom, T("Unten ausrichten", "Bottom Align"), "arrow-down", VerticalAlignment.Bottom);

        void Horizontal(string id, string label, string icon, HorizontalAlignment alignment) =>
            commands.Add(new OfficeCommand(id, label, () => With(session => session.SetHorizontalAlignment(Style()?.Alignment.Horizontal == alignment ? HorizontalAlignment.General : alignment)))
            {
                Icon = icon, CanExecute = Ready, IsChecked = () => Style()?.Alignment.Horizontal == alignment, Keywords = IsGerman ? ["ausrichtung", "bündig"] : ["alignment", "align"],
            });
        Horizontal(CalcCommandIds.AlignLeft, T("Linksbündig", "Align Left"), "align-left", HorizontalAlignment.Left);
        Horizontal(CalcCommandIds.AlignCenter, T("Zentriert", "Center"), "align-center", HorizontalAlignment.Center);
        Horizontal(CalcCommandIds.AlignRight, T("Rechtsbündig", "Align Right"), "align-right", HorizontalAlignment.Right);

        commands.Add(new OfficeCommand(CalcCommandIds.WrapText, T("Textumbruch", "Wrap Text"), () => With(session => session.SetWrapText(!session.ActiveStyle.Alignment.WrapText)))
        {
            Icon = "wrap-text", CanExecute = Ready, IsChecked = () => Style()?.Alignment.WrapText == true,
            Description = T("Zeigt langen Text in mehreren Zeilen der Zelle.", "Shows long text on several lines in the cell."), Keywords = IsGerman ? ["umbrechen", "mehrzeilig", "zeilenumbruch"] : ["wrap", "multiline", "line break"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Merge, T("Verbinden und zentrieren", "Merge & Center"), () => With(session => session.Merge(center: true)))
        {
            Icon = "merge-cells", CanExecute = Ready, Keywords = IsGerman ? ["verbinden", "zusammenführen", "zellen verbinden"] : ["merge", "combine", "merge cells"],
            Description = T("Verbindet die markierten Zellen zu einer und zentriert ihren Inhalt.", "Merges the selected cells into one and centers its content."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.MergeCenter, T("Verbinden und zentrieren", "Merge & Center"), () => With(session => session.Merge(center: true)))
        {
            Icon = "merge-cells", CanExecute = Ready, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.MergeAcross, T("Verbinden über", "Merge Across"), () => With(session => session.Merge(across: true)))
        {
            Icon = "merge-cells", CanExecute = Ready, Keywords = IsGerman ? ["zeilenweise verbinden"] : ["merge by row"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.MergeCells, T("Zellen verbinden", "Merge Cells"), () => With(session => session.Merge()))
        {
            Icon = "merge-cells", CanExecute = Ready,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Unmerge, T("Zellverbund aufheben", "Unmerge Cells"), () => With(session => session.Unmerge()))
        {
            Icon = "split-cells", CanExecute = () => Ready() && Editor()!.Session.SelectedRanges.Any(range => Editor()!.Session.ActiveSheet.Merges.Intersecting(range).Any()),
            Keywords = IsGerman ? ["trennen", "teilen"] : ["split", "separate"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.IndentDecrease, T("Einzug verkleinern", "Decrease Indent"), () => With(session => session.ChangeIndent(-1)))
        {
            Icon = "outdent", CanExecute = () => Ready() && Style()?.Alignment.Indent > 0,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.IndentIncrease, T("Einzug vergrößern", "Increase Indent"), () => With(session => session.ChangeIndent(1)))
        {
            Icon = "indent", CanExecute = Ready,
        });

        // ===== Zahl =====
        commands.Add(new OfficeValueCommand(CalcCommandIds.NumberFormat, T("Zahlenformat", "Number Format"), OfficeValueKind.Choice,
            () => Editor() is { } editor ? NumberFormatLabel(editor.Session) : null,
            value =>
            {
                var choice = NumberFormats.FirstOrDefault(format => format.Label == value);
                if (choice.Label is null)
                {
                    return;
                }

                With(session =>
                {
                    if (choice.LocalCode is null)
                    {
                        session.SetNumberFormat("General");
                    }
                    else
                    {
                        session.SetLocalNumberFormat(choice.LocalCode);
                    }
                });
            })
        {
            Icon = "percent", Options = [.. NumberFormats.Select(format => format.Label)], CanExecute = Ready,
            Description = T("Wählt, wie Zahlen in den markierten Zellen erscheinen: Zahl, Währung, Datum, Prozent …", "Chooses how numbers appear in the selected cells: number, currency, date, percentage …"), Keywords = IsGerman ? ["format", "zahl", "datum", "währung"] : ["format", "number", "date", "currency"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Accounting, T("Buchhaltungszahlenformat", "Accounting Number Format"), () => With(session => session.SetLocalNumberFormat(NumberFormats[3].LocalCode!)))
        {
            Icon = "currency", Shortcut = "Ctrl+Shift+4", CanExecute = Ready, Keywords = IsGerman ? ["währung", "euro", "geld"] : ["currency", "euro", "money"],
            Description = T("Zeigt Zahlen als Beträge in Euro.", "Shows numbers as amounts in euros."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Percent, T("Prozentformat", "Percent Style"), () => With(session => session.SetNumberFormat("0%")))
        {
            Icon = "percent", Shortcut = "Ctrl+Shift+5", CanExecute = Ready, Keywords = IsGerman ? ["prozent", "anteil"] : ["percent", "share"],
            Description = T("Zeigt Zahlen als Prozent (0,25 als 25 %).", "Shows numbers as percentages (0.25 as 25%)."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Thousands, T("1.000er-Trennzeichen", "Comma Style"), () => With(session => session.SetNumberFormat("#,##0.00")))
        {
            Icon = "decimals-more", Shortcut = "Ctrl+Shift+1", CanExecute = Ready, Keywords = IsGerman ? ["tausender", "punkt", "zahl"] : ["thousands", "separator", "number"],
            Description = T("Zeigt Zahlen mit Tausenderpunkt und zwei Dezimalstellen.", "Shows numbers with a thousands separator and two decimal places."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DecimalsMore, T("Dezimalstelle hinzufügen", "Increase Decimal"), () => With(session => session.ChangeDecimals(1)))
        {
            Icon = "decimals-more", CanExecute = Ready, Keywords = IsGerman ? ["nachkommastellen", "genauer"] : ["decimal places", "more precise"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DecimalsLess, T("Dezimalstelle löschen", "Decrease Decimal"), () => With(session => session.ChangeDecimals(-1)))
        {
            Icon = "decimals-less", CanExecute = Ready, Keywords = IsGerman ? ["nachkommastellen", "runden"] : ["decimal places", "round"],
        });

        // ===== Zellen formatieren (Strg+1) =====
        commands.Add(new OfficeCommand(CalcCommandIds.FormatCells, T("Zellen formatieren …", "Format Cells …"), () => Editor() is { } editor && editor.Editing.Commit() ? FormatCellsDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "settings", Shortcut = "Ctrl+1", CanExecute = HasEditor,
            Description = T("Zahlenformat, Ausrichtung, Schrift, Rahmen und Ausfüllen der markierten Zellen.", "Number format, alignment, font, border and fill of the selected cells."), Keywords = IsGerman ? ["format", "formatieren", "zahlenformat", "rahmen"] : ["format", "formatting", "number format", "border"],
        });

        // ===== Zellen =====
        commands.Add(new OfficeCommand(CalcCommandIds.Insert, T("Einfügen", "Insert"), () => With(InsertBySelection)) { Icon = "row-insert", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.InsertCells, T("Zellen einfügen …", "Insert Cells …"), () => Editor() is { } editor && editor.Editing.Commit() ? InsertDeleteCellsDialog.ShowAsync(window, editor, insert: true) : Task.CompletedTask)
        {
            Icon = "row-insert", CanExecute = Ready, Keywords = IsGerman ? ["einfügen", "verschieben"] : ["insert", "shift"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.InsertRows, T("Blattzeilen einfügen", "Insert Sheet Rows"), () => With(session => session.InsertRows(session.Selection.FirstRow, session.Selection.RowCount)))
        {
            Icon = "row-insert", CanExecute = Ready, Keywords = IsGerman ? ["zeile einfügen", "neue zeile"] : ["insert row", "new row"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.InsertColumns, T("Blattspalten einfügen", "Insert Sheet Columns"), () => With(session => session.InsertColumns(session.Selection.FirstColumn, session.Selection.ColumnCount)))
        {
            Icon = "column-insert", CanExecute = Ready, Keywords = IsGerman ? ["spalte einfügen", "neue spalte"] : ["insert column", "new column"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.InsertSheet, T("Blatt einfügen", "Insert Sheet"), () => With(session => session.AddSheet(index: session.Workbook.ActiveSheetIndex)))
        {
            Icon = "file-new", Shortcut = "Shift+F11", CanExecute = Ready, Keywords = IsGerman ? ["tabelle", "arbeitsblatt", "neues blatt"] : ["sheet", "worksheet", "new sheet"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Delete, T("Löschen", "Delete"), () => With(DeleteBySelection)) { Icon = "trash", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.DeleteCells, T("Zellen löschen …", "Delete Cells …"), () => Editor() is { } editor && editor.Editing.Commit() ? InsertDeleteCellsDialog.ShowAsync(window, editor, insert: false) : Task.CompletedTask)
        {
            Icon = "trash", CanExecute = Ready,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DeleteRows, T("Blattzeilen löschen", "Delete Sheet Rows"), () => With(session => session.DeleteRows(session.Selection.FirstRow, session.Selection.RowCount)))
        {
            Icon = "trash", CanExecute = Ready, Keywords = IsGerman ? ["zeile löschen", "zeile entfernen"] : ["delete row", "remove row"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DeleteColumns, T("Blattspalten löschen", "Delete Sheet Columns"), () => With(session => session.DeleteColumns(session.Selection.FirstColumn, session.Selection.ColumnCount)))
        {
            Icon = "trash", CanExecute = Ready, Keywords = IsGerman ? ["spalte löschen", "spalte entfernen"] : ["delete column", "remove column"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DeleteSheet, T("Blatt löschen", "Delete Sheet"), () => Editor() is { } editor ? editor.DeleteSheetAsync(editor.Session.Workbook.ActiveSheetIndex) : Task.CompletedTask)
        {
            Icon = "trash", CanExecute = () => Ready() && Editor()!.Session.Workbook.Sheets.Count(sheet => sheet.Visibility == SheetVisibility.Visible) > 1,
            Keywords = IsGerman ? ["tabelle löschen", "arbeitsblatt entfernen"] : ["delete sheet", "remove worksheet"],
        });

        commands.Add(new OfficeCommand(CalcCommandIds.Format, T("Format", "Format"), () => { }) { Icon = "settings", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.RowHeight, T("Zeilenhöhe …", "Row Height …"), () => AskSizeAsync(window, rows: true)) { Icon = "row-insert", CanExecute = Ready, Keywords = IsGerman ? ["höhe"] : ["height"] });
        commands.Add(new OfficeCommand(CalcCommandIds.AutoFitRows, T("Zeilenhöhe automatisch anpassen", "AutoFit Row Height"), () => With(session => session.AutoFitRows(session.Selection.FirstRow, session.Selection.LastRow, Editor()!.Metrics)))
        {
            Icon = "row-insert", CanExecute = Ready, Keywords = IsGerman ? ["optimale höhe"] : ["best fit height"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ColumnWidth, T("Spaltenbreite …", "Column Width …"), () => AskSizeAsync(window, rows: false)) { Icon = "columns", CanExecute = Ready, Keywords = IsGerman ? ["breite"] : ["width"] });
        commands.Add(new OfficeCommand(CalcCommandIds.AutoFitColumns, T("Spaltenbreite automatisch anpassen", "AutoFit Column Width"), () => With(session => session.AutoFitColumns(session.Selection.FirstColumn, session.Selection.LastColumn, Editor()!.Metrics)))
        {
            Icon = "columns", CanExecute = Ready, Keywords = IsGerman ? ["optimale breite", "anpassen"] : ["best fit width", "fit"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.HideRows, T("Zeilen ausblenden", "Hide Rows"), () => With(session => session.HideRows(session.Selection.FirstRow, session.Selection.LastRow)))
        {
            Icon = "eye-off", Shortcut = "Ctrl+9", CanExecute = Ready,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.HideColumns, T("Spalten ausblenden", "Hide Columns"), () => With(session => session.HideColumns(session.Selection.FirstColumn, session.Selection.LastColumn)))
        {
            Icon = "eye-off", Shortcut = "Ctrl+0", CanExecute = Ready,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.UnhideRows, T("Zeilen einblenden", "Unhide Rows"), () => With(session => session.HideRows(Math.Max(0, session.Selection.FirstRow - 1), session.Selection.LastRow + 1, hidden: false)))
        {
            Icon = "eye", CanExecute = Ready,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.UnhideColumns, T("Spalten einblenden", "Unhide Columns"), () => With(session => session.HideColumns(Math.Max(0, session.Selection.FirstColumn - 1), session.Selection.LastColumn + 1, hidden: false)))
        {
            Icon = "eye", CanExecute = Ready,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.RenameSheet, T("Blatt umbenennen", "Rename Sheet"), () => Editor()?.Tabs.RenameActive())
        {
            Icon = "edit", CanExecute = Ready, Keywords = IsGerman ? ["umbenennen", "name"] : ["rename", "name"],
        });

        // ===== Bearbeiten =====
        commands.Add(new OfficeCommand(CalcCommandIds.AutoSum, T("AutoSumme", "AutoSum"), () => Editor()?.AutoSum("SUM"))
        {
            Icon = "sum", Shortcut = "Alt+Shift+D0", CanExecute = Ready,
            Description = T("Summiert die Zahlen über oder links der Zelle – die Formel erscheint zum Bestätigen.", "Adds up the numbers above or left of the cell – the formula appears for you to confirm."), Keywords = IsGerman ? ["summe", "addieren", "summieren"] : ["sum", "add", "total"],
        });
        foreach (var (function, label) in AutoSumFunctions)
        {
            var name = function;
            commands.Add(new OfficeCommand($"{CalcCommandIds.AutoSum}.{function.ToLowerInvariant()}", label, () => Editor()?.AutoSum(name))
            {
                Icon = "sum", CanExecute = Ready, IsSearchable = false,
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.Fill, T("Füllbereich", "Fill"), () => With(session => session.FillDown())) { Icon = "arrow-down", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.FillDown, T("Unten", "Down"), () => With(session => session.FillDown()))
        {
            Icon = "arrow-down", Shortcut = "Ctrl+U", MacShortcut = "Ctrl+D", CanExecute = Ready, Keywords = IsGerman ? ["ausfüllen", "nach unten", "kopieren"] : ["fill", "down", "copy"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.FillRight, T("Rechts", "Right"), () => With(session => session.FillRight()))
        {
            Icon = "arrow-right", Shortcut = "Ctrl+R", CanExecute = Ready, Keywords = IsGerman ? ["ausfüllen", "nach rechts"] : ["fill", "right"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Clear, T("Löschen", "Clear"), () => With(session => session.ClearAll())) { Icon = "broom", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.ClearAll, T("Alle löschen", "Clear All"), () => With(session => session.ClearAll())) { Icon = "broom", CanExecute = Ready, Keywords = IsGerman ? ["leeren", "entfernen"] : ["empty", "remove"] });
        commands.Add(new OfficeCommand(CalcCommandIds.ClearFormats, T("Formate löschen", "Clear Formats"), () => With(session => session.ClearFormats())) { Icon = "clear-format", CanExecute = Ready, Keywords = IsGerman ? ["formatierung entfernen"] : ["remove formatting"] });
        commands.Add(new OfficeCommand(CalcCommandIds.ClearContents, T("Inhalte löschen", "Clear Contents"), () => With(session => session.ClearContents())) { Icon = "trash", CanExecute = Ready, Keywords = IsGerman ? ["leeren", "werte löschen"] : ["empty", "delete values"] });
        commands.Add(new OfficeCommand(CalcCommandIds.ClearComments, T("Notizen löschen", "Clear Notes"), () => With(session => ClearComments(session))) { Icon = "comment", CanExecute = Ready });
        commands.Add(new OfficeCommand(CalcCommandIds.ClearLinks, T("Links entfernen", "Remove Hyperlinks"), () => With(session => session.SetHyperlink(session.Selection, null))) { Icon = "link", CanExecute = Ready });

        commands.Add(new OfficeCommand(CalcCommandIds.SortFilter, T("Sortieren und Filtern", "Sort & Filter"), () => With(session => SortSelection(session, descending: false))) { Icon = "sort", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.SortAscending, T("Von A bis Z sortieren", "Sort A to Z"), () => With(session => SortSelection(session, descending: false)))
        {
            Icon = "sort-asc", CanExecute = Ready, Keywords = IsGerman ? ["aufsteigend", "sortieren"] : ["ascending", "sort"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.SortDescending, T("Von Z bis A sortieren", "Sort Z to A"), () => With(session => SortSelection(session, descending: true)))
        {
            Icon = "sort-desc", CanExecute = Ready, Keywords = IsGerman ? ["absteigend", "sortieren"] : ["descending", "sort"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.SortCustom, T("Benutzerdefiniertes Sortieren …", "Custom Sort …"), () => Editor() is { } editor && editor.Editing.Commit() ? SortDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "sort", CanExecute = Ready, Keywords = IsGerman ? ["sortieren", "mehrere spalten"] : ["sort", "several columns"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Filter, T("Filtern", "Filter"), () => With(session => session.ToggleAutoFilter()))
        {
            Icon = "filter", Shortcut = "Ctrl+Shift+L", CanExecute = Ready, IsChecked = () => Editor()?.Session.ActiveSheet.AutoFilter is not null,
            Description = T("Schaltet die Filterpfeile in den Spaltenköpfen der Liste ein oder aus.", "Turns the filter arrows in the column headers of the list on or off."), Keywords = ["autofilter", "filter"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.FilterClear, T("Filter löschen", "Clear Filter"), () => With(session => session.ClearFilters()))
        {
            Icon = "x", CanExecute = () => Ready() && Editor()!.Session.ActiveSheet.AutoFilter is { Columns.Count: > 0 },
        });

        commands.Add(new OfficeCommand(CalcCommandIds.FindSelect, T("Suchen und Auswählen", "Find & Select"), () => Editor()?.FindBar.Open(replace: false)) { Icon = "search", IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.Find, T("Suchen", "Find"), () => Editor()?.OpenFind(replace: false))
        {
            Icon = "search", Shortcut = "Ctrl+F", CanExecute = HasEditor, Keywords = IsGerman ? ["finden", "suche"] : ["find", "search"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Replace, T("Ersetzen", "Replace"), () => Editor()?.OpenFind(replace: true))
        {
            Icon = "replace", Shortcut = "Ctrl+H", MacShortcut = "Ctrl+Alt+F", CanExecute = HasEditor, Keywords = IsGerman ? ["austauschen"] : ["exchange", "swap"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.GoTo, T("Gehe zu …", "Go To …"), () => Editor()?.FocusNameBox())
        {
            Icon = "arrow-right", Shortcut = "F5", CanExecute = HasEditor, Keywords = IsGerman ? ["springen", "zelle", "namenfeld"] : ["jump", "cell", "name box"],
            Description = T("Springt zu einer Zelle, einem Bereich oder einem Namen (über das Namenfeld).", "Goes to a cell, a range or a name (through the Name Box)."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.SelectAll, T("Alles markieren", "Select All"), () => With(session => session.SelectAll()))
        {
            Icon = "grid", Shortcut = "Ctrl+A", YieldsToTextField = true, CanExecute = HasEditor,
        });

        // ===== Ansicht =====
        commands.Add(new OfficeCommand(CalcCommandIds.Freeze, T("Fenster fixieren", "Freeze Panes"), () => With(session => session.FreezePanes(FreezeTarget(session))))
        {
            Icon = "freeze", CanExecute = Ready, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.FreezePanes, T("Fenster fixieren", "Freeze Panes"), () => With(session => session.FreezePanes(FreezeTarget(session))))
        {
            Icon = "freeze", CanExecute = Ready, Keywords = IsGerman ? ["fixieren", "einfrieren", "kopfzeile festhalten"] : ["freeze", "lock", "keep header"],
            Description = T("Hält die Zeilen über und die Spalten links der markierten Zelle beim Scrollen fest.", "Keeps the rows above and the columns left of the selected cell in place while you scroll."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.FreezeTopRow, T("Oberste Zeile fixieren", "Freeze Top Row"), () => With(session => session.FreezePanes(new CellAddress(1, 0))))
        {
            Icon = "freeze", CanExecute = Ready, Keywords = IsGerman ? ["überschrift fixieren", "erste zeile"] : ["freeze heading", "first row"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.FreezeFirstColumn, T("Erste Spalte fixieren", "Freeze First Column"), () => With(session => session.FreezePanes(new CellAddress(0, 1))))
        {
            Icon = "freeze", CanExecute = Ready,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Unfreeze, T("Fixierung aufheben", "Unfreeze Panes"), () => With(session => session.Unfreeze()))
        {
            Icon = "x", CanExecute = () => Ready() && Editor()!.Session.ActiveSheet.View.IsFrozen,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ShowGridLines, T("Gitternetzlinien", "Gridlines"), () => Editor()?.SetView(view => view with { ShowGridLines = !view.ShowGridLines }))
        {
            Icon = "grid", CanExecute = HasEditor, IsChecked = () => Editor()?.Session.ActiveSheet.View.ShowGridLines == true, Keywords = IsGerman ? ["gitter", "linien"] : ["grid", "lines"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ShowHeadings, T("Überschriften", "Headings"), () => Editor()?.SetView(view => view with { ShowHeaders = !view.ShowHeaders }))
        {
            Icon = "header", CanExecute = HasEditor, IsChecked = () => Editor()?.Session.ActiveSheet.View.ShowHeaders == true, Keywords = IsGerman ? ["spaltenköpfe", "zeilennummern"] : ["column headers", "row numbers"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ShowFormulaBar, T("Bearbeitungsleiste", "Formula Bar"), () => Editor()?.ToggleFormulaBar())
        {
            Icon = "text-box", CanExecute = HasEditor, IsChecked = () => Editor()?.FormulaBar.IsVisible == true, Keywords = IsGerman ? ["formelleiste"] : ["formula bar", "edit bar"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ZoomDialog, T("Zoom", "Zoom"), () => Editor() is { } editor ? ZoomDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "zoom-in", CanExecute = HasEditor, Keywords = IsGerman ? ["vergrößern", "verkleinern", "prozent"] : ["zoom in", "zoom out", "percent"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ZoomSelection, T("Auswahl vergrößern", "Zoom to Selection"), () => Editor()?.ZoomToSelection())
        {
            Icon = "zoom-in", CanExecute = HasEditor, Keywords = IsGerman ? ["zoom auf auswahl"] : ["zoom to selection"],
        });

        // ===== Blätter =====
        commands.Add(new OfficeCommand(CalcCommandIds.NextSheet, T("Nächstes Blatt", "Next Sheet"), () => With(session => session.ActivateSheet(NextVisible(session, 1))))
        {
            Icon = "chevron-right", Shortcut = "Ctrl+PageDown", MacShortcut = "Ctrl+Alt+Right", CanExecute = Ready,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.PreviousSheet, T("Vorheriges Blatt", "Previous Sheet"), () => With(session => session.ActivateSheet(NextVisible(session, -1))))
        {
            Icon = "chevron-left", Shortcut = "Ctrl+PageUp", MacShortcut = "Ctrl+Alt+Left", CanExecute = Ready,
        });

        CalcDataCommands.Add(window);
    }

    /// <summary>The label of the active cell's format in Start › Zahl's list (Benutzerdefiniert when it is none of them).</summary>
    internal static string NumberFormatLabel(EditingSession session)
    {
        var code = session.ActiveStyle.NumberFormat;
        if (NumberFormat.Parse(code).IsGeneral)
        {
            return T("Standard", "General");
        }

        foreach (var (label, local) in NumberFormats)
        {
            if (local is not null && string.Equals(FormatCodes.ToCanonical(local, session.Locale), code, StringComparison.Ordinal))
            {
                return label;
            }
        }

        var format = NumberFormat.Parse(code);
        return format.IsDateTime ? T("Datum, kurz", "Short Date") : format.IsPercent ? T("Prozent", "Percentage") : format.IsText ? T("Text", "Text") : T("Benutzerdefiniert", "Custom");
    }

    /// <summary>Einfügen (the button): whole rows/columns when they are selected, else cells shifted down.</summary>
    private static void InsertBySelection(EditingSession session)
    {
        var range = session.Selection;
        if (range.IsWholeRows)
        {
            session.InsertRows(range.FirstRow, range.RowCount);
        }
        else if (range.IsWholeColumns)
        {
            session.InsertColumns(range.FirstColumn, range.ColumnCount);
        }
        else
        {
            session.InsertCells(range, CellShift.Down);
        }
    }

    private static void DeleteBySelection(EditingSession session)
    {
        var range = session.Selection;
        if (range.IsWholeRows)
        {
            session.DeleteRows(range.FirstRow, range.RowCount);
        }
        else if (range.IsWholeColumns)
        {
            session.DeleteColumns(range.FirstColumn, range.ColumnCount);
        }
        else
        {
            session.DeleteCells(range, CellShift.Up);
        }
    }

    private static void ClearComments(EditingSession session)
    {
        foreach (var cell in session.ActiveSheet.Comments.Keys.Where(cell => session.SelectedRanges.Any(range => range.Contains(cell))).ToList())
        {
            session.SetComment(cell, null);
        }
    }

    /// <summary>A–Z / Z–A: the current region (or the selection) by the active cell's column; a first row of texts over numbers is the header.</summary>
    internal static void SortSelection(EditingSession session, bool descending)
    {
        var range = session.Selection.IsSingleCell ? Navigation.CurrentRegion(session.ActiveSheet, session.ActiveCell) : session.Selection;
        var hasHeader = SortDialog.LooksLikeHeader(session.ActiveSheet, range);
        session.Sort(range, [new SortKey(session.ActiveCell.Column - range.FirstColumn, descending)], new SortOptions(hasHeader));
    }

    /// <summary>Fenster fixieren: at the active cell (A1 would freeze nothing: the middle of the view then, like Excel).</summary>
    private static CellAddress FreezeTarget(EditingSession session)
    {
        var cell = session.ActiveCell;
        var view = session.ActiveSheet.View;
        if (view.IsFrozen)
        {
            return default;
        }

        return cell == view.TopLeft ? new CellAddress(view.TopLeft.Row + 1, view.TopLeft.Column) : cell;
    }

    private static int NextVisible(EditingSession session, int step)
    {
        var sheets = session.Workbook.Sheets;
        var index = session.Workbook.ActiveSheetIndex;
        for (var count = 0; count < sheets.Count; count++)
        {
            index = (index + step + sheets.Count) % sheets.Count;
            if (sheets[index].Visibility == SheetVisibility.Visible)
            {
                return index;
            }
        }

        return session.Workbook.ActiveSheetIndex;
    }

    /// <summary>Zeilenhöhe / Spaltenbreite: asks for the value (pt or characters, German decimals).</summary>
    private static async Task AskSizeAsync(OfficeWindow window, bool rows)
    {
        if (window.Editor is not CalcEditor editor || !editor.Editing.Commit())
        {
            return;
        }

        var session = editor.Session;
        var sheet = session.ActiveSheet;
        var range = session.Selection;
        var current = rows ? sheet.Rows[range.FirstRow].Size ?? sheet.Rows.DefaultSize : sheet.Columns[range.FirstColumn].Size ?? sheet.Columns.DefaultSize;
        string? error = null;
        while (true)
        {
            var answer = await TextInputDialog.AskAsync(window, rows ? T("Zeilenhöhe", "Row Height") : T("Spaltenbreite", "Column Width"), rows ? T("Zeilenhöhe (Punkt)", "Row height (points)") : T("Spaltenbreite (Zeichen)", "Column width (characters)"), current.ToString("0.##", German), error: error);
            if (answer is null)
            {
                return;
            }

            if (double.TryParse(answer.Replace('.', ','), NumberStyles.Float, German, out var value) && value >= 0 && value <= (rows ? 409 : 255))
            {
                await editor.RunAsync(rows ? T("Zeilenhöhe", "Row Height") : T("Spaltenbreite", "Column Width"), () =>
                {
                    if (rows)
                    {
                        session.SetRowHeight(range.FirstRow, range.LastRow, value);
                    }
                    else
                    {
                        session.SetColumnWidth(range.FirstColumn, range.LastColumn, value);
                    }
                });
                return;
            }

            error = rows ? T("Geben Sie eine Zahl zwischen 0 und 409 ein.", "Enter a number between 0 and 409.") : T("Geben Sie eine Zahl zwischen 0 und 255 ein.", "Enter a number between 0 and 255.");
        }
    }
}
