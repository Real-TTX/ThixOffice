using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using MatDesktop;
using ThixCalc.Core.Editing;
using ThixCalc.Core.Model;
using ThixCalc.Core.Model.Pivot;
using ThixCalc.Editor;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Dialogs;

namespace ThixCalc.Dialogs;

/// <summary>
/// PivotTable erstellen (Einfügen › PivotTable): "Tabelle/Bereich" (proposed: the active cell's table or region) and where the
/// table goes – Neues Arbeitsblatt (default) or Vorhandenes Arbeitsblatt with a cell.
/// </summary>
public sealed class InsertPivotDialog : OfficeDialog
{
    private readonly CalcEditor _editor;
    private readonly MatFormField _sourceField;
    private readonly MatFormField _targetField;

    private InsertPivotDialog(CalcEditor editor)
        : base(T("PivotTable erstellen", "Create PivotTable"), 460)
    {
        _editor = editor;
        SourceBox = new TextBox { Text = editor.Session.ProposedPivotSource(), MinWidth = 300 };
        AutomationProperties.SetName(SourceBox, T("Tabelle/Bereich", "Table/Range"));
        NewSheet = new RadioButton { Content = T("Neues Arbeitsblatt", "New Worksheet"), GroupName = "pivotTarget", IsChecked = true };
        ExistingSheet = new RadioButton { Content = T("Vorhandenes Arbeitsblatt", "Existing Worksheet"), GroupName = "pivotTarget" };
        TargetBox = new TextBox { Text = $"{editor.Session.ActiveSheet.Name}!{editor.Session.ActiveCell}", MinWidth = 300, IsEnabled = false };
        AutomationProperties.SetName(TargetBox, T("Zielbereich", "Location"));
        ExistingSheet.IsCheckedChanged += (_, _) => TargetBox.IsEnabled = ExistingSheet.IsChecked == true;
        _sourceField = Field(T("Tabelle/Bereich", "Table/Range"), SourceBox);
        _targetField = Field(T("Zielbereich", "Location"), TargetBox);
        var hint = new TextBlock { Text = T("Wählen Sie die Daten aus, die analysiert werden sollen, und wo die PivotTable stehen soll.", "Choose the data that you want to analyze and where you want the PivotTable to be placed."), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        hint.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        SetBody(new StackPanel { Spacing = 12, Children = { hint, _sourceField, NewSheet, ExistingSheet, _targetField } });
    }

    public TextBox SourceBox { get; }

    public RadioButton NewSheet { get; }

    public RadioButton ExistingSheet { get; }

    public TextBox TargetBox { get; }

    public static async Task ShowAsync(Window owner, CalcEditor editor)
    {
        if (editor.Editing.Commit() && await Create(editor).ShowAsync(owner))
        {
            editor.ShowFieldList(true);
        }
    }

    public static InsertPivotDialog Create(CalcEditor editor) => new(editor);

    protected override bool Apply()
    {
        _sourceField.Error = null;
        _targetField.Error = null;
        PivotDestination destination;
        if (ExistingSheet.IsChecked == true)
        {
            var text = (TargetBox.Text ?? string.Empty).Trim().TrimStart('=').Replace("$", string.Empty, StringComparison.Ordinal);
            var bang = text.LastIndexOf('!');
            var sheet = bang > 0 ? text[..bang].Trim('\'') : _editor.Session.ActiveSheet.Name;
            if (CellRange.TryParse(bang > 0 ? text[(bang + 1)..] : text) is not { } target || _editor.Session.Workbook.FindSheet(sheet) is null)
            {
                _targetField.Error = T("Der Zielbezug ist ungültig.", "The destination reference is not valid.");
                return false;
            }

            destination = new PivotDestination(false, sheet, target.First);
        }
        else
        {
            destination = new PivotDestination(true);
        }

        try
        {
            _editor.Session.CreatePivotTable(SourceBox.Text ?? string.Empty, destination);
            return true;
        }
        catch (BusinessException exception)
        {
            (exception.Field == "destination" ? _targetField : _sourceField).Error = exception.Message;
            return false;
        }
    }
}

/// <summary>
/// Wertfeldeinstellungen: Benutzerdefinierter Name, "Werte zusammenfassen nach" (Summe, Anzahl, Mittelwert …) and "Werte anzeigen
/// als" (with Basisfeld/Basiselement where it needs them), and the number format of the values.
/// </summary>
public sealed class ValueFieldSettingsDialog : OfficeDialog
{
    private static (PivotFunction Function, string Label)[] Functions =>
    [
        (PivotFunction.Sum, T("Summe", "Sum")), (PivotFunction.Count, T("Anzahl", "Count")), (PivotFunction.Average, T("Mittelwert", "Average")), (PivotFunction.Max, T("Max", "Max")),
        (PivotFunction.Min, T("Min", "Min")), (PivotFunction.Product, T("Produkt", "Product")), (PivotFunction.CountNumbers, T("Anzahl Zahlen", "Count Numbers")), (PivotFunction.StdDev, T("StdAbw (Stichprobe)", "StdDev (sample)")),
        (PivotFunction.StdDevP, T("StdAbwN (Grundgesamtheit)", "StdDevp (population)")), (PivotFunction.Var, T("Varianz (Stichprobe)", "Var (sample)")), (PivotFunction.VarP, T("Varianzen (Grundgesamtheit)", "Varp (population)")),
    ];

    private static (PivotShowAs ShowAs, string Label)[] ShowAsOptions =>
    [
        (PivotShowAs.Normal, T("Keine Berechnung", "No Calculation")), (PivotShowAs.PercentOfGrandTotal, T("% des Gesamtergebnisses", "% of Grand Total")),
        (PivotShowAs.PercentOfColumnTotal, T("% des Spaltengesamtergebnisses", "% of Column Total")), (PivotShowAs.PercentOfRowTotal, T("% des Zeilengesamtergebnisses", "% of Row Total")),
        (PivotShowAs.Difference, T("Differenz von", "Difference From")), (PivotShowAs.PercentDifference, T("% Differenz von", "% Difference From")), (PivotShowAs.RunningTotal, T("Laufende Summe in", "Running Total In")),
    ];

    private static (string? Code, string Label)[] Formats =>
    [
        (null, T("Standard", "General")), ("#,##0", T("Zahl (1.234)", "Number (1,234)")), ("#,##0.00", T("Zahl (1.234,56)", "Number (1,234.56)")), ("#,##0.00 \"€\"", T("Währung (1.234,56 €)", "Currency (€1,234.56)")), ("0%", T("Prozent (12%)", "Percentage (12%)")), ("0.00%", T("Prozent (12,34%)", "Percentage (12.34%)")),
    ];

    private readonly CalcEditor _editor;
    private readonly PivotTable _pivot;
    private readonly int _index;
    private readonly PivotCache _cache;
    private readonly List<int> _baseFields;
    private string _autoName;

    private ValueFieldSettingsDialog(CalcEditor editor, PivotTable pivot, int index)
        : base(T("Wertfeldeinstellungen", "Value Field Settings"), 460)
    {
        _editor = editor;
        _pivot = pivot;
        _index = index;
        _cache = editor.Session.Workbook.FindPivotCache(pivot.CacheId)!;
        var data = pivot.DataFields[index];
        _autoName = data.Name;
        NameBox = new TextBox { Text = data.Name };
        AutomationProperties.SetName(NameBox, T("Benutzerdefinierter Name", "Custom Name"));
        FunctionList = new ListBox { ItemsSource = Functions.Select(entry => entry.Label).ToList(), SelectedIndex = Array.FindIndex(Functions, entry => entry.Function == data.Function), Height = 170 };
        AutomationProperties.SetName(FunctionList, T("Wertfeld zusammenfassen nach", "Summarize value field by"));
        FunctionList.SelectionChanged += (_, _) => Rename();
        ShowAsBox = new ComboBox { ItemsSource = ShowAsOptions.Select(entry => entry.Label).ToList(), SelectedIndex = Array.FindIndex(ShowAsOptions, entry => entry.ShowAs == data.ShowAs), MinWidth = 260 };
        AutomationProperties.SetName(ShowAsBox, T("Werte anzeigen als", "Show Values As"));
        _baseFields = [.. pivot.RowFields.Concat(pivot.ColumnFields).Where(field => field >= 0)];
        BaseFieldBox = new ComboBox { ItemsSource = _baseFields.Select(field => PivotEngine.Caption(pivot, _cache, field)).ToList(), SelectedIndex = Math.Max(0, _baseFields.IndexOf(data.BaseField)), MinWidth = 200 };
        AutomationProperties.SetName(BaseFieldBox, T("Basisfeld", "Base field"));
        BaseItemBox = new ComboBox { MinWidth = 200 };
        AutomationProperties.SetName(BaseItemBox, T("Basiselement", "Base item"));
        BaseFieldBox.SelectionChanged += (_, _) => FillBaseItems(null);
        ShowAsBox.SelectionChanged += (_, _) => UpdateBase();
        FormatBox = new ComboBox { ItemsSource = Formats.Select(entry => entry.Label).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(Formats, entry => entry.Code == data.NumberFormat)), MinWidth = 200 };
        AutomationProperties.SetName(FormatBox, T("Zahlenformat", "Number Format"));
        FillBaseItems(data.BaseItem);
        UpdateBase();
        var source = new TextBlock { Text = F("Quellname: {0}", "Source Name: {0}", _cache.Fields[data.Field].Name) };
        source.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = T("Werte zusammenfassen nach", "Summarize Values By"), Content = Field(T("Wertfeld zusammenfassen nach", "Summarize value field by"), FunctionList) },
                new TabItem
                {
                    Header = T("Werte anzeigen als", "Show Values As"),
                    Content = new StackPanel { Spacing = 10, Children = { Field(T("Werte anzeigen als", "Show Values As"), ShowAsBox), Field(T("Basisfeld", "Base field"), BaseFieldBox), Field(T("Basiselement", "Base item"), BaseItemBox) } },
                },
            },
        };
        SetBody(new StackPanel { Spacing = 12, Children = { source, Field(T("Benutzerdefinierter Name", "Custom Name"), NameBox), tabs, Field(T("Zahlenformat", "Number Format"), FormatBox) } });
    }

    public TextBox NameBox { get; }

    public ListBox FunctionList { get; }

    public ComboBox ShowAsBox { get; }

    public ComboBox BaseFieldBox { get; }

    public ComboBox BaseItemBox { get; }

    public ComboBox FormatBox { get; }

    public static Task<bool> ShowAsync(Window owner, CalcEditor editor, PivotTable pivot, int index) => Create(editor, pivot, index).ShowAsync(owner);

    public static ValueFieldSettingsDialog Create(CalcEditor editor, PivotTable pivot, int index) => new(editor, pivot, index);

    /// <summary>The automatic name follows the function ("Summe von Umsatz" → "Mittelwert von Umsatz") until the user typed one.</summary>
    private void Rename()
    {
        if (FunctionList.SelectedIndex < 0 || NameBox.Text != _autoName)
        {
            return;
        }

        _autoName = PivotEngine.DataFieldName(Functions[FunctionList.SelectedIndex].Function, _cache.Fields[_pivot.DataFields[_index].Field].Name);
        NameBox.Text = _autoName;
    }

    private void UpdateBase()
    {
        var showAs = ShowAsOptions[Math.Max(0, ShowAsBox.SelectedIndex)].ShowAs;
        BaseFieldBox.IsEnabled = showAs is PivotShowAs.Difference or PivotShowAs.PercentDifference or PivotShowAs.RunningTotal && _baseFields.Count > 0;
        BaseItemBox.IsEnabled = showAs is PivotShowAs.Difference or PivotShowAs.PercentDifference && _baseFields.Count > 0;
    }

    private List<string?> _baseItemKeys = [];

    private void FillBaseItems(string? selected)
    {
        _baseItemKeys = [PivotDataField.PreviousItem, PivotDataField.NextItem];
        var labels = new List<string> { T("(Vorheriger)", "(previous)"), T("(Nächster)", "(next)") };
        if (BaseFieldBox.SelectedIndex >= 0 && BaseFieldBox.SelectedIndex < _baseFields.Count)
        {
            foreach (var item in _cache.Fields[_baseFields[BaseFieldBox.SelectedIndex]].Items)
            {
                _baseItemKeys.Add(PivotItems.KeyOf(item));
                labels.Add(PivotEngine.LabelText(item, _editor.Session.Locale));
            }
        }

        BaseItemBox.ItemsSource = labels;
        BaseItemBox.SelectedIndex = Math.Max(0, _baseItemKeys.IndexOf(selected));
    }

    protected override bool Apply()
    {
        var name = (NameBox.Text ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return false;
        }

        var showAs = ShowAsOptions[Math.Max(0, ShowAsBox.SelectedIndex)].ShowAs;
        var function = Functions[Math.Max(0, FunctionList.SelectedIndex)].Function;
        var baseField = BaseFieldBox.IsEnabled && BaseFieldBox.SelectedIndex >= 0 ? _baseFields[BaseFieldBox.SelectedIndex] : -1;
        var baseItem = BaseItemBox.IsEnabled && BaseItemBox.SelectedIndex >= 0 ? _baseItemKeys[BaseItemBox.SelectedIndex] : null;
        var format = Formats[Math.Max(0, FormatBox.SelectedIndex)].Code;
        _ = _editor.RunAsync(T("Wertfeldeinstellungen", "Value Field Settings"), () => _editor.Session.ChangePivotDataField(_pivot, _index, data => data with
        {
            Name = name,
            Function = function,
            ShowAs = showAs,
            BaseField = baseField,
            BaseItem = baseItem,
            NumberFormat = format,
        }));
        return true;
    }
}

/// <summary>Feldeinstellungen: Benutzerdefinierter Name, Teilergebnisse (Automatisch / Keine) and the sort order of the items.</summary>
public sealed class FieldSettingsDialog : OfficeDialog
{
    private readonly CalcEditor _editor;
    private readonly PivotTable _pivot;
    private readonly int _field;

    private FieldSettingsDialog(CalcEditor editor, PivotTable pivot, int field)
        : base(T("Feldeinstellungen", "Field Settings"), 420)
    {
        _editor = editor;
        _pivot = pivot;
        _field = field;
        var cache = editor.Session.Workbook.FindPivotCache(pivot.CacheId)!;
        var settings = pivot.Fields[field];
        NameBox = new TextBox { Text = settings.Caption ?? cache.Fields[field].Name };
        AutomationProperties.SetName(NameBox, T("Benutzerdefinierter Name", "Custom Name"));
        Subtotals = new CheckBox { Content = T("Teilergebnisse anzeigen (Automatisch)", "Show subtotals (Automatic)"), IsChecked = settings.Subtotals };
        SortBox = new ComboBox { ItemsSource = new[] { T("Aufsteigend (A bis Z)", "Ascending (A to Z)"), T("Absteigend (Z bis A)", "Descending (Z to A)") }, SelectedIndex = settings.Sort.Descending ? 1 : 0, MinWidth = 220 };
        AutomationProperties.SetName(SortBox, T("Sortieren", "Sort"));
        var source = new TextBlock { Text = F("Quellname: {0}", "Source Name: {0}", cache.Fields[field].Name) };
        source.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        SetBody(new StackPanel { Spacing = 12, Children = { source, Field(T("Benutzerdefinierter Name", "Custom Name"), NameBox), Subtotals, Field(T("Sortieren", "Sort"), SortBox) } });
    }

    public TextBox NameBox { get; }

    public CheckBox Subtotals { get; }

    public ComboBox SortBox { get; }

    public static Task<bool> ShowAsync(Window owner, CalcEditor editor, PivotTable pivot, int field) => Create(editor, pivot, field).ShowAsync(owner);

    public static FieldSettingsDialog Create(CalcEditor editor, PivotTable pivot, int field) => new(editor, pivot, field);

    protected override bool Apply()
    {
        var cache = _editor.Session.Workbook.FindPivotCache(_pivot.CacheId)!;
        var name = (NameBox.Text ?? string.Empty).Trim();
        var caption = name.Length == 0 || name == cache.Fields[_field].Name ? null : name;
        var subtotals = Subtotals.IsChecked == true;
        var descending = SortBox.SelectedIndex == 1;
        _ = _editor.RunAsync(T("Feldeinstellungen", "Field Settings"), () => _editor.Session.ChangePivotField(_pivot, _field, field => field with
        {
            Caption = caption,
            Subtotals = subtotals,
            Sort = field.Sort with { Descending = descending },
        }));
        return true;
    }
}

/// <summary>Gruppieren: dates by Jahre/Quartale/Monate/Tage, numbers by Starten/Beenden/Nach (like Excel's dialog).</summary>
public sealed class PivotGroupDialog : OfficeDialog
{
    private readonly CalcEditor _editor;
    private readonly PivotTable _pivot;
    private readonly int _field;
    private readonly bool _dates;
    private readonly MatFormField _intervalField;

    private PivotGroupDialog(CalcEditor editor, PivotTable pivot, int field)
        : base(T("Gruppierung", "Grouping"), 360)
    {
        _editor = editor;
        _pivot = pivot;
        _field = field;
        var cache = editor.Session.Workbook.FindPivotCache(pivot.CacheId)!;
        var source = cache.Fields[field];
        _dates = source.IsDate;
        var numbers = source.Items.Where(item => item.IsNumber).Select(item => item.Number).DefaultIfEmpty(0).ToList();
        var current = pivot.Fields[field];
        StartBox = new TextBox { Text = (current.NumberGroup?.Start ?? numbers.Min()).ToString(CultureInfo.GetCultureInfo("de-DE")) };
        EndBox = new TextBox { Text = (current.NumberGroup?.End ?? numbers.Max()).ToString(CultureInfo.GetCultureInfo("de-DE")) };
        IntervalBox = new TextBox { Text = (current.NumberGroup?.Interval ?? 10).ToString(CultureInfo.GetCultureInfo("de-DE")) };
        AutomationProperties.SetName(StartBox, T("Starten", "Starting at"));
        AutomationProperties.SetName(EndBox, T("Beenden", "Ending at"));
        AutomationProperties.SetName(IntervalBox, T("Nach", "By"));
        Levels = [];
        var body = new StackPanel { Spacing = 10 };
        _intervalField = Field(T("Nach", "By"), IntervalBox);
        if (_dates)
        {
            var groups = current.DateGroups == PivotDateGroups.None ? PivotDateGroups.Months : current.DateGroups;
            foreach (var (group, label) in new[] { (PivotDateGroups.Days, T("Tage", "Days")), (PivotDateGroups.Months, T("Monate", "Months")), (PivotDateGroups.Quarters, T("Quartale", "Quarters")), (PivotDateGroups.Years, T("Jahre", "Years")) })
            {
                var box = new CheckBox { Content = label, IsChecked = groups.HasFlag(group), Tag = group };
                Levels.Add(box);
            }

            var list = new StackPanel { Spacing = 2 };
            foreach (var box in Levels)
            {
                list.Children.Add(box);
            }

            body.Children.Add(Field(T("Nach", "By"), list));
        }
        else
        {
            body.Children.Add(Field(T("Starten", "Starting at"), StartBox));
            body.Children.Add(Field(T("Beenden", "Ending at"), EndBox));
            body.Children.Add(_intervalField);
        }

        SetBody(body);
    }

    public List<CheckBox> Levels { get; }

    public TextBox StartBox { get; }

    public TextBox EndBox { get; }

    public TextBox IntervalBox { get; }

    public static Task<bool> ShowAsync(Window owner, CalcEditor editor, PivotTable pivot, int field) => Create(editor, pivot, field).ShowAsync(owner);

    public static PivotGroupDialog Create(CalcEditor editor, PivotTable pivot, int field) => new(editor, pivot, field);

    protected override bool Apply()
    {
        _intervalField.Error = null;
        var session = _editor.Session;
        if (_dates)
        {
            var groups = Levels.Where(box => box.IsChecked == true).Aggregate(PivotDateGroups.None, (all, box) => all | (PivotDateGroups)box.Tag!);
            if (groups == PivotDateGroups.None)
            {
                return false;
            }

            _ = _editor.RunAsync(T("Gruppieren", "Group"), () => session.GroupPivotField(_pivot, _field, groups));
            return true;
        }

        var german = CultureInfo.GetCultureInfo("de-DE");
        if (!double.TryParse(StartBox.Text, NumberStyles.Float, german, out var start) || !double.TryParse(EndBox.Text, NumberStyles.Float, german, out var end)
            || !double.TryParse(IntervalBox.Text, NumberStyles.Float, german, out var interval) || interval <= 0 || end < start)
        {
            _intervalField.Error = T("Geben Sie Zahlen ein: Starten ≤ Beenden, Nach größer als 0.", "Enter numbers: Starting at ≤ Ending at, By greater than 0.");
            return false;
        }

        _ = _editor.RunAsync(T("Gruppieren", "Group"), () => session.GroupPivotField(_pivot, _field, PivotDateGroups.None, new PivotNumberGroup(start, end, interval)));
        return true;
    }
}

/// <summary>Datenquelle ändern / PivotTable verschieben: one reference field.</summary>
public sealed class PivotReferenceDialog : OfficeDialog
{
    private readonly Func<string, Task<bool>> _apply;
    private readonly MatFormField _field;

    private PivotReferenceDialog(string title, string label, string text, Func<string, Task<bool>> apply)
        : base(title, 420)
    {
        _apply = apply;
        ReferenceBox = new TextBox { Text = text, MinWidth = 300 };
        AutomationProperties.SetName(ReferenceBox, label);
        _field = Field(label, ReferenceBox);
        SetBody(new StackPanel { Spacing = 12, Children = { _field } });
    }

    public TextBox ReferenceBox { get; }

    public static Task<bool> SourceAsync(Window owner, CalcEditor editor, PivotTable pivot) =>
        new PivotReferenceDialog(T("PivotTable-Datenquelle ändern", "Change PivotTable Data Source"), T("Tabelle/Bereich", "Table/Range"), editor.Session.PivotSourceText(pivot),
            text => editor.RunAsync(T("Datenquelle ändern", "Change Data Source"), () => editor.Session.ChangePivotSource(pivot, text))).ShowAsync(owner);

    public static Task<bool> MoveAsync(Window owner, CalcEditor editor, PivotTable pivot) =>
        new PivotReferenceDialog(T("PivotTable verschieben", "Move PivotTable"), T("Position", "Location"), $"{editor.Session.ActiveSheet.Name}!{pivot.Location}", text =>
        {
            var clean = text.Trim().TrimStart('=').Replace("$", string.Empty, StringComparison.Ordinal);
            var bang = clean.LastIndexOf('!');
            var sheet = bang > 0 ? clean[..bang].Trim('\'') : editor.Session.ActiveSheet.Name;
            if (CellRange.TryParse(bang > 0 ? clean[(bang + 1)..] : clean) is not { } target)
            {
                throw new BusinessException(T("Der Zielbezug ist ungültig.", "The destination reference is not valid."));
            }

            return editor.RunAsync(T("PivotTable verschieben", "Move PivotTable"), () => editor.Session.MovePivot(pivot, sheet, target.First));
        }).ShowAsync(owner);

    protected override bool Apply()
    {
        _field.Error = null;
        try
        {
            _ = _apply(ReferenceBox.Text ?? string.Empty);
            return true;
        }
        catch (BusinessException exception)
        {
            _field.Error = exception.Message;
            return false;
        }
    }
}
