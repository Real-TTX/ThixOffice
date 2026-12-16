using ThixCalc.Core.Editing;
using ThixCalc.Core.Functions;
using ThixCalc.Core.Model;
using ThixCalc.Dialogs;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;

namespace ThixCalc.Editor;

/// <summary>
/// ThixCalc's commands of the tabs Einfügen, Formeln, Daten and Überprüfen. Shortcuts: Umschalt+F3 Funktion einfügen, Strg+F3
/// Namens-Manager, F9 Neu berechnen, Umschalt+F9 Blatt berechnen, Strg+K Link, Umschalt+F2 Notiz, Alt+Umschalt+Rechts / Links
/// Gruppieren / Gruppierung aufheben.
/// </summary>
public static class CalcDataCommands
{
    public static void Add(OfficeWindow window)
    {
        CalcEditor? Editor() => window.Editor as CalcEditor;
        bool Ready() => Editor() is { Editing.IsEditing: false };
        bool HasEditor() => Editor() is not null;
        void With(Action<EditingSession> action)
        {
            if (Editor() is { } editor && editor.Editing.Commit())
            {
                action(editor.Session);
            }
        }

        Task Dialog(Func<CalcEditor, Task> show) => Editor() is { } editor && editor.Editing.Commit() ? show(editor) : Task.CompletedTask;

        var commands = window.Commands;

        // ===== Einfügen =====
        commands.Add(new OfficeCommand(CalcCommandIds.Hyperlink, T("Link", "Link"), () => Dialog(editor => HyperlinkDialog.ShowAsync(window, editor)))
        {
            Icon = "link", Shortcut = "Ctrl+K", CanExecute = Ready,
            Description = T("Verknüpft die Zelle mit einer Webseite, einer E-Mail-Adresse oder einer Stelle der Mappe.", "Links the cell to a web page, an email address or a place in the workbook."), Keywords = IsGerman ? ["hyperlink", "verknüpfung", "url"] : ["hyperlink", "link", "url"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Comment, T("Notiz", "Note"), () => Dialog(editor => CommentDialog.ShowAsync(window, editor)))
        {
            Icon = "comment", Shortcut = "Shift+F2", CanExecute = Ready,
            Description = T("Schreibt eine Notiz an die Zelle (ein rotes Dreieck zeigt sie).", "Adds a note to the cell (a red triangle shows it)."), Keywords = IsGerman ? ["kommentar", "anmerkung"] : ["comment", "annotation"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.NewComment, T("Neue Notiz", "New Note"), () => Dialog(editor => CommentDialog.ShowAsync(window, editor)))
        {
            Icon = "comment", CanExecute = Ready, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DeleteCommentReview, T("Notiz löschen", "Delete Note"), () => With(session => session.SetComment(session.ActiveCell, null)))
        {
            Icon = "trash", CanExecute = () => Ready() && Editor()!.Session.ActiveSheet.Comments.ContainsKey(Editor()!.Session.ActiveCell),
            Keywords = IsGerman ? ["kommentar entfernen"] : ["remove comment"],
        });

        // ===== Formeln =====
        commands.Add(new OfficeCommand(CalcCommandIds.InsertFunction, T("Funktion einfügen", "Insert Function"), () => Editor()?.InsertFunctionAsync() ?? Task.CompletedTask)
        {
            Icon = "sum", Shortcut = "Shift+F3", CanExecute = HasEditor,
            Description = T("Sucht eine Funktion nach Name oder Beschreibung und zeigt ihre Argumente.", "Finds a function by name or description and shows its arguments."), Keywords = IsGerman ? ["funktion", "formel", "assistent", "fx"] : ["function", "formula", "wizard", "fx"],
        });
        foreach (var (category, name) in FunctionHelp.Categories)
        {
            var id = CategoryId(category);
            commands.Add(new OfficeCommand(id, name, () => Editor()?.InsertFunctionAsync() ?? Task.CompletedTask) { Icon = IconOf(category), CanExecute = HasEditor, IsSearchable = false });
            commands.Add(new OfficeCommand(id + ".insert", T("Funktion einfügen …", "Insert Function …"), () => Editor()?.InsertFunctionAsync() ?? Task.CompletedTask)
            {
                Icon = "sum", CanExecute = HasEditor, IsSearchable = false,
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.MoreFunctions, T("Weitere Funktionen", "More Functions"), () => Editor()?.InsertFunctionAsync() ?? Task.CompletedTask)
        {
            Icon = "more-horizontal", CanExecute = HasEditor, IsSearchable = false,
        });

        // Every function is a command: the library's menus list them and "Was möchten Sie tun?" finds them by German or English
        // name ("SVERWEIS", "vlookup") – after the ordinary commands that match as well. Each opens Funktionsargumente.
        foreach (var info in FunctionHelp.All(Core.Globalization.CalcLocale.German))
        {
            var function = info;
            commands.Add(new OfficeCommand(FunctionId(info.Canonical), info.Name, () => Editor()?.InsertFunctionByNameAsync(function.Name) ?? Task.CompletedTask)
            {
                Icon = "sum", CanExecute = HasEditor, Description = info.Description, SearchPenalty = 3,
                Keywords = [info.Canonical, T("funktion", "function"), FunctionHelp.CategoryName(info.Category)],
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.NameManager, T("Namens-Manager", "Name Manager"), () => Dialog(editor => NameManagerDialog.ShowAsync(window, editor)))
        {
            Icon = "tag", Shortcut = "Ctrl+F3", CanExecute = Ready,
            Description = T("Definiert, bearbeitet und löscht Namen für Zellen, Bereiche und Formeln.", "Defines, edits and deletes names for cells, ranges and formulas."), Keywords = IsGerman ? ["namen", "bereichsnamen"] : ["names", "range names"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DefineName, T("Namen definieren", "Define Name"), () => Dialog(editor => NameManagerDialog.DefineAsync(window, editor)))
        {
            Icon = "tag", CanExecute = Ready, Keywords = IsGerman ? ["name", "bereich benennen"] : ["name", "name a range"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ShowFormulas, T("Formeln anzeigen", "Show Formulas"), () => Editor()?.SetView(view => view with { ShowFormulas = !view.ShowFormulas }))
        {
            Icon = "code", CanExecute = Ready, IsChecked = () => Editor()?.Session.ActiveSheet.View.ShowFormulas == true,
            Description = T("Zeigt in jeder Zelle die Formel statt ihres Ergebnisses.", "Shows the formula in each cell instead of its result."), Keywords = IsGerman ? ["formeln", "formelansicht"] : ["formulas", "formula view"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.CalculateNow, T("Neu berechnen", "Calculate Now"), () => With(session => session.Recalculate(force: true)))
        {
            Icon = "refresh", Shortcut = "F9", CanExecute = Ready, Keywords = IsGerman ? ["berechnen", "aktualisieren"] : ["calculate", "recalculate", "refresh"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.CalculateSheet, T("Blatt berechnen", "Calculate Sheet"), () => With(session => session.Recalculate(force: true)))
        {
            Icon = "refresh", Shortcut = "Shift+F9", CanExecute = Ready,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.CalculationOptions, T("Berechnungsoptionen", "Calculation Options"), () => { }) { Icon = "settings", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.CalculationAutomatic, T("Automatisch", "Automatic"), () => With(session => session.SetCalculation(manual: false)))
        {
            Icon = "check", CanExecute = Ready, IsChecked = () => Editor()?.Session.Workbook.CalculationSettings.Manual == false, Keywords = IsGerman ? ["automatisch berechnen"] : ["calculate automatically"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.CalculationManual, T("Manuell", "Manual"), () => With(session => session.SetCalculation(manual: true)))
        {
            Icon = "pause", CanExecute = Ready, IsChecked = () => Editor()?.Session.Workbook.CalculationSettings.Manual == true, Keywords = IsGerman ? ["manuell berechnen"] : ["calculate manually"],
        });

        // ===== Daten =====
        commands.Add(new OfficeCommand(CalcCommandIds.DataSortAscending, T("Aufsteigend sortieren", "Sort Ascending"), () => With(session => CalcCommands.SortSelection(session, descending: false)))
        {
            Icon = "sort-asc", CanExecute = Ready, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DataSortDescending, T("Absteigend sortieren", "Sort Descending"), () => With(session => CalcCommands.SortSelection(session, descending: true)))
        {
            Icon = "sort-desc", CanExecute = Ready, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DataSort, T("Sortieren", "Sort"), () => Dialog(editor => SortDialog.ShowAsync(window, editor)))
        {
            Icon = "sort", CanExecute = Ready, Keywords = IsGerman ? ["sortieren", "ordnen", "reihenfolge"] : ["sort", "order", "sequence"],
            Description = T("Sortiert die Liste nach einer oder mehreren Spalten.", "Sorts the list by one or more columns."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DataFilter, T("Filtern", "Filter"), () => With(session => session.ToggleAutoFilter()))
        {
            Icon = "filter", CanExecute = Ready, IsChecked = () => Editor()?.Session.ActiveSheet.AutoFilter is not null, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.DataFilterClear, T("Löschen", "Clear"), () => With(session => session.ClearFilters()))
        {
            Icon = "x", CanExecute = () => Ready() && Editor()!.Session.ActiveSheet.AutoFilter is { Columns.Count: > 0 }, IsSearchable = false,
        });
        commands.Add(new OfficeCommand(CalcCommandIds.TextToColumns, T("Text in Spalten", "Text to Columns"), () => Dialog(editor => TextToColumnsDialog.ShowAsync(window, editor)))
        {
            Icon = "columns", CanExecute = Ready, Keywords = IsGerman ? ["trennen", "aufteilen", "spalten"] : ["split", "divide", "columns"],
            Description = T("Teilt den Text einer Spalte an Trennzeichen auf mehrere Spalten auf.", "Splits the text of a column at delimiters into several columns."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.RemoveDuplicates, T("Duplikate entfernen", "Remove Duplicates"), () => Dialog(editor => RemoveDuplicatesDialog.ShowAsync(window, editor)))
        {
            Icon = "list-checks", CanExecute = Ready, Keywords = IsGerman ? ["doppelte", "duplikate", "eindeutig"] : ["duplicate", "duplicates", "unique"],
            Description = T("Entfernt Zeilen, deren Werte in den gewählten Spalten schon weiter oben stehen.", "Removes rows whose values in the chosen columns already appear further up."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Validation, T("Datenüberprüfung", "Data Validation"), () => Dialog(editor => ValidationDialog.ShowAsync(window, editor)))
        {
            Icon = "check-square", CanExecute = Ready, Keywords = IsGerman ? ["gültigkeit", "dropdown", "liste", "eingabe prüfen"] : ["validity", "dropdown", "list", "check input"],
            Description = T("Legt fest, welche Werte in die Zellen eingegeben werden dürfen (z. B. eine Auswahlliste).", "Sets which values may be entered into the cells (for example a drop-down list)."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Group, T("Gruppieren", "Group"), () => With(Group))
        {
            Icon = "layers", Shortcut = "Alt+Shift+Right", MacShortcut = "Ctrl+Shift+K", CanExecute = Ready, Keywords = IsGerman ? ["gliederung", "gruppe"] : ["outline", "group"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.Ungroup, T("Gruppierung aufheben", "Ungroup"), () => With(session => Group(session, group: false)))
        {
            Icon = "layers", Shortcut = "Alt+Shift+Left", MacShortcut = "Ctrl+Shift+J", CanExecute = Ready,
        });
    }

    /// <summary>Gruppieren: whole columns group columns, everything else the rows of the selection.</summary>
    private static void Group(EditingSession session) => Group(session, group: true);

    private static void Group(EditingSession session, bool group)
    {
        var range = session.Selection;
        if (range.IsWholeColumns && !range.IsWholeRows)
        {
            session.Group(rows: false, range.FirstColumn, range.LastColumn, group);
        }
        else
        {
            session.Group(rows: true, range.FirstRow, range.LastRow, group);
        }
    }

    /// <summary>The command of a function in a library menu.</summary>
    public static string FunctionId(string canonical) => $"calc.function.{canonical}";

    /// <summary>The command (and menu) of a category of the function library.</summary>
    public static string CategoryId(FunctionCategory category) => $"{CalcCommandIds.FunctionLibrary}.{category.ToString().ToLowerInvariant()}";

    /// <summary>The library's menus: per category EVERY function of it, by name (like Excel's).</summary>
    public static IReadOnlyList<(FunctionCategory Category, IReadOnlyList<FunctionInfo> Functions)> MenuFunctionsOf(Core.Globalization.CalcLocale locale)
    {
        var all = FunctionHelp.All(locale);
        return FunctionHelp.Categories
            .Select(entry => (entry.Category, (IReadOnlyList<FunctionInfo>)all.Where(info => info.Category == entry.Category).ToList()))
            .ToList();
    }

    private static string IconOf(FunctionCategory category) => category switch
    {
        FunctionCategory.Financial => "currency",
        FunctionCategory.DateTime => "calendar",
        FunctionCategory.Math => "calculator",
        FunctionCategory.Statistical => "chart-bar",
        FunctionCategory.Lookup => "search",
        FunctionCategory.Database => "database",
        FunctionCategory.Text => "type",
        FunctionCategory.Logical => "check-circle",
        FunctionCategory.Information => "info",
        _ => "wrench",
    };
}
