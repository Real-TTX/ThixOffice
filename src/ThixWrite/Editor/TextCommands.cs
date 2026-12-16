using System.Globalization;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;
using ThixWrite.Dialogs;

namespace ThixWrite.Editor;

/// <summary>
/// The dialogs Schriftart … (Strg+D) and Absatz … (the launchers of their ribbon groups), Format übertragen, Einfügen › Symbol
/// (the frequent symbols and "Weitere Symbole …").
/// </summary>
public static class TextCommands
{
    /// <summary>The symbols of Einfügen › Symbol's menu (Word's most used).</summary>
    public static IReadOnlyList<string> FrequentSymbols { get; } =
        ["€", "£", "¥", "©", "®", "™", "±", "≠", "≤", "≥", "÷", "×", "∞", "µ", "α", "β", "π", "Ω", "°", "§", "¶", "•", "–", "—", "…", "„", "“", "‚", "‘", "→", "←", "✓"];

    public static void Add(OfficeWindow window)
    {
        WriteEditor? Editor() => window.Editor as WriteEditor;
        bool HasEditor() => Editor() is not null;

        var commands = window.Commands;
        commands.Add(new OfficeCommand(WriteCommandIds.FontDialog, T("Schriftart …", "Font …"), () => Editor() is { } editor ? FontDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "type", Shortcut = "Ctrl+D", CanExecute = HasEditor,
            Description = T("Schriftart, Schriftschnitt, Größe, Unterstreichung und Effekte in einem Dialog.", "Font, font style, size, underline and effects in one dialog."), Keywords = IsGerman ? ["schrift", "font", "effekte", "dialog"] : ["font", "typeface", "effects", "dialog"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.ParagraphDialog, T("Absatz …", "Paragraph …"), () => Editor() is { } editor ? ParagraphDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "align-left", CanExecute = HasEditor,
            Description = T("Einzüge, Abstände, Zeilenabstand, Umbruch und Tabstopps der Absätze.", "Indents, spacing, line spacing, breaks and tab stops of the paragraphs."), Keywords = IsGerman ? ["absatz", "einzug", "abstand", "zeilenabstand", "tabstopp", "tabulator"] : ["paragraph", "indent", "spacing", "line spacing", "tab stop", "tabs"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.TabsDialog, T("Tabstopps …", "Tabs …"), () => Editor() is { } editor ? ParagraphDialog.ShowAsync(window, editor, ParagraphDialog.TabsTab) : Task.CompletedTask)
        {
            Icon = "indent", CanExecute = HasEditor,
            Description = T("Legt die Tabstopps der Absätze fest: Position, Ausrichtung, Füllzeichen.", "Sets the tab stops of the paragraphs: position, alignment, leader."), Keywords = IsGerman ? ["tabstopp", "tabulator", "tab"] : ["tab stop", "tabs", "tab"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.FormatPainter, T("Format übertragen", "Format Painter"), () => Editor()?.ToggleFormatPainter())
        {
            Icon = "format-painter", Shortcut = "Ctrl+Shift+C", CanExecute = HasEditor, IsChecked = () => Editor()?.IsPainting == true,
            Description = T("Übernimmt das Format der Markierung; die nächste Markierung bekommt es.", "Picks up the formatting of the selection; the next selection gets it."), Keywords = IsGerman ? ["pinsel", "format kopieren", "übertragen"] : ["brush", "copy formatting", "painter"],
        });

        commands.Add(new OfficeCommand(WriteCommandIds.Ruler, T("Lineal", "Ruler"), () =>
        {
            if (Editor() is { } editor)
            {
                editor.ShowRuler = !editor.ShowRuler;
            }
        })
        {
            Icon = "ruler", CanExecute = HasEditor, IsChecked = () => Editor()?.ShowRuler == true,
            Description = T("Zeigt das Lineal mit Seitenrändern, Einzügen und Tabstopps; ziehen ändert sie.", "Shows the ruler with margins, indents and tab stops; dragging changes them."), Keywords = IsGerman ? ["lineal", "einzug", "tabstopp", "ränder"] : ["ruler", "indent", "tab stop", "margins"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.Symbol, "Symbol", () => Editor() is { } editor ? SymbolDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "symbol", CanExecute = HasEditor,
            Description = T("Fügt ein Zeichen ein, das die Tastatur nicht hat (€, ©, →, Ω …).", "Inserts a character the keyboard does not have (€, ©, →, Ω …)."), Keywords = IsGerman ? ["symbol", "sonderzeichen", "zeichen", "euro", "copyright"] : ["symbol", "special character", "character", "euro", "copyright"],
        });
        commands.Add(new OfficeCommand(WriteCommandIds.SymbolMore, T("Weitere Symbole …", "More Symbols …"), () => Editor() is { } editor ? SymbolDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "symbol", CanExecute = HasEditor, IsSearchable = false,
        });
        foreach (var symbol in FrequentSymbols)
        {
            commands.Add(new OfficeCommand(SymbolId(symbol), symbol, () => Editor()?.Session.InsertText(symbol))
            {
                CanExecute = HasEditor, IsSearchable = false,
            });
        }
    }

    /// <summary>The id of a symbol of the menu: write.symbol.u20ac.</summary>
    public static string SymbolId(string symbol) => $"{WriteCommandIds.Symbol}.u{char.ConvertToUtf32(symbol, 0).ToString("x4", CultureInfo.InvariantCulture)}";
}
