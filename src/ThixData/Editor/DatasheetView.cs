using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using MatDesktop;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Dialogs;

namespace ThixData.Editor;

/// <summary>
/// The Datenblattansicht of a table or a query: the <see cref="DatasheetGrid"/> with its scroll bars and Access's record bar below
/// (Datensatz: |◀ ◀ "3 von 20" ▶ ▶| ▶*, the filter state, Suchen). Sorting and filtering go through the source's <see cref="RowQuery"/>; the
/// column's menu (the arrow in its heading) sorts, filters by values and by text.
/// </summary>
public sealed class DatasheetView : DockPanel, IObjectView
{
    private readonly DataEditor _editor;
    private readonly ScrollBar _vertical = new() { Orientation = Orientation.Vertical };
    private readonly ScrollBar _horizontal = new() { Orientation = Orientation.Horizontal };
    private readonly TextBox _position = new() { Width = 110, MinHeight = 0, TextAlignment = Avalonia.Media.TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _filterState = new() { MinHeight = 0, Padding = new Thickness(8, 2) };
    private readonly TextBox _search = new() { Width = 160, MinHeight = 0, Watermark = T("Suchen", "Search"), VerticalContentAlignment = VerticalAlignment.Center };
    private bool _scrolling;

    public DatasheetView(DataEditor editor, DatasheetSource source, string objectName, DataObjectKind kind)
    {
        _editor = editor;
        ObjectName = objectName;
        Kind = kind;
        Grid = new DatasheetGrid(source);
        AutomationProperties.SetName(Grid, T("Datenblatt ", "Datasheet ") + objectName);
        Grid.StateChanged += (_, _) => OnStateChanged();
        Grid.ScrollChanged += (_, _) => UpdateScrollBars();
        Grid.Refused += (_, exception) => _editor.Window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        Grid.DeleteRequested += async (_, _) => await DeleteRowsAsync();
        Grid.ColumnMenuRequested += (_, args) => ShowColumnMenu(args.Column, args.Bounds);
        Grid.LinkRequested += (_, address) => OpenLink(address);
        Grid.PointerWheelChanged += (_, e) =>
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                _editor.Zoom += e.Delta.Y > 0 ? 10 : -10;
                e.Handled = true;
            }
        };
        _vertical.Scroll += (_, _) => ScrollFromBars();
        _horizontal.Scroll += (_, _) => ScrollFromBars();
        _vertical.ValueChanged += (_, _) => ScrollFromBars();
        _horizontal.ValueChanged += (_, _) => ScrollFromBars();
        _vertical.AllowAutoHide = false;
        _horizontal.AllowAutoHide = false;

        var bar = RecordBar();
        SetDock(bar, Dock.Bottom);
        Children.Add(bar);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("*,Auto") };
        grid.Children.Add(Grid);
        Avalonia.Controls.Grid.SetColumn(_vertical, 1);
        grid.Children.Add(_vertical);
        Avalonia.Controls.Grid.SetRow(_horizontal, 1);
        grid.Children.Add(_horizontal);
        Children.Add(grid);
        Grid.Scale = editor.Zoom / 100;
        UpdateRecordBar();
    }

    public DatasheetGrid Grid { get; }

    public DatasheetSource Source => Grid.Source;

    public string ObjectName { get; private set; }

    public DataObjectKind Kind { get; }

    public string ViewName => T("Datenblattansicht", "Datasheet View");

    public DataView View => DataView.Datasheet;

    public Control Control => this;

    public TextBox PositionBox => _position;

    public TextBox SearchBox => _search;

    public Button FilterStateButton => _filterState;

    /// <summary>The table shown (null for a query's result).</summary>
    public string? TableName => Source.TableName;

    public bool Leave()
    {
        if (!Grid.CommitEdit())
        {
            return false;
        }

        return !Grid.HasPendingRow || Grid.SavePendingRow();
    }

    public void FocusView() => Grid.Focus();

    public void ApplyZoom(double zoom) => Grid.Scale = zoom / 100;

    public void Renamed(string newName)
    {
        ObjectName = newName;
        if (Source is TableDatasheetSource table)
        {
            table.Rename(newName);
        }
    }

    /// <summary>The session changed: the rows of this table are read again (the current row stays where it is by its rowid).</summary>
    public void Refresh(DataChange change)
    {
        if (Source is not TableDatasheetSource table || _editor.Session.Schema.Table(table.Table) is null)
        {
            return;
        }

        if (change.Kind == DataChangeKind.Rows && change.Table is not null && !string.Equals(change.Table, table.Table, StringComparison.OrdinalIgnoreCase)
            && !_editor.Session.Schema.Relationships.Any(r => string.Equals(r.ForeignTable, table.Table, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var keep = Grid.CurrentRow < Source.Count ? Source.RowId(Grid.CurrentRow) : (long?)null;
        var fields = Source.Fields.Select(f => f.Name).ToList();
        var index = Source.Reload(keep);
        if (!fields.SequenceEqual(Source.Fields.Select(f => f.Name)))
        {
            Grid.SetSource(Source, keepWidths: false);
        }

        Grid.RowsChanged(index);
        UpdateRecordBar();
    }

    // ---------------------------------------------------------------- the record bar

    private Control RecordBar()
    {
        Button Small(string icon, string name, Action action)
        {
            var button = new Button { Content = new MatIcon { Icon = icon, Size = 14 }, Width = 24, Height = 22, MinHeight = 0, Padding = new Thickness(0) }.Themed("MatButton.Ghost");
            AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, name);
            button.Click += (_, _) => action();
            return button;
        }

        _position.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && int.TryParse((_position.Text ?? string.Empty).Split(' ')[0], out var number))
            {
                Grid.SelectCell(Math.Clamp(number - 1, 0, Grid.TotalRows - 1), Grid.CurrentColumn);
                Grid.Focus();
                e.Handled = true;
            }
        };
        AutomationProperties.SetName(_position, T("Aktueller Datensatz", "Current record"));
        _filterState.Click += (_, _) => ToggleFilter();
        AutomationProperties.SetName(_search, T("Suchen", "Search"));
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                FindNext(_search.Text ?? string.Empty, fromStart: false);
                e.Handled = true;
            }
        };
        var label = new TextBlock { Text = T("Datensatz:", "Record:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            Margin = new Thickness(0, 3),
            Children =
            {
                label,
                Small("chevron-up", T("Erster Datensatz", "First record"), () => MoveTo(0)),
                Small("chevron-left", T("Vorheriger Datensatz", "Previous record"), () => MoveTo(Grid.CurrentRow - 1)),
                _position,
                Small("chevron-right", T("Nächster Datensatz", "Next record"), () => MoveTo(Grid.CurrentRow + 1)),
                Small("chevron-down", T("Letzter Datensatz", "Last record"), () => MoveTo(Source.Count - 1)),
                Small("plus", T("Neuer (leerer) Datensatz", "New (blank) record"), GoToNewRow),
                new Border { Width = 12 },
                _filterState,
                new Border { Width = 8 },
                _search,
            },
        };
        var border = new Border { Child = panel, BorderThickness = new Thickness(0, 1, 0, 0) };
        border.Use(Border.BorderBrushProperty, "Mat.Border");
        border.Use(Border.BackgroundProperty, "Mat.Surface2");
        return border;
    }

    private void MoveTo(int row)
    {
        Grid.SelectCell(Math.Clamp(row, 0, Math.Max(0, Source.Count - 1)), Grid.CurrentColumn);
        Grid.Focus();
    }

    /// <summary>Goes to the new row (Neuer Datensatz).</summary>
    public void GoToNewRow()
    {
        if (!Source.CanAdd)
        {
            return;
        }

        Grid.SelectCell(Source.Count, FirstEditableColumn());
        Grid.Focus();
    }

    private int FirstEditableColumn()
    {
        for (var column = 0; column < Source.Fields.Count; column++)
        {
            if (!Source.Fields[column].IsReadOnly)
            {
                return column;
            }
        }

        return 0;
    }

    private void OnStateChanged()
    {
        UpdateRecordBar();
        _editor.ViewStateChanged(this);
    }

    private void UpdateRecordBar()
    {
        var count = Source.Count;
        _position.Text = Grid.IsNewRow ? T($"{count + 1} von {count}", $"{count + 1} of {count}") : T($"{Grid.CurrentRow + 1} von {count}", $"{Grid.CurrentRow + 1} of {count}");
        var query = Source.Query;
        _filterState.Content = new IconLabel
        {
            Icon = "filter",
            Text = query.Filters.Count == 0 ? T("Kein Filter", "No Filter") : query.FilterActive ? T("Gefiltert", "Filtered") : T("Ungefiltert", "Unfiltered"),
        };
        _filterState.IsEnabled = query.Filters.Count > 0;
        ToolTip.SetTip(_filterState, query.Filters.Count == 0 ? T("Kein Filter angewendet", "No filter applied") : query.FilterActive ? T("Filter entfernen", "Remove filter") : T("Filter anwenden", "Apply filter"));
    }

    private void UpdateScrollBars()
    {
        _scrolling = true;
        _vertical.Minimum = 0;
        _vertical.Maximum = Math.Max(0, Grid.TotalRows - Grid.VisibleRows);
        _vertical.ViewportSize = Grid.VisibleRows;
        _vertical.Value = Grid.FirstRow;
        _vertical.IsVisible = Grid.TotalRows > Grid.VisibleRows;
        var viewWidth = Math.Max(0, Grid.Bounds.Width);
        _horizontal.Minimum = 0;
        _horizontal.Maximum = Math.Max(0, Grid.ContentWidth - viewWidth);
        _horizontal.ViewportSize = viewWidth;
        _horizontal.Value = Grid.ScrollX;
        _horizontal.IsVisible = Grid.ContentWidth > viewWidth + 1;
        _scrolling = false;
        UpdateRecordBar();
    }

    private void ScrollFromBars()
    {
        if (_scrolling)
        {
            return;
        }

        if ((int)Math.Round(_vertical.Value) != Grid.FirstRow)
        {
            Grid.ScrollToRow((int)Math.Round(_vertical.Value));
        }

        if (Math.Abs(_horizontal.Value - Grid.ScrollX) > 0.5)
        {
            Grid.ScrollToX(_horizontal.Value);
        }
    }

    // ---------------------------------------------------------------- sorting and filtering

    /// <summary>Sorts by the current column (Aufsteigend / Absteigend), like Access replacing the order.</summary>
    public void Sort(bool descending)
    {
        if (!Leave() || Source.Fields.Count == 0)
        {
            return;
        }

        var field = Source.Fields[Grid.CurrentColumn].Name;
        ApplyQuery(Source.Query with { Sort = [new SortKey(field, descending)] });
    }

    /// <summary>Sortierung entfernen.</summary>
    public void ClearSort() => ApplyQuery(Source.Query with { Sort = [] });

    public bool IsSorted => Source.Query.Sort.Count > 0;

    public bool IsFiltered => Source.Query.IsFiltered;

    public bool HasFilter => Source.Query.Filters.Count > 0;

    /// <summary>Auswahl › Ist gleich / Ist nicht gleich: the current cell's value.</summary>
    public void FilterBySelection(bool equal)
    {
        if (!Leave() || Source.Fields.Count == 0 || Grid.IsNewRow)
        {
            return;
        }

        var field = Source.Fields[Grid.CurrentColumn];
        var value = Grid.ValueAt(Grid.CurrentRow, Grid.CurrentColumn);
        AddFilter(new RowFilter(field.Name, equal ? FilterOperator.Equals : FilterOperator.NotEquals, value));
    }

    public void AddFilter(RowFilter filter)
    {
        var filters = Source.Query.Filters.Where(f => !string.Equals(f.Field, filter.Field, StringComparison.OrdinalIgnoreCase)).Append(filter).ToList();
        ApplyQuery(Source.Query with { Filters = filters, FilterActive = true });
    }

    /// <summary>Filter ein/aus (keeps the filter).</summary>
    public void ToggleFilter()
    {
        if (Source.Query.Filters.Count == 0)
        {
            return;
        }

        ApplyQuery(Source.Query with { FilterActive = !Source.Query.FilterActive });
    }

    /// <summary>Alle Filter löschen.</summary>
    public void ClearFilters() => ApplyQuery(Source.Query with { Filters = [], FilterActive = true });

    public void ClearFilter(string field) =>
        ApplyQuery(Source.Query with { Filters = Source.Query.Filters.Where(f => !string.Equals(f.Field, field, StringComparison.OrdinalIgnoreCase)).ToList() });

    private void ApplyQuery(RowQuery query)
    {
        if (Source is not TableDatasheetSource)
        {
            ApplyToResult(query);
            return;
        }

        if (!Leave())
        {
            return;
        }

        var keep = Grid.CurrentRow < Source.Count ? Source.RowId(Grid.CurrentRow) : (long?)null;
        Source.Query = query;
        var index = keep is { } id ? Source.IndexOf(id) : -1;
        Grid.RowsChanged(index >= 0 ? index : 0);
        UpdateRecordBar();
        _editor.ViewStateChanged(this);
    }

    /// <summary>A query's result sorts and filters in memory.</summary>
    private void ApplyToResult(RowQuery query)
    {
        if (Source is not ResultDatasheetSource result)
        {
            return;
        }

        var rows = result.Result.Rows.AsEnumerable();
        var fields = Source.Fields.ToList();
        if (query.IsFiltered)
        {
            foreach (var filter in query.Filters)
            {
                var index = fields.FindIndex(f => string.Equals(f.Name, filter.Field, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    rows = rows.Where(row => Matches(fields[index], row[index], filter)).ToList();
                }
            }
        }

        foreach (var key in query.Sort.Reverse())
        {
            var index = fields.FindIndex(f => string.Equals(f.Name, key.Field, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                rows = key.Descending ? rows.OrderByDescending(row => row[index], ValueComparer.Instance) : rows.OrderBy(row => row[index], ValueComparer.Instance);
            }
        }

        var source = new ResultDatasheetSource(result.Result with { Rows = rows.ToList() }) { Query = query };
        Grid.SetSource(source, keepWidths: true);
        Original ??= result;
        UpdateRecordBar();
        _editor.ViewStateChanged(this);
    }

    /// <summary>The unfiltered result of a query (its filters apply to this).</summary>
    private ResultDatasheetSource? Original { get; set; }

    private static bool Matches(FieldSchema field, object? value, RowFilter filter)
    {
        var text = FieldValues.Format(field, value);
        var wanted = filter.Value is null ? string.Empty : FieldValues.Format(field, filter.Value);
        return filter.Operator switch
        {
            FilterOperator.Equals => filter.Value is null ? value is null : string.Equals(text, wanted, StringComparison.CurrentCultureIgnoreCase),
            FilterOperator.NotEquals => filter.Value is null ? value is not null : !string.Equals(text, wanted, StringComparison.CurrentCultureIgnoreCase),
            FilterOperator.Contains => text.Contains(wanted, StringComparison.CurrentCultureIgnoreCase),
            FilterOperator.NotContains => !text.Contains(wanted, StringComparison.CurrentCultureIgnoreCase),
            FilterOperator.StartsWith => text.StartsWith(wanted, StringComparison.CurrentCultureIgnoreCase),
            FilterOperator.EndsWith => text.EndsWith(wanted, StringComparison.CurrentCultureIgnoreCase),
            FilterOperator.IsNull => value is null,
            FilterOperator.IsNotNull => value is not null,
            FilterOperator.In => filter.Values.Any(v => Equals(v, value) || v is not null && string.Equals(FieldValues.Format(field, v), text, StringComparison.CurrentCultureIgnoreCase)),
            _ => ValueComparer.Instance.Compare(value, filter.Value) is var order && filter.Operator switch
            {
                FilterOperator.Less => order < 0,
                FilterOperator.LessOrEqual => order <= 0,
                FilterOperator.Greater => order > 0,
                _ => order >= 0,
            },
        };
    }

    private void ShowColumnMenu(int column, Rect bounds)
    {
        var field = Source.Fields[column];
        var text = FieldTypes.IsText(field.Type);
        var menu = new ContextMenu();
        MenuItem Item(string header, string? icon, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled, Icon = icon is null ? null : new MatIcon { Icon = icon, Size = 14 } };
            item.Click += (_, _) => action();
            return item;
        }

        menu.Items.Add(Item(text ? T("Von A bis Z sortieren", "Sort A to Z") : field.Type == FieldType.DateTime ? T("Vom ältesten zum neuesten sortieren", "Sort Oldest to Newest") : T("Nach Größe sortieren (aufsteigend)", "Sort Smallest to Largest"), "arrow-up", () => Sort(false)));
        menu.Items.Add(Item(text ? T("Von Z bis A sortieren", "Sort Z to A") : field.Type == FieldType.DateTime ? T("Vom neuesten zum ältesten sortieren", "Sort Newest to Oldest") : T("Nach Größe sortieren (absteigend)", "Sort Largest to Smallest"), "arrow-down", () => Sort(true)));
        menu.Items.Add(new Separator());
        var filtered = Source.Query.Filters.Any(f => string.Equals(f.Field, field.Name, StringComparison.OrdinalIgnoreCase));
        menu.Items.Add(Item(T($"Filter löschen aus {field.Heading}", $"Clear filter from {field.Heading}"), "x", () => ClearFilter(field.Name), filtered));
        menu.Items.Add(Item(text ? T("Textfilter …", "Text Filters …") : field.Type == FieldType.DateTime ? T("Datumsfilter …", "Date Filters …") : T("Zahlenfilter …", "Number Filters …"), "filter", async () => await AskFilterAsync(field)));
        var values = Source.DistinctValues(column).Take(40).ToList();
        if (values.Count > 0)
        {
            menu.Items.Add(new Separator());
            foreach (var value in values)
            {
                var label = value is null ? T("(Leer)", "(Blanks)") : FieldValues.Format(field, value);
                menu.Items.Add(Item(label.Length > 60 ? label[..60] + "…" : label, null, () => AddFilter(new RowFilter(field.Name, FilterOperator.Equals, value))));
            }
        }

        menu.PlacementTarget = Grid;
        menu.Placement = PlacementMode.Pointer;
        menu.Open(Grid);
        _ = bounds;
    }

    private async Task AskFilterAsync(FieldSchema field)
    {
        var dialog = new FilterDialog(field);
        if (await dialog.ShowAsync(_editor.Window) && dialog.Result is { } filter)
        {
            AddFilter(filter);
        }
    }

    // ---------------------------------------------------------------- records

    /// <summary>Datensatz löschen: asks like Access, then deletes the selected records (or the current one) as one undoable step.</summary>
    public async Task DeleteRowsAsync()
    {
        if (!Source.CanDelete)
        {
            return;
        }

        if (Grid.IsNewRow && Grid.HasPendingRow)
        {
            Grid.DiscardPendingRow();
            return;
        }

        var rows = Grid.TargetRows;
        if (rows.Count == 0 || !Grid.CommitEdit())
        {
            return;
        }

        var question = rows.Count == 1 ? T("Sie sind dabei, 1 Datensatz zu löschen.", "You are about to delete 1 record.") : T($"Sie sind dabei, {rows.Count} Datensätze zu löschen.", $"You are about to delete {rows.Count} records.");
        if (!await QuestionDialog.ConfirmAsync(_editor.Window, T("Datensätze löschen", "Delete Records"), question + T(" Mit Rückgängig (Strg+Z) holen Sie sie zurück.", " Undo (Ctrl+Z) brings them back."), T("Löschen", "Delete"), isDestructive: true))
        {
            return;
        }

        try
        {
            Source.Delete(rows);
            Grid.RowsChanged(Math.Min(rows[0], Math.Max(0, Source.Count - 1)));
            UpdateRecordBar();
        }
        catch (BusinessException exception)
        {
            _editor.Window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        }
    }

    /// <summary>Suchen: the next cell (from the current one, in the current column first, then all) whose text contains <paramref name="text"/>.</summary>
    public bool FindNext(string text, bool fromStart, bool currentColumnOnly = false)
    {
        if (string.IsNullOrEmpty(text) || Source.Fields.Count == 0 || !Leave())
        {
            return false;
        }

        var columns = Source.Fields.Count;
        var start = fromStart ? -1 : Grid.CurrentRow * columns + Grid.CurrentColumn;
        var total = Source.Count * columns;
        for (var step = 1; step <= total; step++)
        {
            var position = (start + step) % total;
            var row = position / columns;
            var column = position % columns;
            if (currentColumnOnly && column != Grid.CurrentColumn)
            {
                continue;
            }

            if (Grid.TextAt(row, column).Contains(text, StringComparison.CurrentCultureIgnoreCase))
            {
                Grid.SelectCell(row, column);
                return true;
            }
        }

        _editor.Window.ShowMessage(T($"„{text}“ wurde nicht gefunden.", $"“{text}” was not found."), InfoSeverity.Info, isClosable: true);
        return false;
    }

    /// <summary>Ersetzen: replaces the text in every cell of the current column (or all columns) that contains it; one step per cell.</summary>
    public int ReplaceAll(string text, string replacement, bool currentColumnOnly)
    {
        if (string.IsNullOrEmpty(text) || !Source.CanEdit || !Leave())
        {
            return 0;
        }

        var count = 0;
        for (var row = 0; row < Source.Count; row++)
        {
            for (var column = 0; column < Source.Fields.Count; column++)
            {
                var field = Source.Fields[column];
                if (currentColumnOnly && column != Grid.CurrentColumn || field.IsReadOnly || !FieldTypes.IsText(field.Type) || Grid.ValueAt(row, column) is not string value)
                {
                    continue;
                }

                if (!value.Contains(text, StringComparison.CurrentCultureIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var replaced = System.Text.RegularExpressions.Regex.Replace(value, System.Text.RegularExpressions.Regex.Escape(text), replacement.Replace("$", "$$", StringComparison.Ordinal),
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                    Source.SetValue(row, column, replaced);
                    count++;
                }
                catch (BusinessException exception)
                {
                    _editor.Window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
                    return count;
                }
            }
        }

        Grid.InvalidateVisual();
        return count;
    }

    /// <summary>The selected records (or the current cell) as text with tabs (Kopieren), headings first for whole records.</summary>
    public string CopyText()
    {
        var builder = new StringBuilder();
        var rows = Grid.SelectedRows;
        if (rows.Count == 0)
        {
            return Grid.IsNewRow ? string.Empty : FieldValues.EditText(Source.Fields[Grid.CurrentColumn], Grid.ValueAt(Grid.CurrentRow, Grid.CurrentColumn));
        }

        builder.AppendLine(string.Join('\t', Source.Fields.Select(f => f.Heading)));
        foreach (var row in rows)
        {
            builder.AppendLine(string.Join('\t', Source.Fields.Select((f, column) => Clean(FieldValues.EditText(f, Grid.ValueAt(row, column))))));
        }

        return builder.ToString();
    }

    private static string Clean(string text) => text.Replace('\t', ' ').Replace("\r", " ", StringComparison.Ordinal).Replace('\n', ' ');

    /// <summary>
    /// Einfügen: text into the current cell, or – lines with tabs while whole records are selected or the new row is current – as new records
    /// ("Am Ende anfügen"; a first line of headings is skipped).
    /// </summary>
    public void Paste(string text)
    {
        if (string.IsNullOrEmpty(text) || Source.Fields.Count == 0)
        {
            return;
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
        var tabular = lines.Length > 1 || lines[0].Contains('\t', StringComparison.Ordinal);
        if (!tabular || Grid.SelectedRows.Count == 0 && !Grid.IsNewRow)
        {
            if (Grid.BeginEdit(text.TrimEnd('\r', '\n')))
            {
                Grid.CommitEdit();
            }

            return;
        }

        if (!Source.CanAdd || !Leave())
        {
            return;
        }

        var headings = Source.Fields.Select(f => f.Heading).ToList();
        var added = 0;
        foreach (var line in lines)
        {
            var cells = line.Split('\t');
            if (added == 0 && cells.SequenceEqual(headings.Take(cells.Length), StringComparer.CurrentCultureIgnoreCase))
            {
                continue;
            }

            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            try
            {
                for (var column = 0; column < Math.Min(cells.Length, Source.Fields.Count); column++)
                {
                    var field = Source.Fields[column];
                    if (!field.IsReadOnly)
                    {
                        values[field.Name] = FieldValues.Parse(field, cells[column]);
                    }
                }

                Source.Insert(values);
                added++;
            }
            catch (BusinessException exception)
            {
                _editor.Window.ShowMessage(T($"{added} Datensätze eingefügt. Danach: {exception.Message}", added == 1 ? $"1 record pasted. Then: {exception.Message}" : $"{added} records pasted. Then: {exception.Message}"), InfoSeverity.Warning, isClosable: true);
                break;
            }
        }

        Grid.RowsChanged(Source.Count);
        UpdateRecordBar();
    }

    private void OpenLink(string address)
    {
        try
        {
            ThixOffice.Core.Business.LinkService.Open(address, Ui.OpenExternal);
        }
        catch (BusinessException exception)
        {
            _editor.Window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        }
    }
}

/// <summary>Orders values of one column like the working copy does (numbers before text, text German without case, dates by time).</summary>
internal sealed class ValueComparer : IComparer<object?>
{
    public static ValueComparer Instance { get; } = new();

    public int Compare(object? x, object? y)
    {
        if (x is null || y is null)
        {
            return x is null ? (y is null ? 0 : -1) : 1;
        }

        if (x is string a && y is string b)
        {
            return ThixData.Core.Sql.DataFunctions.Compare(a, b);
        }

        if (x is DateTime d1 && y is DateTime d2)
        {
            return d1.CompareTo(d2);
        }

        var n1 = ThixData.Core.Sql.AccessFunctions.ToDouble(x is bool f1 ? (f1 ? 1L : 0L) : x is decimal m1 ? (double)m1 : x);
        var n2 = ThixData.Core.Sql.AccessFunctions.ToDouble(y is bool f2 ? (f2 ? 1L : 0L) : y is decimal m2 ? (double)m2 : y);
        if (n1 is { } first && n2 is { } second)
        {
            return first.CompareTo(second);
        }

        return string.Compare(Convert.ToString(x, FieldValues.Culture), Convert.ToString(y, FieldValues.Culture), StringComparison.CurrentCultureIgnoreCase);
    }
}
