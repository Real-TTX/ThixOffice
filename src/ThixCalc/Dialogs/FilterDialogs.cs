using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using MatDesktop;
using ThixCalc.Core.Model;
using ThixCalc.Editor;
using ThixOffice.Desktop.Dialogs;

namespace ThixCalc.Dialogs;

/// <summary>A condition of the custom filter as the user reads it: label, operator, and the wildcards around the value.</summary>
public sealed record FilterCondition(string Label, FilterOperator Operator, string Prefix = "", string Suffix = "");

/// <summary>
/// Benutzerdefinierter AutoFilter: "Zeilen anzeigen: Spalte" with two conditions (ist gleich, ist größer als, beginnt mit,
/// enthält …) joined by Und / Oder – also what the entries of Zahlenfilter, Textfilter and Datumsfilter open, preset.
/// </summary>
public sealed class CustomFilterDialog : OfficeDialog
{
    public static IReadOnlyList<FilterCondition> Conditions =>
    [
        new(T("ist gleich", "equals"), FilterOperator.Equal), new(T("ist nicht gleich", "does not equal"), FilterOperator.NotEqual),
        new(T("ist größer als", "is greater than"), FilterOperator.GreaterThan), new(T("ist größer oder gleich", "is greater than or equal to"), FilterOperator.GreaterThanOrEqual),
        new(T("ist kleiner als", "is less than"), FilterOperator.LessThan), new(T("ist kleiner oder gleich", "is less than or equal to"), FilterOperator.LessThanOrEqual),
        new(T("beginnt mit", "begins with"), FilterOperator.Equal, Suffix: "*"), new(T("beginnt nicht mit", "does not begin with"), FilterOperator.NotEqual, Suffix: "*"),
        new(T("endet mit", "ends with"), FilterOperator.Equal, Prefix: "*"), new(T("endet nicht mit", "does not end with"), FilterOperator.NotEqual, Prefix: "*"),
        new(T("enthält", "contains"), FilterOperator.Equal, "*", "*"), new(T("enthält nicht", "does not contain"), FilterOperator.NotEqual, "*", "*"),
    ];

    private readonly CalcEditor _editor;
    private readonly int _offset;

    private CustomFilterDialog(CalcEditor editor, int offset, string column, int first, int? second, bool and)
        : base(T("Benutzerdefinierter AutoFilter", "Custom AutoFilter"), 520)
    {
        _editor = editor;
        _offset = offset;
        FirstOperator = Operators(first);
        SecondOperator = Operators(second ?? -1);
        FirstValue = new TextBox { MinWidth = 220 };
        SecondValue = new TextBox { MinWidth = 220 };
        AutomationProperties.SetName(FirstValue, T("Erster Wert", "First value"));
        AutomationProperties.SetName(SecondValue, T("Zweiter Wert", "Second value"));
        And = new RadioButton { Content = T("Und", "And"), GroupName = "filterJoin", IsChecked = and };
        Or = new RadioButton { Content = T("Oder", "Or"), GroupName = "filterJoin", IsChecked = !and };
        var hint = new TextBlock { Text = T("? steht für ein einzelnes Zeichen, * für eine beliebige Zeichenfolge.", "Use ? to represent any single character, use * to represent any series of characters."), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        hint.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = F("Zeilen anzeigen: {0}", "Show rows where: {0}", column) },
                Row(FirstOperator, FirstValue),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, Children = { And, Or } },
                Row(SecondOperator, SecondValue),
                hint,
            },
        });
    }

    public ComboBox FirstOperator { get; }

    public ComboBox SecondOperator { get; }

    public TextBox FirstValue { get; }

    public TextBox SecondValue { get; }

    public RadioButton And { get; }

    public RadioButton Or { get; }

    /// <summary>The dialog for filter column <paramref name="offset"/>, preset with condition <paramref name="first"/> (and <paramref name="second"/>: "zwischen").</summary>
    public static CustomFilterDialog Create(CalcEditor editor, int offset, string column, int first = 0, int? second = null, bool and = true) =>
        new(editor, offset, column, first, second, and);

    private static ComboBox Operators(int selected)
    {
        var box = new ComboBox { ItemsSource = new[] { T("(leer)", "(empty)") }.Concat(Conditions.Select(condition => condition.Label)).ToList(), SelectedIndex = selected + 1, MinWidth = 190 };
        AutomationProperties.SetName(box, T("Bedingung", "Condition"));
        return box;
    }

    private static StackPanel Row(ComboBox condition, TextBox value) => new() { Orientation = Orientation.Horizontal, Spacing = 10, Children = { condition, value } };

    /// <summary>The filter the dialog says, or null when no condition is filled in.</summary>
    public FilterColumn? Filter()
    {
        var conditions = new List<CustomFilter>();
        foreach (var (box, value) in new[] { (FirstOperator, FirstValue), (SecondOperator, SecondValue) })
        {
            if (box.SelectedIndex <= 0 || string.IsNullOrEmpty(value.Text))
            {
                continue;
            }

            var condition = Conditions[box.SelectedIndex - 1];
            conditions.Add(new CustomFilter(condition.Operator, condition.Prefix + value.Text + condition.Suffix));
        }

        return conditions.Count == 0 ? null : new FilterColumn { Custom = conditions, CustomAnd = And.IsChecked == true };
    }

    protected override bool Apply()
    {
        var filter = Filter();
        _ = _editor.RunAsync(T("Filtern", "Filter"), () => _editor.Session.SetFilter(_offset, filter));
        return true;
    }
}

/// <summary>Top 10 AutoFilter: show the [Obersten|Untersten] [10] [Elemente|Prozent].</summary>
public sealed class TopTenDialog : OfficeDialog
{
    private readonly CalcEditor _editor;
    private readonly int _offset;

    private TopTenDialog(CalcEditor editor, int offset)
        : base(T("Top 10 AutoFilter", "Top 10 AutoFilter"), 460)
    {
        _editor = editor;
        _offset = offset;
        Direction = new ComboBox { ItemsSource = new[] { T("Obersten", "Top"), T("Untersten", "Bottom") }, SelectedIndex = 0, MinWidth = 120 };
        Count = new NumericUpDown { Value = 10, Minimum = 1, Maximum = 500, Increment = 1, FormatString = "0", MinWidth = 110 };
        Unit = new ComboBox { ItemsSource = new[] { T("Elemente", "Items"), T("Prozent", "Percent") }, SelectedIndex = 0, MinWidth = 120 };
        AutomationProperties.SetName(Direction, T("Oberste oder unterste", "Top or bottom"));
        AutomationProperties.SetName(Count, T("Anzahl", "Count"));
        AutomationProperties.SetName(Unit, T("Elemente oder Prozent", "Items or percent"));
        SetBody(Field(T("Anzeigen", "Show"), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { Direction, Count, Unit } }));
    }

    public ComboBox Direction { get; }

    public NumericUpDown Count { get; }

    public ComboBox Unit { get; }

    public static TopTenDialog Create(CalcEditor editor, int offset) => new(editor, offset);

    protected override bool Apply()
    {
        var filter = new FilterColumn { Top = (double)(Count.Value ?? 10), TopPercent = Unit.SelectedIndex == 1, Bottom = Direction.SelectedIndex == 1 };
        _ = _editor.RunAsync(T("Filtern", "Filter"), () => _editor.Session.SetFilter(_offset, filter));
        return true;
    }
}
