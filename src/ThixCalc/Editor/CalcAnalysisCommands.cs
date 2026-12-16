using ThixCalc.Core.Editing;
using ThixCalc.Dialogs;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;

namespace ThixCalc.Editor;

/// <summary>
/// Daten › Gliederung (Teilergebnis, Detail anzeigen/ausblenden) and Prognose (Was-wäre-wenn › Zielwertsuche), Formeln ›
/// Formelüberwachung (Spur zum Vorgänger/Nachfolger, Pfeile entfernen, Fehlerüberprüfung, Formel auswerten) and Definierte Namen
/// (In Formel verwenden F3, Aus Auswahl erstellen Strg+Umschalt+F3), Start › Suchen und Auswählen › Inhalte auswählen and Nur
/// sichtbare Zellen (Alt+;), Überprüfen › Blatt schützen / Arbeitsmappe schützen, Format › Zelle sperren.
/// </summary>
public static class CalcAnalysisCommands
{
    public static void Add(OfficeWindow window)
    {
        CalcEditor? Editor() => window.Editor as CalcEditor;
        bool Ready() => Editor() is { Editing.IsEditing: false };
        bool HasEditor() => Editor() is not null;
        Task Run(string label, Action<EditingSession> action) =>
            Editor() is { } editor && editor.Editing.Commit() ? editor.RunAsync(label, () => action(editor.Session)) : Task.CompletedTask;
        Task Dialog(Func<CalcEditor, Task> show) => Editor() is { } editor && editor.Editing.Commit() ? show(editor) : Task.CompletedTask;

        var commands = window.Commands;
        commands.Add(new OfficeCommand(CalcCommandIds.Subtotals, T("Teilergebnis", "Subtotal"), () => Dialog(editor => SubtotalDialog.ShowAsync(window, editor)))
        {
            Icon = "sum", CanExecute = Ready, Keywords = IsGerman ? ["teilergebnisse", "zwischensumme", "gruppen summieren"] : ["subtotals", "intermediate sum", "sum groups"],
            Description = T("Fügt unter jeder Gruppe gleicher Werte eine Zeile mit TEILERGEBNIS ein und gliedert die Liste.", "Inserts a row with SUBTOTAL below each group of equal values and outlines the list."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ShowDetail, T("Detail anzeigen", "Show Detail"), () => Run(T("Detail einblenden", "Show Detail"), session => session.ShowDetail(true, session.ActiveCell.Row, show: true)))
        {
            Icon = "plus", CanExecute = Ready, Keywords = IsGerman ? ["gruppe aufklappen", "einblenden"] : ["expand group", "show"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.HideDetail, T("Detail ausblenden", "Hide Detail"), () => Run(T("Detail ausblenden", "Hide Detail"), session => session.ShowDetail(true, session.ActiveCell.Row, show: false)))
        {
            Icon = "minus", CanExecute = Ready, Keywords = IsGerman ? ["gruppe zuklappen", "ausblenden"] : ["collapse group", "hide"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.WhatIf, T("Was-wäre-wenn-Analyse", "What-If Analysis"), () => { }) { Icon = "help-circle", CanExecute = Ready, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.GoalSeek, T("Zielwertsuche", "Goal Seek"), () => Dialog(editor => GoalSeekDialog.ShowAsync(window, editor)))
        {
            Icon = "help-circle", CanExecute = Ready, Keywords = IsGerman ? ["was wäre wenn", "zielwert", "rückwärts rechnen"] : ["what if", "target value", "work backwards"],
            Description = T("Ändert eine Zelle so lange, bis eine Formel den gewünschten Wert ergibt.", "Changes a cell until a formula gives the value you want."),
        });

        // ===== Formelüberwachung =====
        commands.Add(new OfficeCommand(CalcCommandIds.TracePrecedents, T("Spur zum Vorgänger", "Trace Precedents"), () => Run(T("Spur zum Vorgänger", "Trace Precedents"), session => session.TracePrecedents()).ContinueWith(_ => Editor()?.Surface.InvalidateVisual(), TaskScheduler.FromCurrentSynchronizationContext()))
        {
            Icon = "arrow-right", CanExecute = Ready, Keywords = IsGerman ? ["vorgänger", "bezüge anzeigen", "formel herkunft"] : ["precedents", "show references", "formula source"],
            Description = T("Zeigt Pfeile von den Zellen, auf die sich die Formel der aktiven Zelle bezieht.", "Shows arrows from the cells the formula of the active cell refers to."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.TraceDependents, T("Spur zum Nachfolger", "Trace Dependents"), () => Run(T("Spur zum Nachfolger", "Trace Dependents"), session => session.TraceDependents()).ContinueWith(_ => Editor()?.Surface.InvalidateVisual(), TaskScheduler.FromCurrentSynchronizationContext()))
        {
            Icon = "arrow-down-right", CanExecute = Ready, Keywords = IsGerman ? ["nachfolger", "abhängige formeln"] : ["dependents", "dependent formulas"],
            Description = T("Zeigt Pfeile zu den Formeln, die sich auf die aktive Zelle beziehen.", "Shows arrows to the formulas that refer to the active cell."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.RemoveArrows, T("Pfeile entfernen", "Remove Arrows"), () =>
        {
            Editor()?.Session.RemoveArrows();
            Editor()?.Surface.InvalidateVisual();
        })
        {
            Icon = "x", CanExecute = () => Editor()?.Session.TraceArrows.Count > 0, Keywords = IsGerman ? ["spurpfeile entfernen"] : ["remove tracer arrows"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ErrorChecking, T("Fehlerüberprüfung", "Error Checking"), async () =>
        {
            if (Editor() is not { } editor || !editor.Editing.Commit())
            {
                return;
            }

            if (editor.Session.NextError() is not { } cell)
            {
                await QuestionDialog.ShowMessageAsync(window, T("Fehlerüberprüfung", "Error Checking"), T("Die Fehlerüberprüfung für das gesamte Blatt ist abgeschlossen. Es wurden keine Fehler gefunden.", "The error check is complete for the entire sheet. No errors were found."));
                return;
            }

            editor.ScrollIntoView(cell);
            var value = editor.Session.ActiveSheet.GetValue(cell);
            var formula = editor.Session.FormulaBarText;
            await QuestionDialog.ShowMessageAsync(window, T("Fehlerüberprüfung", "Error Checking"), F("Fehler in Zelle {0}", "Error in cell {0}", cell) + $"{Environment.NewLine}{formula}{Environment.NewLine}{Environment.NewLine}{EditingSession.ExplainError(value.Error)}");
        })
        {
            Icon = "alert", CanExecute = Ready, Keywords = IsGerman ? ["fehler suchen", "formelfehler"] : ["find errors", "formula errors"],
            Description = T("Springt zur nächsten Zelle mit einem Fehler und erklärt ihn.", "Goes to the next cell with an error and explains it."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.EvaluateFormula, T("Formel auswerten", "Evaluate Formula"), () => Dialog(editor => EvaluateFormulaDialog.ShowAsync(window, editor)))
        {
            Icon = "code", CanExecute = () => Ready() && Editor()!.Session.ActiveSheet.GetFormula(Editor()!.Session.ActiveCell.Row, Editor()!.Session.ActiveCell.Column) is not null,
            Keywords = IsGerman ? ["formelauswertung", "schrittweise berechnen"] : ["formula evaluation", "calculate step by step"],
            Description = T("Zeigt die Formel der aktiven Zelle Schritt für Schritt bis zum Ergebnis.", "Shows the formula of the active cell step by step up to the result."),
        });

        // ===== Definierte Namen =====
        commands.Add(new OfficeCommand(CalcCommandIds.UseInFormula, T("In Formel verwenden", "Use in Formula"), () => Editor() is { } editor ? PasteNameDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "tag", Shortcut = "F3", CanExecute = () => HasEditor() && Editor()!.Session.Workbook.Names.Count > 0, Keywords = IsGerman ? ["namen einfügen", "name in formel"] : ["paste names", "name in formula"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.CreateNames, T("Aus Auswahl erstellen", "Create from Selection"), () => Dialog(editor => CreateNamesDialog.ShowAsync(window, editor)))
        {
            Icon = "tag", Shortcut = "Ctrl+Shift+F3", CanExecute = Ready, Keywords = IsGerman ? ["namen aus auswahl", "namen erstellen"] : ["names from selection", "create names"],
            Description = T("Erstellt Namen aus den Beschriftungen der obersten Zeile oder linken Spalte der Auswahl.", "Creates names from the labels in the top row or left column of the selection."),
        });

        // ===== Suchen und Auswählen =====
        commands.Add(new OfficeCommand(CalcCommandIds.SelectSpecial, T("Inhalte auswählen …", "Go To Special …"), () => Dialog(editor => SelectSpecialDialog.ShowAsync(window, editor)))
        {
            Icon = "list-checks", CanExecute = Ready, Keywords = IsGerman ? ["leerzellen markieren", "formeln markieren", "gehe zu inhalte"] : ["select blanks", "select formulas", "go to special"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.SelectVisible, T("Nur sichtbare Zellen", "Visible Cells Only"), () => Run(T("Nur sichtbare Zellen", "Visible Cells Only"), session => session.SelectSpecial(SpecialCells.VisibleCells)))
        {
            Icon = "eye", CanExecute = Ready, Keywords = IsGerman ? ["sichtbare zellen markieren"] : ["select visible cells"],
        });

        // ===== Schützen =====
        commands.Add(new OfficeCommand(CalcCommandIds.ProtectSheet, T("Blatt schützen", "Protect Sheet"), () => Dialog(editor => editor.Session.IsSheetProtected ? PasswordDialog.UnprotectSheetAsync(window, editor) : ProtectSheetDialog.ShowAsync(window, editor)))
        {
            Icon = "lock", CanExecute = Ready, IsChecked = () => Editor()?.Session.IsSheetProtected == true, Keywords = IsGerman ? ["blattschutz", "schützen", "kennwort", "blattschutz aufheben"] : ["sheet protection", "protect", "password", "unprotect sheet"],
            Description = T("Schützt gesperrte Zellen vor Änderungen (Blattschutz aufheben, wenn das Blatt geschützt ist).", "Protects locked cells from changes (unprotects the sheet when it is protected)."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ProtectWorkbook, T("Arbeitsmappe schützen", "Protect Workbook"), () => Dialog(editor => editor.Session.Workbook.IsStructureProtected ? PasswordDialog.UnprotectWorkbookAsync(window, editor) : PasswordDialog.ProtectWorkbookAsync(window, editor)))
        {
            Icon = "shield", CanExecute = Ready, IsChecked = () => Editor()?.Session.Workbook.IsStructureProtected == true, Keywords = IsGerman ? ["mappe schützen", "struktur schützen"] : ["protect workbook", "protect structure"],
        });
        commands.Add(new OfficeCommand(CalcCommandIds.LockCell, T("Zelle sperren", "Lock Cell"), () => Run(T("Zelle sperren", "Lock Cell"), session =>
        {
            var locked = session.ActiveStyle.Protection.Locked;
            session.ApplyStyle(style => style with { Protection = style.Protection with { Locked = !locked } }, T("Zelle sperren", "Lock Cell"));
        }))
        {
            Icon = "lock", CanExecute = Ready, IsChecked = () => Editor()?.Session.ActiveStyle.Protection.Locked == true, Keywords = IsGerman ? ["zellschutz", "gesperrt"] : ["cell protection", "locked"],
        });
    }
}
