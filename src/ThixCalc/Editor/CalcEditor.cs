using MatDesktop;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using ThixCalc.Core.Documents;
using ThixCalc.Core.Editing;
using ThixCalc.Core.Formats;
using ThixCalc.Core.Formats.Ods;
using ThixCalc.Core.Formatting;
using ThixCalc.Core.Formulas;
using ThixCalc.Core.Functions;
using ThixCalc.Core.Layout;
using ThixCalc.Core.Model;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;

namespace ThixCalc.Editor;

/// <summary>
/// ThixCalc's editor of one <see cref="CalcDocument"/> in a window, from top to bottom: the formula bar (<see cref="FormulaBar"/>),
/// the grid (<see cref="GridSurface"/>) with its scrollbars and the field over an edited cell, the sheet tabs
/// (<see cref="SheetTabBar"/>) beside the horizontal scrollbar. The status bar shows the mode (Bereit, Eingeben, Bearbeiten,
/// Zeigen) and the selection's Mittelwert, Anzahl and Summe. Everything that changes the workbook goes through the session;
/// the views follow its events (the ribbon once per dispatcher round, however many changes came).
/// </summary>
public sealed class CalcEditor : OfficeEditor
{
    public const string ModeItem = "mode";
    public const string AverageItem = "average";
    public const string CountItem = "count";
    public const string SumItem = "sum";
    public const string NumericCountItem = "numericCount";
    public const string MinimumItem = "minimum";
    public const string MaximumItem = "maximum";

    /// <summary>The aggregates the status bar can show, in Excel's order (its context menu chooses).</summary>
    public static IReadOnlyList<(string Id, string Label)> Aggregates =>
    [
        (AverageItem, T("Mittelwert", "Average")), (CountItem, T("Anzahl", "Count")), (NumericCountItem, T("Numerische Anzahl", "Numerical Count")), (MinimumItem, T("Minimum", "Minimum")), (MaximumItem, T("Maximum", "Maximum")), (SumItem, T("Summe", "Sum")),
    ];

    private readonly OfficeWindow _window;
    private readonly Grid _view;
    private readonly Canvas _overlay = new();
    private readonly ScrollBar _vertical = new() { Orientation = Orientation.Vertical, AllowAutoHide = false };
    private readonly ScrollBar _horizontal = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false };
    private readonly Dictionary<Worksheet, SheetLayout> _layouts = [];
    private readonly FormulaAssist _assist;
    private readonly Button _listButton = new() { Content = new MatDesktop.MatIcon { Icon = "chevron-down", Size = 12 }, Width = 18, Padding = new Thickness(0), IsVisible = false, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
    private bool _statePending;
    private bool _syncingBars;
    private int _shownSheet = -1;

    public CalcEditor(OfficeWindow window, CalcDocument document)
    {
        _window = window;
        Document = document;
        Metrics = new GridMetrics(CalcFonts.Grid, document.Workbook, document.Locale);
        Surface = new GridSurface(this);
        Avalonia.Automation.AutomationProperties.SetName(Surface, T("Tabelle", "Sheet"));

        var cellBox = new FormulaTextBox { GrowsWithText = true };
        cellBox.FieldBackground = new Avalonia.Media.SolidColorBrush(GridPalette.SheetColor);
        Avalonia.Automation.AutomationProperties.SetName(cellBox, T("Zelle bearbeiten", "Edit cell"));
        var barBox = new FormulaTextBox();
        Editing = new CellEditing(this, cellBox, barBox);
        Editing.Changed += (_, _) => OnEditingChanged();
        FormulaBar = new FormulaBar(this, barBox);
        Tabs = new SheetTabBar(this);
        _assist = new FormulaAssist(this) { IsVisible = false };
        _overlay.Children.Add(cellBox);
        _overlay.Children.Add(_assist);
        _listButton.Click += (_, _) => ShowValidationList();
        Avalonia.Automation.AutomationProperties.SetName(_listButton, T("Auswahlliste", "Drop-down list"));
        _overlay.Children.Add(_listButton);

        var gridArea = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("*") };
        var host = new Panel { Children = { Surface, _overlay }, ClipToBounds = true };
        Grid.SetColumn(_vertical, 1);
        gridArea.Children.Add(host);
        gridArea.Children.Add(_vertical);

        var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*,Auto") };
        bottom.Use(Panel.BackgroundProperty, "Mat.Bg");
        Grid.SetColumn(_horizontal, 1);
        _horizontal.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        bottom.Children.Add(Tabs);
        bottom.Children.Add(_horizontal);

        FindBar = new CalcFindBar(this) { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Margin = new Thickness(0, 10, 26, 0), IsVisible = false };
        Grid.SetRow(FindBar, 1);
        Grid.SetRow(gridArea, 1);
        Grid.SetRow(bottom, 2);
        _view = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { FormulaBar, gridArea, bottom, FindBar } };
        _view.Use(Panel.BackgroundProperty, "Mat.Surface");
        _fieldList = new PivotFieldList(this) { IsVisible = false };
        Grid.SetColumn(_fieldList, 1);
        _root = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _view, _fieldList } };

        Surface.ScrollChanged += (_, _) => SyncScrollBars();
        _vertical.Scroll += (_, _) => OnScrollBar();
        _horizontal.Scroll += (_, _) => OnScrollBar();
        _view.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        _view.ActualThemeVariantChanged += (_, _) => Surface.InvalidateGrid();

        Attach();
        document.ContentReplaced += OnContentReplaced;
        window.StatusBar.View.ContextMenu = StatusMenu();
        AskAboutCsv();
        Zoom = Session.ActiveSheet.View.Zoom;
    }

    public CalcDocument Document { get; }

    public EditingSession Session => Document.Session;

    public GridMetrics Metrics { get; private set; }

    internal GridSurface Surface { get; }

    internal CellEditing Editing { get; }

    internal FormulaBar FormulaBar { get; }

    internal SheetTabBar Tabs { get; }

    internal CalcFindBar FindBar { get; }

    internal OfficeWindow Window => _window;

    public override Control View => _root;

    private readonly Grid _root;
    private readonly PivotFieldList _fieldList;

    /// <summary>The PivotTable field list (tests).</summary>
    internal PivotFieldList FieldList => _fieldList;

    /// <summary>Whether the field list shows while the active cell is in a PivotTable (PivotTable-Analyse › Feldliste).</summary>
    public bool FieldListVisible { get; private set; } = true;

    public const string PivotAnalyzeTab = "pivotAnalyze";
    public const string PivotDesignTab = "pivotDesign";

    public void ShowFieldList(bool visible)
    {
        FieldListVisible = visible;
        ScheduleState();
    }

    /// <summary>The source field of the active PivotTable cell (a row/column/filter label), or null.</summary>
    public int? ActivePivotField()
    {
        if (Session.ActivePivot is not { } pivot || Session.ActiveSheet.OutputOf(pivot) is not { } output)
        {
            return null;
        }

        if (output.Cells.TryGetValue(Session.ActiveCell, out var cell) && cell.Field >= 0)
        {
            return cell.Field;
        }

        var header = output.FilterButtons.FindIndex(button => button.Cell == Session.ActiveCell);
        return header >= 0 ? output.FilterButtons[header].Field : null;
    }

    /// <summary>The value field of the active PivotTable value cell, or null.</summary>
    public int? ActivePivotValue() =>
        Session.ActivePivot is { } pivot && Session.ActiveSheet.OutputOf(pivot)?.EntryAt(Session.ActiveCell) is { } entry ? entry.DataField : null;

    /// <summary>The first row field of the active PivotTable (sorting by a value sorts it), or null.</summary>
    public int? ActivePivotRowField() => Session.ActivePivot?.RowFields.FirstOrDefault(field => field >= 0, -1) is { } field && field >= 0 ? field : null;

    public Task ValueFieldSettingsAsync(int index) =>
        Session.ActivePivot is { } pivot ? Dialogs.ValueFieldSettingsDialog.ShowAsync(_window, this, pivot, index) : Task.CompletedTask;

    public Task FieldSettingsAsync(int field) =>
        Session.ActivePivot is { } pivot ? Dialogs.FieldSettingsDialog.ShowAsync(_window, this, pivot, field) : Task.CompletedTask;

    public Task ActiveFieldSettingsAsync() => ActivePivotField() is { } field ? FieldSettingsAsync(field) : Task.CompletedTask;

    public Task ActiveValueSettingsAsync() => ActivePivotValue() is { } index ? ValueFieldSettingsAsync(index) : Task.CompletedTask;

    /// <summary>The colour Schriftfarbe's button applies (the last one chosen; null = Automatisch).</summary>
    public string? FontColor { get; set; } = GridPalette.DefaultFontColor;

    /// <summary>The colour Füllfarbe's button applies (the last one chosen; null = Keine Füllung).</summary>
    public string? FillColor { get; set; } = GridPalette.DefaultFillColor;

    /// <summary>Which aggregates the status bar shows (its context menu; Excel's default: Mittelwert, Anzahl, Summe).</summary>
    public HashSet<string> StatusAggregates { get; } = [AverageItem, CountItem, SumItem];

    /// <summary>The active sheet's pages as printed ("Speichern unter" › PDF, "Als PDF speichern").</summary>
    public override PdfSource Pdf => new(() => ThixCalc.Pages.CalcPages.DisplayLists(this, 0, _window.Document.Title, out _), CalcFonts.Skia);

    public override string? OpeningWarning
    {
        get
        {
            var workbook = Document.Workbook;
            var notes = workbook.UnsupportedContent.Select(note => "• " + note).ToList();
            var macros = workbook.HasMacros ? T("Diese Arbeitsmappe enthält Makros. Makros werden nicht ausgeführt, bleiben aber erhalten.", "This workbook contains macros. Macros are not run, but they are kept.") : null;
            if (notes.Count == 0)
            {
                return macros;
            }

            if (Document.LoadedFormat == WorkbookFileFormat.Ods)
            {
                return T("Diese OpenDocument-Tabelle enthält Inhalte, die ThixCalc nicht übernimmt. Sie werden nicht angezeigt und sind nach dem Speichern nicht mehr enthalten:", "This OpenDocument spreadsheet contains content that ThixCalc does not take over. It is not shown and is gone after saving:") + $"{Environment.NewLine}{string.Join(Environment.NewLine, notes)}";
            }

            var text = T("Diese Arbeitsmappe enthält Inhalte, die ThixCalc noch nicht anzeigt oder bearbeitet. Sie bleiben beim Speichern als Excel-Arbeitsmappe erhalten:", "This workbook contains content that ThixCalc does not show or edit yet. It is kept when you save as an Excel workbook:") + $"{Environment.NewLine}{string.Join(Environment.NewLine, notes)}";
            return macros is null ? text : macros + Environment.NewLine + text;
        }
    }

    /// <summary>The layout of a sheet (cached per sheet; the column widths per zoom).</summary>
    public SheetLayout LayoutOf(Worksheet sheet)
    {
        if (!_layouts.TryGetValue(sheet, out var layout))
        {
            layout = new SheetLayout(sheet, Metrics);
            _layouts[sheet] = layout;
        }

        return layout;
    }

    public override void FocusDocument()
    {
        if (Editing.IsEditing && Editing.IsInFormulaBar)
        {
            FormulaBar.Field.Focus();
            return;
        }

        Surface.Focus();
    }

    /// <summary>Scrolls the active cell (or <paramref name="cell"/>) into view.</summary>
    public void ScrollIntoView(CellAddress? cell = null) => Surface.ScrollIntoView(cell ?? Session.ActiveCell);

    public override void RequestZoomLevel() => _ = Dialogs.ZoomDialog.ShowAsync(_window, this);

    protected override void OnZoomChanged(double zoom)
    {
        Surface.UpdateScale(zoom);
        if (Session.ActiveSheet.View.Zoom != (int)zoom)
        {
            Session.SetZoom((int)zoom);
        }

        Editing.PositionCellBox();
    }

    /// <summary>"Auswahl": the zoom that fits the selection into the window.</summary>
    public void ZoomToSelection()
    {
        var layout = LayoutOf(Session.ActiveSheet);
        var range = Session.Selection;
        var width = layout.ColumnLeft(range.LastColumn + 1, 1) - layout.ColumnLeft(range.FirstColumn, 1);
        var height = layout.RowTop(range.LastRow + 1, 1) - layout.RowTop(range.FirstRow, 1);
        var viewport = Surface.Viewport();
        var scaling = Surface.Scale / (Zoom / 100);
        var available = (viewport.Width / scaling - viewport.HeaderWidth / scaling - 20, viewport.Height / scaling - viewport.HeaderHeight / scaling - 20);
        Zoom = Math.Floor(Math.Min(available.Item1 / Math.Max(1, width), available.Item2 / Math.Max(1, height)) * 100);
        Session.ScrollTo(range.First);
        Surface.ResetSheet();
    }

    public override void UpdateStatus(OfficeStatusBar statusBar)
    {
        statusBar.SetItem(ModeItem, Editing.ModeText);
        var statistics = Session.Statistics;
        var many = Session.SelectedRanges.Count > 1 || !Session.Selection.IsSingleCell;
        var format = Session.ActiveStyle.NumberFormat;
        string Number(double value) => NumberFormatter.Format(CellValue.FromNumber(value), NumberFormat.Parse(format).IsText ? "General" : format, Session.Locale, Session.Workbook.Date1904).Text;
        void Item(string id, string? text)
        {
            if (text is null || !StatusAggregates.Contains(id))
            {
                statusBar.RemoveItem(id);
            }
            else
            {
                statusBar.SetItem(id, text, StatusBarSide.Right);
            }
        }

        var showsNumbers = many && statistics.NumericCount > 0;
        Item(AverageItem, showsNumbers && statistics.Average is { } average ? F("Mittelwert: {0}", "Average: {0}", Number(average)) : null);
        Item(CountItem, many && statistics.Count > 1 ? F("Anzahl: {0}", "Count: {0}", statistics.Count.ToString(CultureInfo.CurrentCulture)) : null);
        Item(NumericCountItem, showsNumbers ? F("Numerische Anzahl: {0}", "Numerical Count: {0}", statistics.NumericCount.ToString(CultureInfo.CurrentCulture)) : null);
        Item(MinimumItem, showsNumbers && statistics.Minimum is { } minimum ? F("Minimum: {0}", "Minimum: {0}", Number(minimum)) : null);
        Item(MaximumItem, showsNumbers && statistics.Maximum is { } maximum ? F("Maximum: {0}", "Maximum: {0}", Number(maximum)) : null);
        Item(SumItem, showsNumbers ? F("Summe: {0}", "Sum: {0}", Number(statistics.Sum)) : null);
    }

    public override void Detach()
    {
        Session.CellsChanged -= OnCellsChanged;
        Session.SelectionChanged -= OnSelectionChanged;
        Session.StateChanged -= OnStateChanged;
        Document.ContentReplaced -= OnContentReplaced;
    }

    /// <summary>The status bar's menu (Excel's "Statusleiste anpassen"): which aggregates of the selection show.</summary>
    private ContextMenu StatusMenu()
    {
        var menu = new ContextMenu();
        foreach (var (id, label) in Aggregates)
        {
            var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.CheckBox, IsChecked = StatusAggregates.Contains(id) };
            item.Click += (_, _) =>
            {
                if (!StatusAggregates.Remove(id))
                {
                    StatusAggregates.Add(id);
                }

                item.IsChecked = StatusAggregates.Contains(id);
                UpdateStatus(_window.StatusBar);
            };
            menu.Items.Add(item);
        }

        return menu;
    }

    private bool _csvConfirmed;

    /// <summary>What the user agreed to leave out of an .ods file (asked again when more would be lost).</summary>
    private IReadOnlyList<string> _odsConfirmed = [];

    /// <summary>
    /// Before a save: the input of a cell ends; CSV is confirmed once (it keeps only the active sheet's values), and a workbook
    /// with macros saved as .xlsx is warned that the macros stay behind (Excel's question), and .ods names what it cannot hold.
    /// </summary>
    public override async Task<bool> ConfirmSaveAsync(string path)
    {
        if (!Editing.Commit())
        {
            return false;
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        var workbook = Document.Workbook;
        if (extension == ".csv" && !_csvConfirmed && (workbook.Sheets.Count > 1 || workbook.Sheets.Any(sheet => sheet.GetCells().Any(entry => entry.Cell.HasFormula || entry.Cell.StyleId != 0))))
        {
            var keep = await QuestionDialog.AskAsync(_window, T("Als CSV speichern", "Save as CSV"),
                F("Eine CSV-Datei enthält nur das aktive Blatt „{0}“ und nur dessen Werte. Formeln, Formate und weitere Blätter gehen in dieser Datei verloren. Möchten Sie im CSV-Format speichern?", "A CSV file holds only the active sheet “{0}” and only its values. Formulas, formats and other sheets are lost in this file. Do you want to save in CSV format?", Session.ActiveSheet.Name),
                new DialogChoice(T("Als CSV speichern", "Save as CSV"), "save", "MatButton.Primary", IsDefault: true),
                new DialogChoice(T("Abbrechen", "Cancel"), "x", IsCancel: true));
            if (keep != 0)
            {
                return false;
            }

            _csvConfirmed = true;
        }

        if (extension == ".ods" && OdsWriter.Losses(workbook) is { Count: > 0 } losses && losses.Except(_odsConfirmed).Any())
        {
            var lost = string.Join(Environment.NewLine, losses.Select(loss => "• " + loss));
            var keep = await QuestionDialog.AskAsync(_window, T("Als OpenDocument speichern", "Save as OpenDocument"),
                T("Diese Arbeitsmappe enthält Inhalte, die eine OpenDocument-Tabelle in ThixCalc nicht aufnehmen kann. Sie sind in der .ods-Datei nicht enthalten:", "This workbook contains content that an OpenDocument spreadsheet in ThixCalc cannot hold. It is not included in the .ods file:")
                    + $"{Environment.NewLine}{lost}{Environment.NewLine}{Environment.NewLine}" + T("Möchten Sie trotzdem als OpenDocument speichern?", "Do you want to save as OpenDocument anyway?"),
                new DialogChoice(T("Als OpenDocument speichern", "Save as OpenDocument"), "save", "MatButton.Primary", IsDefault: true),
                new DialogChoice(T("Abbrechen", "Cancel"), "x", IsCancel: true));
            if (keep != 0)
            {
                return false;
            }

            _odsConfirmed = losses;
        }

        if (extension == ".xlsx" && workbook.HasMacros)
        {
            var save = await QuestionDialog.AskAsync(_window, T("Makros gehen verloren", "Macros will be lost"),
                T("Diese Arbeitsmappe enthält Makros. Eine .xlsx-Datei kann sie nicht speichern – wählen Sie „Excel-Arbeitsmappe mit Makros (.xlsm)“, um sie zu behalten.", "This workbook contains macros. An .xlsx file cannot save them – choose “Excel Macro-Enabled Workbook (.xlsm)” to keep them."),
                new DialogChoice(T("Ohne Makros speichern", "Save without Macros"), "save", "MatButton.Primary"),
                new DialogChoice(T("Abbrechen", "Cancel"), "x", IsDefault: true, IsCancel: true));
            return save == 0;
        }

        return true;
    }

    /// <summary>A CSV file whose separator or encoding was a guess: the Textimport shows once it is open.</summary>
    private void AskAboutCsv()
    {
        if (Document.CsvDetection is { IsAmbiguous: true } && !_csvAsked)
        {
            _csvAsked = true;
            Dispatcher.UIThread.Post(() => _ = Dialogs.CsvImportDialog.ShowAsync(_window, Document), DispatcherPriority.Background);
        }
    }

    private bool _csvAsked;

    /// <summary>Strg+Klick on a link: a web or mail address opens in the system (only http, https, mailto), a place of the workbook is selected.</summary>
    public async Task OpenLinkAsync(Hyperlink link)
    {
        if (link.Location is { Length: > 0 } location && link.Target is null)
        {
            await RunAsync(T("Link", "Link"), () => GoTo(location));
            return;
        }

        await OfficeWindow.RunAsync(_window, T("Link öffnen", "Open Link"), () =>
        {
            Ui.OpenExternal(ThixOffice.Core.Business.LinkService.Normalize(link.Target));
            return Task.FromResult(true);
        });
    }

    /// <summary>The arrow of a list validation beside the active cell (Excel's in-cell drop-down), or hidden.</summary>
    private void PlaceListButton()
    {
        var sheet = Session.ActiveSheet;
        var cell = Session.ActiveCell;
        var rule = Editing.IsEditing ? null : Validation.RuleAt(sheet, cell);
        if (rule is not { Type: ValidationType.List, ShowDropDown: true } || Surface.Bounds.Width <= 0)
        {
            _listButton.IsVisible = false;
            return;
        }

        var viewport = Surface.Viewport();
        var rect = viewport.CellRect(cell);
        var scaling = Surface.Scale / (Zoom / 100);
        _listButton.Height = Math.Max(14, rect.Height / scaling);
        Canvas.SetLeft(_listButton, rect.Right / scaling + 1);
        Canvas.SetTop(_listButton, rect.Y / scaling);
        _listButton.IsVisible = rect.Right / scaling + 20 < Surface.Bounds.Width && rect.Y >= viewport.ScrollTop;
    }

    /// <summary>The entries of the list validation (Alt+Pfeil unten in Excel): a choice is entered into the cell.</summary>
    internal void ShowValidationList()
    {
        var sheet = Session.ActiveSheet;
        if (Validation.RuleAt(sheet, Session.ActiveCell) is not { Type: ValidationType.List } rule)
        {
            return;
        }

        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var value in Validation.ListEntries(sheet, Session.ActiveCell, rule))
        {
            var text = NumberFormatter.Format(value, "General", Session.Locale, Session.Workbook.Date1904).Text;
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => _ = RunAsync(T("Eingabe", "Typing"), () => Session.EnterInput(text));
            flyout.Items.Add(item);
        }

        flyout.ShowAt(_listButton.IsVisible ? _listButton : Surface);
    }

    // ===== Running =====

    /// <summary>Runs a session command; a refusal of the core (BusinessException) is shown as a message. False when refused.</summary>
    public Task<bool> RunAsync(string label, Action action) => OfficeWindow.RunAsync(_window, label, () =>
    {
        action();
        return Task.FromResult(true);
    });

    /// <summary>Namenfeld / Gehe zu: a cell, a range, "Tabelle2!B4", a defined name; a new valid name is defined for the selection.</summary>
    public void GoTo(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        var workbook = Session.Workbook;
        var sheetName = (string?)null;
        var target = text;
        var bang = text.LastIndexOf('!');
        if (bang > 0)
        {
            sheetName = text[..bang].Trim('\'');
            target = text[(bang + 1)..];
        }

        if (CellRange.TryParse(target) is { } range)
        {
            if (sheetName is not null)
            {
                var sheet = workbook.FindSheet(sheetName) ?? throw new BusinessException(F("Das Blatt „{0}“ gibt es nicht.", "The sheet “{0}” does not exist.", sheetName));
                Session.ActivateSheet(sheet.Index);
            }

            Session.Select(range);
            ScrollIntoView(range.First);
            return;
        }

        var name = workbook.Names.FirstOrDefault(candidate => string.Equals(candidate.Name, text, StringComparison.OrdinalIgnoreCase) && !candidate.IsBuiltIn);
        if (name is not null)
        {
            var refersTo = Session.NameFormulaText(name).TrimStart('=');
            GoTo(refersTo.Replace("$", "", StringComparison.Ordinal));
            return;
        }

        // Excel: a new name in the Namenfeld defines it for the selection.
        var selection = Session.Selection;
        var reference = "=" + Core.Formulas.FormulaTokens.QuoteSheet(Session.ActiveSheet.Name) + "!" + Absolute(selection);
        Session.DefineName(text, reference);
    }

    private static string Absolute(CellRange range) => range.IsSingleCell
        ? $"${A1.ColumnName(range.FirstColumn)}${range.FirstRow + 1}"
        : $"${A1.ColumnName(range.FirstColumn)}${range.FirstRow + 1}:${A1.ColumnName(range.LastColumn)}${range.LastRow + 1}";

    /// <summary>Löschen of a sheet: asks first when it has content (it cannot be undone in Excel; here it can, but the question stays).</summary>
    public async Task DeleteSheetAsync(int index)
    {
        var sheet = Session.Workbook.Sheets[index];
        if (sheet.CellCount > 0 && !await QuestionDialog.ConfirmAsync(_window, T("Blatt löschen", "Delete Sheet"), F("Das Blatt „{0}“ enthält Daten. Möchten Sie es löschen?", "The sheet “{0}” contains data. Do you want to delete it?", sheet.Name), T("Löschen", "Delete"), isDestructive: true))
        {
            return;
        }

        await RunAsync(T("Blatt löschen", "Delete Sheet"), () => Session.DeleteSheet(index));
    }

    /// <summary>Verschieben oder kopieren: before which sheet, a copy or not.</summary>
    public async Task MoveOrCopySheetAsync(int index)
    {
        if (await Dialogs.MoveSheetDialog.ShowAsync(_window, this, index) is not { } choice)
        {
            return;
        }

        await RunAsync(choice.Copy ? T("Blatt kopieren", "Copy Sheet") : T("Blatt verschieben", "Move Sheet"), () =>
        {
            if (choice.Copy)
            {
                Session.CopySheet(index, choice.Before);
            }
            else
            {
                Session.MoveSheet(index, choice.Before > index ? choice.Before - 1 : choice.Before);
            }
        });
    }

    /// <summary>
    /// fx / Formeln › Funktion einfügen (Umschalt+F3), like Excel: a cell that holds one function call opens Funktionsargumente
    /// on it; otherwise Funktion einfügen, then Funktionsargumente for the chosen function.
    /// </summary>
    public async Task InsertFunctionAsync()
    {
        if (!Editing.IsEditing && Session.FormulaBarText is { } current
            && FunctionCallText.Split(current, Session.Locale) is { } call && FunctionHelp.Find(call.Name, Session.Locale) is { } existing)
        {
            await EditFunctionAsync(existing, call.Arguments);
            return;
        }

        if (await Dialogs.InsertFunctionDialog.ShowAsync(_window, Session.Locale) is { } chosen)
        {
            await EditFunctionAsync(chosen, []);
        }
    }

    /// <summary>Puts text at the caret of the formula being typed (a new one starts with "="): Namen einfügen, In Formel verwenden.</summary>
    public void InsertIntoFormula(string text)
    {
        if (!Editing.IsEditing)
        {
            Editing.Begin(EditStart.Typing);
        }

        var box = Editing.IsInFormulaBar ? Editing.BarBox : Editing.CellBox;
        if (!box.Text.StartsWith('='))
        {
            box.SetText("=", 1);
        }

        box.InsertText(text);
        FocusDocument();
    }

    /// <summary>A function of the library menus or the search: Funktionsargumente for it.</summary>
    public Task InsertFunctionByNameAsync(string name) =>
        FunctionHelp.Find(name, Session.Locale) is { } function ? EditFunctionAsync(function, []) : Task.CompletedTask;

    /// <summary>
    /// Funktionsargumente; OK puts the call into the cell: at the caret when a formula is being typed (it stays open), else as the
    /// active cell's whole formula (entered like typed input).
    /// </summary>
    private async Task EditFunctionAsync(FunctionInfo function, IReadOnlyList<string> arguments)
    {
        if (await Dialogs.FunctionArgumentsDialog.ShowAsync(_window, Session, function, arguments) is not { } call)
        {
            FocusDocument();
            return;
        }

        if (Editing.IsEditing)
        {
            var box = Editing.IsInFormulaBar ? Editing.BarBox : Editing.CellBox;
            if (!box.Text.StartsWith('='))
            {
                box.SetText("=", 1);
            }

            box.InsertText(call);
            FocusDocument();
            return;
        }

        await RunAsync(T("Eingabe", "Typing"), () => Session.EnterInput("=" + call));
        FocusDocument();
    }

    /// <summary>The context menu of the grid for what was right-clicked (cells, row headers, column headers).</summary>
    internal ContextMenu ContextMenuFor(HitKind kind) =>
        kind == HitKind.Cell && Session.ActivePivot is not null ? CalcContextMenus.ForPivot(_window) : CalcContextMenus.For(_window, kind);

    /// <summary>Kopieren, Ausschneiden, Einfügen.</summary>
    internal CalcClipboard Clipboard => _clipboard ??= new CalcClipboard(this);

    private CalcClipboard? _clipboard;
    private CellStyle? _painted;

    /// <summary>True while Format übertragen waits for the selection that gets the format.</summary>
    public bool IsPainting => _painted is not null;

    /// <summary>Format übertragen: takes the active cell's format; the next selection made with the mouse gets it.</summary>
    public void ToggleFormatPainter()
    {
        _painted = _painted is null ? Session.ActiveStyle : null;
        ScheduleState();
    }

    /// <summary>The mouse finished a selection: Format übertragen applies its format there.</summary>
    internal void OnPointerSelection()
    {
        if (_painted is not { } style)
        {
            return;
        }

        _painted = null;
        _ = RunAsync(T("Format übertragen", "Format Painter"), () => Session.ApplyStyle(_ => style, T("Format übertragen", "Format Painter")));
    }

    /// <summary>AutoSumme: on one cell the proposed formula to confirm (Excel's way), on a range the totals below it.</summary>
    public void AutoSum(string function)
    {
        if (!Editing.Commit())
        {
            return;
        }

        if (Session.Selection.IsSingleCell && Session.SelectedRanges.Count <= 1)
        {
            var formula = Session.AutoSumFormula(function);
            Editing.Begin(EditStart.Typing);
            Editing.CellBox.InsertText(formula);
            var open = formula.IndexOf('(') + 1;
            Editing.CellBox.Select(open, formula.Length - 1);
            return;
        }

        _ = RunAsync(T("AutoSumme", "AutoSum"), () => Session.AutoSum(function));
    }

    // ===== Charts =====

    /// <summary>Excel's size of a new chart: 5 × 3 inches.</summary>
    private const double NewChartWidth = 360;
    private const double NewChartHeight = 216;

    /// <summary>
    /// Einfügen › Diagramm: a chart of the selection (a single cell: its region) right of the data, selected and in view, the
    /// tab Diagrammentwurf open.
    /// </summary>
    public Task InsertChartAsync(ThixOffice.Charts.ChartTemplate template) => RunAsync(T("Diagramm einfügen", "Insert Chart"), () =>
    {
        if (!Editing.Commit())
        {
            return;
        }

        var sheet = Session.ActiveSheet;
        var data = Session.Selection.IsSingleCell ? Navigation.CurrentRegion(sheet, Session.ActiveCell) : Session.Selection;
        var layout = LayoutOf(sheet);
        var corner = new CellAddress(Math.Clamp(data.FirstRow, 0, SheetLimits.LastRow), Math.Clamp(data.IsWholeRows ? 1 : data.LastColumn + 2, 0, SheetLimits.LastColumn - 10));
        var anchor = ChartLayer.AnchorAt(layout, corner, NewChartWidth, NewChartHeight);
        var entry = Session.InsertChart(template, anchor, Session.Selection.IsSingleCell ? null : Session.Selection);
        Surface.ScrollIntoView(entry.Anchor.From);
        _window.RibbonDefinition.ShowContext(CalcChartCommands.Context);
        _window.Ribbon.SelectTab(ChartDesignTab);
    });

    /// <summary>The id of the contextual tab Diagrammentwurf.</summary>
    public const string ChartDesignTab = "chartDesign";

    /// <summary>A chart's size in points (at 100 %).</summary>
    public (double Width, double Height) ChartSize(SheetChart chart)
    {
        var rect = ChartLayer.SheetRect(LayoutOf(Session.ActiveSheet), chart.Anchor, 1);
        return (rect.Width / ChartLayer.PixelsPerPoint, rect.Height / ChartLayer.PixelsPerPoint);
    }

    /// <summary>Format › Höhe / Breite (cm): the chart's top-left corner stays.</summary>
    public void ResizeSelectedChart(string? centimetres, bool height)
    {
        if (Session.SelectedChart is not { } chart
            || !double.TryParse(centimetres, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0)
        {
            return;
        }

        var layout = LayoutOf(Session.ActiveSheet);
        var rect = ChartLayer.SheetRect(layout, chart.Anchor, 1);
        var pixels = Math.Min(value, 500) * CalcChartCommands.PointsPerCentimetre * ChartLayer.PixelsPerPoint;
        rect = height ? rect with { Height = pixels } : rect with { Width = pixels };
        _ = RunAsync(T("Größe", "Size"), () => Session.SetChartAnchor(chart.Id, ChartLayer.AnchorOf(layout, rect, 1), T("Größe ändern", "Resize")));
    }

    /// <summary>Suchen / Ersetzen: the bar at the top right.</summary>
    public void OpenFind(bool replace)
    {
        if (Editing.Commit())
        {
            FindBar.Open(replace);
        }
    }

    /// <summary>Gehe zu (F5): the keyboard into the Namenfeld.</summary>
    public void FocusNameBox()
    {
        if (!Editing.Commit())
        {
            return;
        }

        FormulaBar.IsVisible = true;
        FormulaBar.NameBox.Focus();
        FormulaBar.NameBox.SelectAll();
    }

    /// <summary>Changes the active sheet's view options (Gitternetzlinien, Überschriften, Formeln anzeigen).</summary>
    public void SetView(Func<SheetView, SheetView> change) => Session.ChangeView(change);

    /// <summary>Ansicht › Bearbeitungsleiste.</summary>
    public void ToggleFormulaBar()
    {
        FormulaBar.IsVisible = !FormulaBar.IsVisible;
        ScheduleState();
    }

    // ===== Events =====

    private void Attach()
    {
        Session.CellsChanged += OnCellsChanged;
        Session.SelectionChanged += OnSelectionChanged;
        Session.StateChanged += OnStateChanged;
        _shownSheet = Session.ActiveSheet.Id;
        Tabs.Refresh();
        FormulaBar.Refresh();
        Editing.BarBox.SetText(Session.FormulaBarText, 0);
    }

    private void OnContentReplaced(object? sender, EventArgs e)
    {
        Metrics = new GridMetrics(CalcFonts.Grid, Document.Workbook, Document.Locale);
        _layouts.Clear();
        Attach();
        Surface.ResetSheet();
        Zoom = Session.ActiveSheet.View.Zoom;
        ScheduleState();
    }

    private void OnCellsChanged(object? sender, WorkbookChangedEventArgs e)
    {
        if (e.StructureChanged)
        {
            foreach (var layout in _layouts.Keys.Where(sheet => sheet.Workbook != Document.Workbook || sheet.Index < 0).ToList())
            {
                _layouts.Remove(layout);
            }
        }

        if (e.SheetsChanged)
        {
            Tabs.Refresh();
        }

        CheckSheet();
        Surface.OnCellsChanged(e);
        ScheduleState();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        CheckSheet();
        Surface.InvalidateGrid();
        if (!Editing.IsEditing)
        {
            Editing.BarBox.SetText(Session.FormulaBarText, 0);
        }

        ScheduleState();
    }

    /// <summary>Another sheet became active (tab, undo, Strg+Bild): its scroll position, zoom, tabs.</summary>
    private void CheckSheet()
    {
        var sheet = Session.ActiveSheet;
        if (sheet.Id == _shownSheet)
        {
            return;
        }

        _shownSheet = sheet.Id;
        Surface.ResetSheet();
        Tabs.Refresh();
        Zoom = sheet.View.Zoom;
        Editing.PositionCellBox();
    }

    private void OnStateChanged(object? sender, EventArgs e) => ScheduleState();

    private void OnEditingChanged()
    {
        Surface.InvalidateVisual();
        _assist.Update();
        ScheduleState();
    }

    /// <summary>The ribbon, the formula bar and the status bar follow the session, once per dispatcher round.</summary>
    internal void ScheduleState()
    {
        if (_statePending)
        {
            return;
        }

        _statePending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _statePending = false;
            if (Session.SelectedChart is not null)
            {
                _window.RibbonDefinition.ShowContext(CalcChartCommands.Context);
            }
            else
            {
                _window.RibbonDefinition.HideContext(CalcChartCommands.Context);
            }

            var pivot = Session.SelectedChart is null ? Session.ActivePivot : null;
            if (pivot is not null)
            {
                _window.RibbonDefinition.ShowContext(CalcPivotCommands.Context);
            }
            else
            {
                _window.RibbonDefinition.HideContext(CalcPivotCommands.Context);
            }

            _fieldList.IsVisible = pivot is not null && FieldListVisible && pivot.Unsupported is null;
            if (_fieldList.IsVisible)
            {
                _fieldList.Show(pivot!);
            }

            if (Session.SelectedChart is null && Session.ActiveTable is not null)
            {
                _window.RibbonDefinition.ShowContext(CalcTableCommands.Context);
            }
            else
            {
                _window.RibbonDefinition.HideContext(CalcTableCommands.Context);
            }

            FormulaBar.Refresh();
            PlaceListButton();
            _window.Commands.Invalidate();
            UpdateStatus(_window.StatusBar);
            SyncScrollBars();
        }, DispatcherPriority.Background);
    }

    // ===== Scrollbars and wheel =====

    private void SyncScrollBars()
    {
        if (Surface.Bounds.Width <= 0)
        {
            return;
        }

        _syncingBars = true;
        var extent = Surface.ScrollExtent();
        var offset = Surface.ScrollOffset;
        var viewport = Surface.Bounds.Size;
        _vertical.Minimum = 0;
        _vertical.Maximum = Math.Max(0, extent.Height - viewport.Height);
        _vertical.ViewportSize = viewport.Height;
        _vertical.SmallChange = 20;
        _vertical.LargeChange = viewport.Height * 0.9;
        _vertical.Value = Math.Min(offset.Y, _vertical.Maximum);
        _horizontal.Minimum = 0;
        _horizontal.Maximum = Math.Max(0, extent.Width - viewport.Width);
        _horizontal.ViewportSize = viewport.Width;
        _horizontal.SmallChange = 40;
        _horizontal.LargeChange = viewport.Width * 0.9;
        _horizontal.Value = Math.Min(offset.X, _horizontal.Maximum);
        _syncingBars = false;
    }

    private void OnScrollBar()
    {
        if (_syncingBars)
        {
            return;
        }

        Surface.ScrollTo(_horizontal.Value, _vertical.Value);
    }

    /// <summary>Strg + mouse wheel zooms in steps of 10 % (⌘ on the Mac).</summary>
    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (!e.KeyModifiers.HasFlag(modifier) || e.Delta.Y == 0)
        {
            return;
        }

        e.Handled = true;
        Zoom = e.Delta.Y > 0 ? Math.Floor(Zoom / 10 + 1) * 10 : Math.Ceiling(Zoom / 10 - 1) * 10;
    }
}
