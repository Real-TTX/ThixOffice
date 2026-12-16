using Avalonia.Controls;
using ThixCalc.Core.Editing;
using ThixOffice.Desktop.Controls;

namespace ThixCalc.Editor;

/// <summary>
/// Suchen / Ersetzen of ThixCalc on the shared bar (<see cref="FindBarBase"/>), with Excel's options: Innerhalb Blatt or
/// Arbeitsmappe, Suchen in Formeln or Werten, Groß-/Kleinschreibung, Gesamten Zellinhalt vergleichen; * and ? are wildcards.
/// The current hit is the active cell (another sheet becomes active when the hit is there).
/// </summary>
internal sealed class CalcFindBar : FindBarBase
{
    private readonly CalcEditor _editor;

    public CalcFindBar(CalcEditor editor)
        : this(editor,
            new ComboBox { ItemsSource = new[] { T("Blatt", "Sheet"), T("Arbeitsmappe", "Workbook") }, SelectedIndex = 0, MinWidth = 130 },
            new ComboBox { ItemsSource = new[] { T("Formeln", "Formulas"), T("Werte", "Values") }, SelectedIndex = 0, MinWidth = 110 },
            new CheckBox { Content = T("Groß-/Kleinschreibung", "Match case") },
            new CheckBox { Content = T("Gesamten Zellinhalt vergleichen", "Match entire cell contents") },
            new Button { Content = new ThixOffice.Desktop.Controls.IconLabel { Icon = "list", Text = T("Alle suchen", "Find All") } })
    {
    }

    private CalcFindBar(CalcEditor editor, ComboBox within, ComboBox lookIn, CheckBox matchCase, CheckBox wholeCell, Button findAll)
        : base(T("Suchen nach", "Find what"), Labelled(T("Innerhalb:", "Within:"), within), Labelled(T("Suchen in:", "Look in:"), lookIn), matchCase, wholeCell, findAll)
    {
        _editor = editor;
        FindAllButton = findAll;
        findAll.Click += (_, _) => ShowAll();
        Within = within;
        LookIn = lookIn;
        MatchCase = matchCase;
        WholeCell = wholeCell;
        Avalonia.Automation.AutomationProperties.SetName(within, T("Innerhalb", "Within"));
        Avalonia.Automation.AutomationProperties.SetName(lookIn, T("Suchen in", "Look in"));
        within.SelectionChanged += (_, _) => SearchChanged();
        lookIn.SelectionChanged += (_, _) => SearchChanged();
        matchCase.IsCheckedChanged += (_, _) => SearchChanged();
        wholeCell.IsCheckedChanged += (_, _) => SearchChanged();
    }

    public ComboBox Within { get; }

    public ComboBox LookIn { get; }

    public CheckBox MatchCase { get; }

    public CheckBox WholeCell { get; }

    public Button FindAllButton { get; }

    /// <summary>The list of "Alle suchen" (sheet, cell, value, formula), filled by <see cref="ShowAll"/>.</summary>
    public ListBox Results { get; } = new() { MaxHeight = 280, MinWidth = 460 };

    /// <summary>Alle suchen: every hit in a list under the button (Blatt, Zelle, Wert, Formel); choosing one goes there.</summary>
    public void ShowAll()
    {
        if (SearchText is not { } text)
        {
            return;
        }

        var session = _editor.Session;
        var hits = session.FindAll(text, Options());
        Results.ItemsSource = hits.Select(hit =>
        {
            var formula = hit.Sheet.GetFormula(hit.Cell.Row, hit.Cell.Column) is { } parsed
                ? "=" + Core.Formulas.FormulaFormatter.Format(parsed, session.Workbook, hit.Cell, session.Syntax)
                : string.Empty;
            var value = Core.Formatting.NumberFormatter.Format(hit.Sheet.GetValue(hit.Cell), hit.Sheet.GetStyle(hit.Cell.Row, hit.Cell.Column).NumberFormat, session.Locale, session.Workbook.Date1904).Text;
            return new FindHit(hit.Sheet, hit.Cell, $"{hit.Sheet.Name}   {hit.Cell}   {value}{(formula.Length > 0 ? "   " + formula : string.Empty)}");
        }).ToList();
        Results.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<FindHit>((hit, _) => new TextBlock { Text = hit?.Text });
        Results.SelectionChanged -= OnResultChosen;
        Results.SelectionChanged += OnResultChosen;
        SetCount(hits.Count == 1 ? T("1 Zelle gefunden", "1 cell found") : F("{0} Zellen gefunden", "{0} cells found", hits.Count));
        if (Results.Parent is null)
        {
            FindAllButton.Flyout = new Flyout { Content = Results, Placement = PlacementMode.BottomEdgeAlignedRight };
        }

        FindAllButton.Flyout?.ShowAt(FindAllButton);
    }

    private void OnResultChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (Results.SelectedItem is not FindHit hit)
        {
            return;
        }

        var session = _editor.Session;
        session.ActivateSheet(hit.Sheet.Index);
        session.Select(hit.Cell);
        _editor.ScrollIntoView();
    }

    /// <summary>A hit of Alle suchen.</summary>
    public sealed record FindHit(Core.Model.Worksheet Sheet, Core.Model.CellAddress Cell, string Text);

    private static StackPanel Labelled(string label, Control control) => new()
    {
        Orientation = Avalonia.Layout.Orientation.Horizontal,
        Spacing = 6,
        Children = { new TextBlock { Text = label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, control },
    };

    private FindOptions Options() => new(
        MatchCase?.IsChecked == true,
        WholeCell?.IsChecked == true,
        InFormulas: LookIn?.SelectedIndex != 1,
        AllSheets: Within?.SelectedIndex == 1);

    public override bool FindNext(bool forward = true)
    {
        if (SearchText is not { } text)
        {
            return false;
        }

        var found = _editor.Session.FindNext(text, Options(), backwards: !forward) is not null;
        _editor.ScrollIntoView();
        UpdateCount();
        return found;
    }

    public override void ReplaceOne()
    {
        if (SearchText is not { } text)
        {
            return;
        }

        _ = _editor.RunAsync(T("Ersetzen", "Replace"), () => _editor.Session.Replace(text, ReplacementText, Options()));
        _editor.ScrollIntoView();
        UpdateCount();
    }

    protected override int ReplaceEverything()
    {
        if (SearchText is not { } text)
        {
            return -1;
        }

        var count = 0;
        _ = _editor.RunAsync(T("Alle ersetzen", "Replace All"), () => count = _editor.Session.ReplaceAll(text, ReplacementText, Options()));
        return count;
    }

    protected override string? SelectedSearchText() => null;

    protected override void FocusDocument() => _editor.FocusDocument();

    protected override void SearchChanged()
    {
        if (!IsVisible || SearchText is null)
        {
            UpdateCount();
            return;
        }

        var hits = _editor.Session.FindAll(SearchText, Options());
        var session = _editor.Session;
        if (!hits.Any(hit => hit.Sheet == session.ActiveSheet && hit.Cell == session.ActiveCell) && hits.Count > 0)
        {
            session.FindNext(SearchText, Options());
            _editor.ScrollIntoView();
        }

        UpdateCount();
    }

    protected override void UpdateCount()
    {
        if (SearchText is not { } text || _editor is null)
        {
            SetCount("");
            return;
        }

        var session = _editor.Session;
        var hits = session.FindAll(text, Options()).ToList();
        SetCount(CountOf(hits.Count, hits.FindIndex(hit => hit.Sheet == session.ActiveSheet && hit.Cell == session.ActiveCell)));
    }
}
