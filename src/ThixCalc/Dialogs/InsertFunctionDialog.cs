using MatDesktop;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using ThixCalc.Core.Functions;
using ThixCalc.Core.Globalization;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Dialogs;

namespace ThixCalc.Dialogs;

/// <summary>
/// Funktion einfügen (fx, Umschalt+F3), like Excel's: a search over names and descriptions, the categories (Zuletzt
/// verwendet first, Alle), the list of functions, and for the chosen one its syntax with the argument names and what it does.
/// OK (or a double click) puts "=NAME(" into the cell; the argument tip then names each argument while it is typed.
/// </summary>
public sealed class InsertFunctionDialog : OfficeDialog
{
    private static string Recent => T("Zuletzt verwendet", "Most Recently Used");
    private static string All => T("Alle", "All");
    private static readonly List<string> RecentNames = ["SUM", "AVERAGE", "IF", "VLOOKUP", "COUNTIF", "SUMIF", "MAX", "MIN"];

    private readonly CalcLocale _locale;
    private readonly TextBox _search = new() { Watermark = T("Beschreiben Sie, was Sie tun möchten, oder geben Sie einen Namen ein", "Type a description of what you want to do, or enter a name") };
    private readonly ComboBox _category = new() { MinWidth = 260 };
    private readonly ListBox _functions = new() { Height = 220 };
    private readonly TextBlock _signature = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _description = new() { TextWrapping = TextWrapping.Wrap };
    private IReadOnlyList<FunctionInfo> _shown = [];

    private InsertFunctionDialog(CalcLocale locale)
        : base(T("Funktion einfügen", "Insert Function"), 560)
    {
        _locale = locale;
        AutomationProperties.SetName(_search, T("Funktion suchen", "Search for a function"));
        AutomationProperties.SetName(_functions, T("Funktion auswählen", "Select a function"));
        AutomationProperties.SetName(_category, T("Kategorie", "Category"));
        _category.ItemsSource = new[] { Recent, All }.Concat(FunctionHelp.Categories.Select(entry => entry.Name)).ToList();
        _category.SelectedIndex = 0;
        _category.SelectionChanged += (_, _) => ShowCategory();
        _search.TextChanged += (_, _) => ShowSearch();
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down)
            {
                _functions.Focus();
                _functions.SelectedIndex = Math.Max(0, _functions.SelectedIndex);
                e.Handled = true;
            }
        };
        _functions.SelectionChanged += (_, _) => ShowHelp();
        _functions.DoubleTapped += (_, _) => Confirm();
        _description.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        SetBody(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Field(T("Funktion suchen", "Search for a function"), _search),
                Field(T("Kategorie auswählen", "Select a category"), _category),
                Field(T("Funktion auswählen", "Select a function"), _functions),
                _signature,
                _description,
            },
        });
        ShowCategory();
        Opened += (_, _) => _search.Focus();
    }

    /// <summary>The chosen function (after OK).</summary>
    public FunctionInfo? Chosen { get; private set; }

    public TextBox SearchBox => _search;

    public ListBox Functions => _functions;

    public ComboBox Category => _category;

    public static async Task<FunctionInfo?> ShowAsync(Window owner, CalcLocale locale)
    {
        var dialog = new InsertFunctionDialog(locale);
        return await dialog.ShowAsync(owner) ? dialog.Chosen : null;
    }

    /// <summary>The dialog for the snapshots and tests (not shown).</summary>
    internal static InsertFunctionDialog Create(CalcLocale locale) => new(locale);

    private void ShowCategory()
    {
        var name = _category.SelectedItem as string ?? Recent;
        _shown = name == Recent
            ? RecentNames.Select(canonical => FunctionHelp.Find(canonical, CalcLocale.Invariant)).OfType<FunctionInfo>().Select(info => FunctionHelp.Find(info.Canonical, CalcLocale.Invariant) is { } found ? Localized(found) : info).ToList()
            : name == All
                ? FunctionHelp.All(_locale)
                : FunctionHelp.All(_locale).Where(info => FunctionHelp.CategoryName(info.Category) == name).ToList();
        ShowFunctions();
    }

    private FunctionInfo Localized(FunctionInfo info) => FunctionHelp.Find(_locale.FunctionName(info.Canonical), _locale) ?? info;

    private void ShowSearch()
    {
        if (string.IsNullOrWhiteSpace(_search.Text))
        {
            ShowCategory();
            return;
        }

        _shown = FunctionHelp.Search(_search.Text, _locale);
        ShowFunctions();
    }

    private void ShowFunctions()
    {
        _functions.ItemsSource = _shown.Select(info => info.Name).ToList();
        _functions.SelectedIndex = _shown.Count > 0 ? 0 : -1;
        ShowHelp();
    }

    private void ShowHelp()
    {
        if (_functions.SelectedIndex < 0 || _functions.SelectedIndex >= _shown.Count)
        {
            _signature.Text = _search.Text is { Length: > 0 } ? T("Keine Funktion gefunden.", "No function found.") : string.Empty;
            _description.Text = string.Empty;
            return;
        }

        var info = _shown[_functions.SelectedIndex];
        _signature.Text = info.Signature(_locale);
        _description.Text = info.Description;
    }

    protected override bool Apply()
    {
        if (_functions.SelectedIndex < 0 || _functions.SelectedIndex >= _shown.Count)
        {
            return false;
        }

        Chosen = _shown[_functions.SelectedIndex];
        RecentNames.Remove(Chosen.Canonical);
        RecentNames.Insert(0, Chosen.Canonical);
        return true;
    }
}
