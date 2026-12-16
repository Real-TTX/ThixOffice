using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using MatDesktop;
using ThixCalc.Core.Editing;
using ThixCalc.Core.Model;
using ThixCalc.Editor;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Dialogs;

namespace ThixCalc.Dialogs;

/// <summary>Teilergebnisse: Gruppieren nach, Unter Verwendung von, Teilergebnis addieren zu, Vorhandene ersetzen, Alle entfernen.</summary>
public sealed class SubtotalDialog : OfficeDialog
{
    private static (SubtotalFunction Function, string Label)[] Functions =>
    [
        (SubtotalFunction.Sum, T("Summe", "Sum")), (SubtotalFunction.CountA, T("Anzahl", "Count")), (SubtotalFunction.Average, T("Mittelwert", "Average")), (SubtotalFunction.Max, T("Max", "Max")),
        (SubtotalFunction.Min, T("Min", "Min")), (SubtotalFunction.Product, T("Produkt", "Product")), (SubtotalFunction.Count, T("Anzahl Zahlen", "Count Numbers")), (SubtotalFunction.StdDev, T("StdAbw (Stichprobe)", "StdDev (sample)")),
        (SubtotalFunction.StdDevP, T("StdAbwN (Grundgesamtheit)", "StdDevp (population)")), (SubtotalFunction.Var, T("Varianz (Stichprobe)", "Var (sample)")), (SubtotalFunction.VarP, T("Varianz (Grundgesamtheit)", "Varp (population)")),
    ];

    private readonly CalcEditor _editor;
    private readonly CellRange _list;
    private readonly MatFormField _columnsField;

    private SubtotalDialog(CalcEditor editor)
        : base(T("Teilergebnisse", "Subtotal"), 400)
    {
        _editor = editor;
        var session = editor.Session;
        _list = session.Selection.IsSingleCell ? Navigation.CurrentRegion(session.ActiveSheet, session.ActiveCell) : session.Selection;
        var headers = Enumerable.Range(_list.FirstColumn, _list.ColumnCount).Select(column => session.ActiveSheet.GetValue(_list.FirstRow, column) is var value && value.IsText ? value.Text : F("Spalte {0}", "Column {0}", A1Name(column))).ToList();
        GroupBox = new ComboBox { ItemsSource = headers, SelectedIndex = 0, MinWidth = 240 };
        AutomationProperties.SetName(GroupBox, T("Gruppieren nach", "At each change in"));
        FunctionBox = new ComboBox { ItemsSource = Functions.Select(entry => entry.Label).ToList(), SelectedIndex = 0, MinWidth = 240 };
        AutomationProperties.SetName(FunctionBox, T("Unter Verwendung von", "Use function"));
        Columns = [.. headers.Select((header, index) => new CheckBox { Content = header, IsChecked = index == headers.Count - 1 })];
        var list = new StackPanel { Spacing = 2 };
        foreach (var box in Columns)
        {
            list.Children.Add(box);
        }

        Replace = new CheckBox { Content = T("Vorhandene Teilergebnisse ersetzen", "Replace current subtotals"), IsChecked = true };
        var removeAll = new Button { Content = T("Alle entfernen", "Remove All") };
        removeAll.Click += (_, _) =>
        {
            _ = _editor.RunAsync(T("Teilergebnisse entfernen", "Remove Subtotals"), () => _editor.Session.RemoveSubtotals(_list));
            Close();
        };
        _columnsField = Field(T("Teilergebnis addieren zu", "Add subtotal to"), new ScrollViewer { Content = list, MaxHeight = 160 });
        SetBody(new StackPanel { Spacing = 12, Children = { Field(T("Gruppieren nach", "At each change in"), GroupBox), Field(T("Unter Verwendung von", "Use function"), FunctionBox), _columnsField, Replace, removeAll } });
    }

    public ComboBox GroupBox { get; }

    public ComboBox FunctionBox { get; }

    public List<CheckBox> Columns { get; }

    public CheckBox Replace { get; }

    public static Task<bool> ShowAsync(Window owner, CalcEditor editor) => editor.Editing.Commit() ? Create(editor).ShowAsync(owner) : Task.FromResult(false);

    public static SubtotalDialog Create(CalcEditor editor) => new(editor);

    private static string A1Name(int column) => A1.ColumnName(column);

    protected override bool Apply()
    {
        _columnsField.Error = null;
        var columns = Columns.Select((box, index) => (box, index)).Where(entry => entry.box.IsChecked == true).Select(entry => entry.index).ToList();
        try
        {
            _editor.Session.AddSubtotals(_list, Math.Max(0, GroupBox.SelectedIndex), Functions[Math.Max(0, FunctionBox.SelectedIndex)].Function, columns, Replace.IsChecked == true);
            return true;
        }
        catch (BusinessException exception)
        {
            _columnsField.Error = exception.Message;
            return false;
        }
    }
}

/// <summary>Zielwertsuche: Zielzelle, Zielwert, Veränderbare Zelle; the result is reported like Excel's status window.</summary>
public sealed class GoalSeekDialog : OfficeDialog
{
    private readonly CalcEditor _editor;
    private readonly MatFormField _targetField;
    private readonly MatFormField _valueField;
    private readonly MatFormField _changingField;

    private GoalSeekDialog(CalcEditor editor)
        : base(T("Zielwertsuche", "Goal Seek"), 380)
    {
        _editor = editor;
        TargetBox = new TextBox { Text = editor.Session.ActiveCell.ToString() };
        ValueBox = new TextBox();
        ChangingBox = new TextBox();
        AutomationProperties.SetName(TargetBox, T("Zielzelle", "Set cell"));
        AutomationProperties.SetName(ValueBox, T("Zielwert", "To value"));
        AutomationProperties.SetName(ChangingBox, T("Veränderbare Zelle", "By changing cell"));
        _targetField = Field(T("Zielzelle", "Set cell"), TargetBox);
        _valueField = Field(T("Zielwert", "To value"), ValueBox);
        _changingField = Field(T("Veränderbare Zelle", "By changing cell"), ChangingBox);
        SetBody(new StackPanel { Spacing = 12, Children = { _targetField, _valueField, _changingField } });
    }

    public TextBox TargetBox { get; }

    public TextBox ValueBox { get; }

    public TextBox ChangingBox { get; }

    /// <summary>Excel's report after the search (null before).</summary>
    public string? Report { get; private set; }

    public static async Task ShowAsync(Window owner, CalcEditor editor)
    {
        var dialog = Create(editor);
        if (editor.Editing.Commit() && await dialog.ShowAsync(owner) && dialog.Report is { } report)
        {
            await QuestionDialog.ShowMessageAsync(owner, T("Status der Zielwertsuche", "Goal Seek Status"), report);
        }
    }

    public static GoalSeekDialog Create(CalcEditor editor) => new(editor);

    protected override bool Apply()
    {
        _targetField.Error = _valueField.Error = _changingField.Error = null;
        var target = CellRange.TryParse((TargetBox.Text ?? string.Empty).Replace("$", string.Empty, StringComparison.Ordinal).Trim());
        var changing = CellRange.TryParse((ChangingBox.Text ?? string.Empty).Replace("$", string.Empty, StringComparison.Ordinal).Trim());
        if (target is not { IsSingleCell: true } targetCell)
        {
            _targetField.Error = T("Geben Sie eine Zelle an, z. B. B5.", "Enter a cell, for example B5.");
            return false;
        }

        if (!double.TryParse(ValueBox.Text, NumberStyles.Float, CultureInfo.GetCultureInfo("de-DE"), out var value))
        {
            _valueField.Error = T("Geben Sie eine Zahl ein.", "Enter a number.");
            return false;
        }

        if (changing is not { IsSingleCell: true } changingCell)
        {
            _changingField.Error = T("Geben Sie eine Zelle an, z. B. B1.", "Enter a cell, for example B1.");
            return false;
        }

        try
        {
            var (found, input, result) = _editor.Session.GoalSeek(targetCell.First, value, changingCell.First);
            var locale = _editor.Session.Locale;
            Report = found
                ? F("Die Zielwertsuche hat für die Zelle {0} eine Lösung gefunden.{1}Zielwert: {2}{1}Aktueller Wert: {3}", "Goal Seeking with cell {0} found a solution.{1}Target value: {2}{1}Current value: {3}",
                    targetCell.First, Environment.NewLine, Core.Globalization.NumberText.ToText(value, locale), Core.Globalization.NumberText.ToText(result, locale))
                : F("Die Zielwertsuche hat für die Zelle {0} keine Lösung gefunden.", "Goal Seeking with cell {0} may not have found a solution.", targetCell.First);
            _ = input;
            return true;
        }
        catch (BusinessException exception)
        {
            (exception.Field == "changing" ? _changingField : _targetField).Error = exception.Message;
            return false;
        }
    }
}

/// <summary>Namen aus Auswahl erstellen (Strg+Umschalt+F3): Oberster Zeile, Linker Spalte, Unterster Zeile, Rechter Spalte.</summary>
public sealed class CreateNamesDialog : OfficeDialog
{
    private readonly CalcEditor _editor;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };

    private CreateNamesDialog(CalcEditor editor)
        : base(T("Namen aus Auswahl erstellen", "Create Names from Selection"), 360)
    {
        _editor = editor;
        var sheet = editor.Session.ActiveSheet;
        var range = editor.Session.Selection;
        Top = new CheckBox { Content = T("Oberster Zeile", "Top row"), IsChecked = sheet.GetValue(range.FirstRow, range.LastColumn).IsText };
        Left = new CheckBox { Content = T("Linker Spalte", "Left column"), IsChecked = sheet.GetValue(range.LastRow, range.FirstColumn).IsText && range.ColumnCount > 1 };
        Bottom = new CheckBox { Content = T("Unterster Zeile", "Bottom row") };
        Right = new CheckBox { Content = T("Rechter Spalte", "Right column") };
        _error.Use(TextBlock.ForegroundProperty, "Mat.Danger");
        SetBody(new StackPanel { Spacing = 6, Children = { new TextBlock { Text = T("Namen erstellen aus den Werten in:", "Create names from values in the:") }, Top, Left, Bottom, Right, _error } });
    }

    public CheckBox Top { get; }

    public CheckBox Left { get; }

    public CheckBox Bottom { get; }

    public CheckBox Right { get; }

    public static Task<bool> ShowAsync(Window owner, CalcEditor editor) => editor.Editing.Commit() ? Create(editor).ShowAsync(owner) : Task.FromResult(false);

    public static CreateNamesDialog Create(CalcEditor editor) => new(editor);

    protected override bool Apply()
    {
        try
        {
            _editor.Session.CreateNamesFromSelection(Top.IsChecked == true, Left.IsChecked == true, Bottom.IsChecked == true, Right.IsChecked == true);
            return true;
        }
        catch (BusinessException exception)
        {
            _error.Text = exception.Message;
            return false;
        }
    }
}

/// <summary>Inhalte auswählen: Leerzellen, Konstanten, Formeln, Fehler, Aktueller Bereich, Letzte Zelle, Nur sichtbare Zellen, Notizen.</summary>
public sealed class SelectSpecialDialog : OfficeDialog
{
    private static (SpecialCells Kind, string Label)[] Kinds =>
    [
        (SpecialCells.Comments, T("Notizen", "Notes")), (SpecialCells.Constants, T("Konstanten", "Constants")), (SpecialCells.Formulas, T("Formeln", "Formulas")), (SpecialCells.Errors, T("Fehler", "Errors")),
        (SpecialCells.Blanks, T("Leerzellen", "Blanks")), (SpecialCells.CurrentRegion, T("Aktueller Bereich", "Current region")), (SpecialCells.LastCell, T("Letzte Zelle", "Last cell")),
        (SpecialCells.VisibleCells, T("Nur sichtbare Zellen", "Visible cells only")),
    ];

    private readonly CalcEditor _editor;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };

    private SelectSpecialDialog(CalcEditor editor)
        : base(T("Inhalte auswählen", "Go To Special"), 340)
    {
        _editor = editor;
        Options = [.. Kinds.Select((kind, index) => new RadioButton { Content = kind.Label, GroupName = "selectSpecial", IsChecked = index == 4 })];
        _error.Use(TextBlock.ForegroundProperty, "Mat.Danger");
        var list = new StackPanel { Spacing = 4 };
        foreach (var option in Options)
        {
            list.Children.Add(option);
        }

        list.Children.Add(_error);
        SetBody(list);
    }

    public List<RadioButton> Options { get; }

    public static Task<bool> ShowAsync(Window owner, CalcEditor editor) => editor.Editing.Commit() ? Create(editor).ShowAsync(owner) : Task.FromResult(false);

    public static SelectSpecialDialog Create(CalcEditor editor) => new(editor);

    protected override bool Apply()
    {
        var index = Options.FindIndex(option => option.IsChecked == true);
        try
        {
            _editor.Session.SelectSpecial(Kinds[Math.Max(0, index)].Kind);
            return true;
        }
        catch (BusinessException exception)
        {
            _error.Text = exception.Message;
            return false;
        }
    }
}

/// <summary>Blatt schützen: an optional password (repeated) and what users of the sheet may still do.</summary>
public sealed class ProtectSheetDialog : OfficeDialog
{
    private readonly CalcEditor _editor;
    private readonly MatFormField _passwordField;

    private ProtectSheetDialog(CalcEditor editor)
        : base(T("Blatt schützen", "Protect Sheet"), 400)
    {
        _editor = editor;
        PasswordBox = new TextBox { PasswordChar = '•' };
        RepeatBox = new TextBox { PasswordChar = '•' };
        AutomationProperties.SetName(PasswordBox, T("Kennwort zum Aufheben des Blattschutzes", "Password to unprotect sheet"));
        AutomationProperties.SetName(RepeatBox, T("Kennwort bestätigen", "Confirm password"));
        SelectLocked = new CheckBox { Content = T("Gesperrte Zellen auswählen", "Select locked cells"), IsChecked = true };
        SelectUnlocked = new CheckBox { Content = T("Nicht gesperrte Zellen auswählen", "Select unlocked cells"), IsChecked = true };
        FormatCells = new CheckBox { Content = T("Zellen formatieren", "Format cells") };
        FormatColumns = new CheckBox { Content = T("Spalten formatieren", "Format columns") };
        FormatRows = new CheckBox { Content = T("Zeilen formatieren", "Format rows") };
        InsertColumns = new CheckBox { Content = T("Spalten einfügen", "Insert columns") };
        InsertRows = new CheckBox { Content = T("Zeilen einfügen", "Insert rows") };
        DeleteColumns = new CheckBox { Content = T("Spalten löschen", "Delete columns") };
        DeleteRows = new CheckBox { Content = T("Zeilen löschen", "Delete rows") };
        Sort = new CheckBox { Content = T("Sortieren", "Sort") };
        AutoFilter = new CheckBox { Content = T("AutoFilter verwenden", "Use AutoFilter") };
        _passwordField = Field(T("Kennwort zum Aufheben des Blattschutzes", "Password to unprotect sheet"), PasswordBox);
        var options = new StackPanel { Spacing = 2, Children = { SelectLocked, SelectUnlocked, FormatCells, FormatColumns, FormatRows, InsertColumns, InsertRows, DeleteColumns, DeleteRows, Sort, AutoFilter } };
        SetBody(new StackPanel { Spacing = 10, Children = { _passwordField, Field(T("Kennwort bestätigen", "Confirm password"), RepeatBox), new TextBlock { Text = T("Alle Benutzer dieses Arbeitsblatts dürfen:", "Allow all users of this worksheet to:") }, options } });
    }

    public TextBox PasswordBox { get; }

    public TextBox RepeatBox { get; }

    public CheckBox SelectLocked { get; }

    public CheckBox SelectUnlocked { get; }

    public CheckBox FormatCells { get; }

    public CheckBox FormatColumns { get; }

    public CheckBox FormatRows { get; }

    public CheckBox InsertColumns { get; }

    public CheckBox InsertRows { get; }

    public CheckBox DeleteColumns { get; }

    public CheckBox DeleteRows { get; }

    public CheckBox Sort { get; }

    public CheckBox AutoFilter { get; }

    public static Task<bool> ShowAsync(Window owner, CalcEditor editor) => editor.Editing.Commit() ? Create(editor).ShowAsync(owner) : Task.FromResult(false);

    public static ProtectSheetDialog Create(CalcEditor editor) => new(editor);

    protected override bool Apply()
    {
        _passwordField.Error = null;
        if ((PasswordBox.Text ?? string.Empty) != (RepeatBox.Text ?? string.Empty))
        {
            _passwordField.Error = T("Die Kennwörter stimmen nicht überein.", "The passwords do not match.");
            return false;
        }

        var allowed = new SheetProtection
        {
            SelectLockedCells = SelectLocked.IsChecked == true,
            SelectUnlockedCells = SelectUnlocked.IsChecked == true,
            FormatCells = FormatCells.IsChecked == true,
            FormatColumns = FormatColumns.IsChecked == true,
            FormatRows = FormatRows.IsChecked == true,
            InsertColumns = InsertColumns.IsChecked == true,
            InsertRows = InsertRows.IsChecked == true,
            DeleteColumns = DeleteColumns.IsChecked == true,
            DeleteRows = DeleteRows.IsChecked == true,
            Sort = Sort.IsChecked == true,
            AutoFilter = AutoFilter.IsChecked == true,
        };
        var password = string.IsNullOrEmpty(PasswordBox.Text) ? null : PasswordBox.Text;
        _ = _editor.RunAsync(T("Blatt schützen", "Protect Sheet"), () => _editor.Session.ProtectSheet(allowed, password));
        return true;
    }
}

/// <summary>One password: Blattschutz aufheben, Arbeitsmappe schützen / Arbeitsmappenschutz aufheben.</summary>
public sealed class PasswordDialog : OfficeDialog
{
    private readonly Action<string?> _apply;
    private readonly MatFormField _field;

    private PasswordDialog(string title, string label, Action<string?> apply)
        : base(title, 360)
    {
        _apply = apply;
        PasswordBox = new TextBox { PasswordChar = '•' };
        AutomationProperties.SetName(PasswordBox, label);
        _field = Field(label, PasswordBox);
        SetBody(new StackPanel { Spacing = 12, Children = { _field } });
    }

    public TextBox PasswordBox { get; }

    public static Task<bool> UnprotectSheetAsync(Window owner, CalcEditor editor) =>
        new PasswordDialog(T("Blattschutz aufheben", "Unprotect Sheet"), T("Kennwort", "Password"), password => editor.Session.UnprotectSheet(password)).ShowAsync(owner);

    public static Task<bool> ProtectWorkbookAsync(Window owner, CalcEditor editor) =>
        new PasswordDialog(T("Arbeitsmappe schützen", "Protect Workbook"), T("Kennwort (optional)", "Password (optional)"), editor.Session.ProtectWorkbook).ShowAsync(owner);

    public static Task<bool> UnprotectWorkbookAsync(Window owner, CalcEditor editor) =>
        new PasswordDialog(T("Arbeitsmappenschutz aufheben", "Unprotect Workbook"), T("Kennwort", "Password"), editor.Session.UnprotectWorkbook).ShowAsync(owner);

    protected override bool Apply()
    {
        _field.Error = null;
        try
        {
            _apply(string.IsNullOrEmpty(PasswordBox.Text) ? null : PasswordBox.Text);
            return true;
        }
        catch (BusinessException exception)
        {
            _field.Error = exception.Message;
            return false;
        }
    }
}

/// <summary>Formel auswerten: the formula's steps from the references to the result.</summary>
public sealed class EvaluateFormulaDialog : OfficeDialog
{
    private EvaluateFormulaDialog(IReadOnlyList<string> steps, string cell)
        : base(T("Formel auswerten", "Evaluate Formula"), 520)
    {
        Steps = steps;
        var list = new StackPanel { Spacing = 6 };
        list.Children.Add(new TextBlock { Text = F("Bezug: {0}", "Reference: {0}", cell), FontWeight = FontWeight.SemiBold });
        for (var index = 0; index < steps.Count; index++)
        {
            var step = new TextBlock { Text = $"{index + 1}. {steps[index]}", TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas, Menlo, monospace") };
            list.Children.Add(step);
        }

        SetBody(new ScrollViewer { Content = list, MaxHeight = 360 });
        CancelButton.IsVisible = false;
    }

    public IReadOnlyList<string> Steps { get; }

    public static Task<bool> ShowAsync(Window owner, CalcEditor editor)
    {
        var steps = editor.Session.EvaluateFormulaSteps(editor.Session.ActiveCell);
        return new EvaluateFormulaDialog(steps, editor.Session.ActiveCell.ToString()).ShowAsync(owner);
    }

    protected override bool Apply() => true;
}

/// <summary>Namen einfügen (F3, Formeln › In Formel verwenden): the defined names; OK puts the chosen one into the cell.</summary>
public sealed class PasteNameDialog : OfficeDialog
{
    private readonly CalcEditor _editor;

    private PasteNameDialog(CalcEditor editor)
        : base(T("Namen einfügen", "Paste Name"), 340)
    {
        _editor = editor;
        Names = new ListBox { ItemsSource = editor.Session.Workbook.Names.Where(name => !name.Hidden).Select(name => name.Name).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToList(), Height = 200 };
        Names.SelectedIndex = 0;
        AutomationProperties.SetName(Names, T("Namen einfügen", "Paste Name"));
        Names.DoubleTapped += (_, _) => Confirm();
        SetBody(Field(T("Namen einfügen", "Paste Name"), Names));
    }

    public ListBox Names { get; }

    public static Task<bool> ShowAsync(Window owner, CalcEditor editor) => new PasteNameDialog(editor).ShowAsync(owner);

    protected override bool Apply()
    {
        if (Names.SelectedItem is not string name)
        {
            return false;
        }

        _editor.InsertIntoFormula(name);
        return true;
    }
}
