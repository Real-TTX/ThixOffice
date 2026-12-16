using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using MatDesktop;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;

namespace ThixData.Editor;

/// <summary>Where a point of the datasheet is.</summary>
public enum DatasheetArea
{
    None,
    Corner,
    Header,
    HeaderArrow,
    ColumnBorder,
    Selector,
    Cell,
}

/// <summary>A point of the datasheet: the area, the row (Count = the new row) and the column.</summary>
public readonly record struct DatasheetHit(DatasheetArea Area, int Row, int Column);

/// <summary>
/// Access's Datenblatt as one drawn control: the column headings (the field's Beschriftung, sort and filter marks, the arrow of the column's
/// menu), the record selectors (▶ the current row, ✎ a new row being typed, * the new row), the cells (numbers right, Ja/Nein as check boxes),
/// the current cell in the accent. Only the rows in view are drawn; the rows come from a <see cref="DatasheetSource"/>. A cell is edited in a
/// text field laid over it; the new row collects its values until the row is left (then the record is saved, like in Access).
/// Colours: MatDesktop's tokens only.
/// </summary>
public sealed class DatasheetGrid : Control
{
    private const double BaseRowHeight = 22;
    private const double BaseHeaderHeight = 26;
    private const double BaseSelectorWidth = 22;
    private const double Padding = 6;
    private const double ArrowWidth = 16;

    private readonly List<double> _widths = [];
    private readonly Dictionary<string, object?> _pending = new(StringComparer.OrdinalIgnoreCase);
    private DatasheetSource _source;
    private double _scale = 1;
    private int _firstRow;
    private double _scrollX;
    private int _rowAnchor = -1;
    private int _rowExtent = -1;
    private int _resizing = -1;
    private double _resizeStart;
    private double _resizeWidth;
    private bool _selectingRows;
    private string? _editOriginal;

    public DatasheetGrid(DatasheetSource source)
    {
        _source = source;
        Focusable = true;
        ClipToBounds = true;
        Editor = new TextBox
        {
            IsVisible = false,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(Padding - 1, 0, Padding - 1, 0),
            MinHeight = 0,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        Editor.Use(TextBox.BackgroundProperty, "Mat.Surface");
        Editor.KeyDown += OnEditorKeyDown;
        VisualChildren.Add(Editor);
        LogicalChildren.Add(Editor);
        ResetWidths();
    }

    /// <summary>The selection, the current cell or the rows changed (the record bar, the ribbon).</summary>
    public event EventHandler? StateChanged;

    /// <summary>The visible rows or the extent changed (the scroll bars).</summary>
    public event EventHandler? ScrollChanged;

    /// <summary>The arrow of a column heading was clicked: the column's menu (sort, filter).</summary>
    public event EventHandler<(int Column, Rect Bounds)>? ColumnMenuRequested;

    /// <summary>A change was refused (Access's words); the view shows it.</summary>
    public event EventHandler<BusinessException>? Refused;

    /// <summary>Entf on selected records: the view asks and deletes.</summary>
    public event EventHandler? DeleteRequested;

    /// <summary>A link cell was opened (Strg+Klick).</summary>
    public event EventHandler<string>? LinkRequested;

    /// <summary>The text field of the cell being edited.</summary>
    public TextBox Editor { get; }

    public DatasheetSource Source => _source;

    public int CurrentRow { get; private set; }

    public int CurrentColumn { get; private set; }

    /// <summary>True while a cell is edited.</summary>
    public bool IsEditing => Editor.IsVisible;

    /// <summary>True while the new row has values that are not saved yet (✎).</summary>
    public bool HasPendingRow => _pending.Count > 0;

    /// <summary>The selected records (record selectors), or empty when the selection is a cell.</summary>
    public IReadOnlyList<int> SelectedRows
    {
        get
        {
            if (_rowAnchor < 0 || _rowExtent < 0)
            {
                return [];
            }

            var from = Math.Min(_rowAnchor, _rowExtent);
            var to = Math.Min(Math.Max(_rowAnchor, _rowExtent), _source.Count - 1);
            return to < from ? [] : Enumerable.Range(from, to - from + 1).ToList();
        }
    }

    /// <summary>The rows the next command acts on: the selected records, else the current row (not the new row).</summary>
    public IReadOnlyList<int> TargetRows => SelectedRows.Count > 0 ? SelectedRows : CurrentRow < _source.Count ? [CurrentRow] : [];

    public bool IsNewRow => CurrentRow >= _source.Count;

    /// <summary>The scale of the datasheet (Zoom 100 % = 1).</summary>
    public double Scale
    {
        get => _scale;
        set
        {
            _scale = Math.Clamp(value, 0.5, 4);
            Layout();
        }
    }

    public double RowHeight => Math.Round(BaseRowHeight * _scale);

    public double HeaderHeight => Math.Round(BaseHeaderHeight * _scale);

    public double SelectorWidth => Math.Round(BaseSelectorWidth * _scale);

    /// <summary>The top row in view.</summary>
    public int FirstRow => _firstRow;

    /// <summary>The rows the height holds.</summary>
    public int VisibleRows => Math.Max(1, (int)((Bounds.Height - HeaderHeight) / RowHeight));

    /// <summary>All rows including the new row.</summary>
    public int TotalRows => _source.Count + (_source.CanAdd ? 1 : 0);

    public double ScrollX => _scrollX;

    /// <summary>The width of all columns.</summary>
    public double ContentWidth => _widths.Sum() * _scale + SelectorWidth;

    public double ColumnWidth(int column) => _widths[column] * _scale;

    /// <summary>Takes another source (the rows of the same table read again, or another object).</summary>
    public void SetSource(DatasheetSource source, bool keepWidths)
    {
        CancelEdit();
        _pending.Clear();
        var oldFields = _source.Fields.Select(f => f.Name).ToList();
        _source = source;
        if (!keepWidths || !oldFields.SequenceEqual(source.Fields.Select(f => f.Name)))
        {
            ResetWidths();
        }

        CurrentRow = Math.Clamp(CurrentRow, 0, Math.Max(0, TotalRows - 1));
        CurrentColumn = Math.Clamp(CurrentColumn, 0, Math.Max(0, source.Fields.Count - 1));
        ClearRowSelection();
        Layout();
    }

    /// <summary>The rows were read again (the source's count may differ).</summary>
    public void RowsChanged(int keepIndex = -1)
    {
        if (keepIndex >= 0)
        {
            CurrentRow = keepIndex;
        }

        CurrentRow = Math.Clamp(CurrentRow, 0, Math.Max(0, TotalRows - 1));
        if (_rowExtent >= _source.Count)
        {
            ClearRowSelection();
        }

        Layout();
    }

    private void ResetWidths()
    {
        _widths.Clear();
        foreach (var field in _source.Fields)
        {
            var width = field.Type switch
            {
                FieldType.YesNo => 70,
                FieldType.DateTime => 130,
                FieldType.Byte or FieldType.Integer or FieldType.Long or FieldType.BigInt => 90,
                FieldType.Single or FieldType.Double or FieldType.Decimal or FieldType.Currency => 110,
                FieldType.ReplicationId => 260,
                FieldType.ShortText => Math.Clamp(field.Size * 4, 100, 200),
                FieldType.LongText or FieldType.Hyperlink => 200,
                _ => 110,
            };
            _widths.Add(Math.Max(width, MeasureText(field.Heading, 1) + Padding * 2 + ArrowWidth + 4));
        }
    }

    // ---------------------------------------------------------------- layout and scrolling

    private void Layout()
    {
        _firstRow = Math.Clamp(_firstRow, 0, Math.Max(0, TotalRows - VisibleRows));
        _scrollX = Math.Clamp(_scrollX, 0, Math.Max(0, ContentWidth - Bounds.Width));
        PlaceEditor();
        InvalidateVisual();
        ScrollChanged?.Invoke(this, EventArgs.Empty);
    }

    private Rect _editorRect;
    private Size _arranged;

    protected override Size MeasureOverride(Size availableSize)
    {
        Editor.Measure(_editorRect.Size);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Editor.Arrange(_editorRect);
        if (finalSize != _arranged)
        {
            _arranged = finalSize;
            Avalonia.Threading.Dispatcher.UIThread.Post(Layout);
        }

        return finalSize;
    }

    public void ScrollToRow(int first)
    {
        _firstRow = first;
        Layout();
    }

    public void ScrollToX(double x)
    {
        _scrollX = x;
        Layout();
    }

    /// <summary>Scrolls so the current cell is in view.</summary>
    public void BringCurrentIntoView()
    {
        if (CurrentRow < _firstRow)
        {
            _firstRow = CurrentRow;
        }
        else if (CurrentRow >= _firstRow + VisibleRows)
        {
            _firstRow = CurrentRow - VisibleRows + 1;
        }

        if (_source.Fields.Count > 0)
        {
            var left = ColumnLeft(CurrentColumn) + _scrollX - SelectorWidth;
            var width = ColumnWidth(CurrentColumn);
            var view = Bounds.Width - SelectorWidth;
            if (left < _scrollX)
            {
                _scrollX = left;
            }
            else if (left + width > _scrollX + view)
            {
                _scrollX = left + width - view;
            }
        }

        Layout();
    }

    /// <summary>The x of a column's left edge on screen.</summary>
    public double ColumnLeft(int column)
    {
        var x = SelectorWidth - _scrollX;
        for (var index = 0; index < column; index++)
        {
            x += ColumnWidth(index);
        }

        return x;
    }

    /// <summary>The rectangle of a cell on screen.</summary>
    public Rect CellRect(int row, int column) =>
        new(ColumnLeft(column), HeaderHeight + (row - _firstRow) * RowHeight, ColumnWidth(column), RowHeight);

    public DatasheetHit HitTest(Point point)
    {
        if (point.Y < HeaderHeight)
        {
            if (point.X < SelectorWidth)
            {
                return new DatasheetHit(DatasheetArea.Corner, -1, -1);
            }

            for (var column = 0; column < _widths.Count; column++)
            {
                var left = ColumnLeft(column);
                var right = left + ColumnWidth(column);
                if (Math.Abs(point.X - right) <= 4)
                {
                    return new DatasheetHit(DatasheetArea.ColumnBorder, -1, column);
                }

                if (point.X >= left && point.X < right)
                {
                    return new DatasheetHit(point.X >= right - ArrowWidth * _scale ? DatasheetArea.HeaderArrow : DatasheetArea.Header, -1, column);
                }
            }

            return new DatasheetHit(DatasheetArea.None, -1, -1);
        }

        var row = _firstRow + (int)Math.Floor((point.Y - HeaderHeight) / RowHeight);
        if (row >= TotalRows)
        {
            return new DatasheetHit(DatasheetArea.None, row, -1);
        }

        if (point.X < SelectorWidth)
        {
            return new DatasheetHit(DatasheetArea.Selector, row, -1);
        }

        for (var column = 0; column < _widths.Count; column++)
        {
            var left = ColumnLeft(column);
            if (point.X >= left && point.X < left + ColumnWidth(column))
            {
                return new DatasheetHit(DatasheetArea.Cell, row, column);
            }
        }

        return new DatasheetHit(DatasheetArea.None, row, -1);
    }

    // ---------------------------------------------------------------- values

    /// <summary>The value of a cell (the pending value in the new row).</summary>
    public object? ValueAt(int row, int column)
    {
        if (column < 0 || column >= _source.Fields.Count)
        {
            return null;
        }

        if (row >= _source.Count)
        {
            return _pending.TryGetValue(_source.Fields[column].Name, out var pending) ? pending : null;
        }

        var values = _source.Row(row);
        return values is not null && column < values.Length ? values[column] : null;
    }

    /// <summary>The text of a cell as the datasheet shows it.</summary>
    public string TextAt(int row, int column) =>
        column >= 0 && column < _source.Fields.Count ? FieldValues.Format(_source.Fields[column], ValueAt(row, column)) : string.Empty;

    // ---------------------------------------------------------------- selection

    /// <summary>Makes a cell current (leaving a new row saves it first; false when that was refused).</summary>
    public bool SelectCell(int row, int column)
    {
        if (!CommitEdit())
        {
            return false;
        }

        row = Math.Clamp(row, 0, Math.Max(0, TotalRows - 1));
        column = Math.Clamp(column, 0, Math.Max(0, _source.Fields.Count - 1));
        if (row != CurrentRow && IsNewRow && HasPendingRow && !SavePendingRow())
        {
            return false;
        }

        CurrentRow = row;
        CurrentColumn = column;
        ClearRowSelection();
        BringCurrentIntoView();
        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Selects records from <paramref name="anchor"/> to <paramref name="extent"/> (the record selectors).</summary>
    public void SelectRows(int anchor, int extent)
    {
        if (!CommitEdit())
        {
            return;
        }

        if (IsNewRow && HasPendingRow && extent < _source.Count && !SavePendingRow())
        {
            return;
        }

        _rowAnchor = Math.Clamp(anchor, 0, Math.Max(0, _source.Count - 1));
        _rowExtent = Math.Clamp(extent, 0, Math.Max(0, _source.Count - 1));
        CurrentRow = Math.Clamp(extent, 0, Math.Max(0, TotalRows - 1));
        BringCurrentIntoView();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SelectAll()
    {
        if (_source.Count > 0)
        {
            SelectRows(0, _source.Count - 1);
        }
    }

    private void ClearRowSelection()
    {
        _rowAnchor = -1;
        _rowExtent = -1;
    }

    // ---------------------------------------------------------------- editing

    /// <summary>Starts editing the current cell (<paramref name="text"/>: what was typed replaces the value).</summary>
    public bool BeginEdit(string? text = null)
    {
        if (IsEditing || _source.Fields.Count == 0)
        {
            return IsEditing;
        }

        var field = _source.Fields[CurrentColumn];
        if (!CanEditCell(CurrentRow, CurrentColumn))
        {
            if (_source.CanEdit && field.IsReadOnly)
            {
                Refused?.Invoke(this, new BusinessException(field.IsAutoNumber
                    ? T($"Das Feld „{field.Name}“ ist ein AutoWert und wird von der Datenbank vergeben.", $"The field “{field.Name}” is an AutoNumber and is assigned by the database.")
                    : T($"Das Feld „{field.Name}“ kann hier nicht bearbeitet werden.", $"The field “{field.Name}” can’t be edited here."), field.Name));
            }

            return false;
        }

        if (field.Type == FieldType.YesNo)
        {
            Toggle();
            return false;
        }

        ClearRowSelection();
        _editOriginal = FieldValues.EditText(field, ValueAt(CurrentRow, CurrentColumn));
        Editor.Text = text ?? _editOriginal;
        Editor.TextAlignment = FieldTypes.IsNumeric(field.Type) && text is null ? TextAlignment.Right : TextAlignment.Left;
        Editor.FontSize = FontSize;
        Editor.IsVisible = true;
        PlaceEditor();
        Editor.Focus();
        Editor.CaretIndex = Editor.Text?.Length ?? 0;
        if (text is null)
        {
            Editor.SelectAll();
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool CanEditCell(int row, int column)
    {
        var field = _source.Fields[column];
        if (field.IsReadOnly)
        {
            return false;
        }

        return row >= _source.Count ? _source.CanAdd : _source.CanEdit;
    }

    /// <summary>Ends the edit and stores the text (false: refused, the field stays open with the error shown).</summary>
    public bool CommitEdit()
    {
        if (!IsEditing)
        {
            return true;
        }

        var field = _source.Fields[CurrentColumn];
        var text = Editor.Text ?? string.Empty;
        if (text == _editOriginal)
        {
            CancelEdit();
            return true;
        }

        try
        {
            var value = FieldValues.Parse(field, text);
            Store(CurrentRow, CurrentColumn, value);
        }
        catch (BusinessException exception)
        {
            Refused?.Invoke(this, exception);
            Editor.Focus();
            return false;
        }

        Editor.IsVisible = false;
        Focus();
        StateChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
        return true;
    }

    public void CancelEdit()
    {
        if (!IsEditing)
        {
            return;
        }

        Editor.IsVisible = false;
        Focus();
        StateChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    /// <summary>Stores a value into a cell (the new row collects it).</summary>
    public void Store(int row, int column, object? value)
    {
        var field = _source.Fields[column];
        if (row >= _source.Count)
        {
            _pending[field.Name] = value;
            InvalidateVisual();
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _source.SetValue(row, column, value);
        InvalidateVisual();
    }

    /// <summary>Saves the new row's values as a record (false: refused, the row stays).</summary>
    public bool SavePendingRow()
    {
        if (!CommitEdit() || !HasPendingRow)
        {
            return IsEditing ? false : true;
        }

        try
        {
            var index = _source.Insert(new Dictionary<string, object?>(_pending, StringComparer.OrdinalIgnoreCase));
            _pending.Clear();
            if (CurrentRow >= index)
            {
                CurrentRow = index;
            }

            Layout();
            StateChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (BusinessException exception)
        {
            Refused?.Invoke(this, exception);
            return false;
        }
    }

    /// <summary>Throws the new row's values away (Esc).</summary>
    public void DiscardPendingRow()
    {
        _pending.Clear();
        InvalidateVisual();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ja/Nein: turns the current cell over.</summary>
    public void Toggle()
    {
        if (!CanEditCell(CurrentRow, CurrentColumn) || _source.Fields[CurrentColumn].Type != FieldType.YesNo)
        {
            return;
        }

        try
        {
            Store(CurrentRow, CurrentColumn, !(ValueAt(CurrentRow, CurrentColumn) is true));
        }
        catch (BusinessException exception)
        {
            Refused?.Invoke(this, exception);
        }
    }

    private void PlaceEditor()
    {
        if (!Editor.IsVisible || _source.Fields.Count == 0)
        {
            return;
        }

        var rect = CellRect(CurrentRow, CurrentColumn).Deflate(new Thickness(1, 1, 1, 1));
        _editorRect = new Rect(rect.X, rect.Y, Math.Max(20, rect.Width), Math.Max(12, rect.Height));
        Editor.Width = _editorRect.Width;
        Editor.Height = _editorRect.Height;
        Editor.FontSize = FontSize;
        InvalidateMeasure();
        InvalidateArrange();
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Enter when shift:
                e.Handled = CommitEdit() && (!IsNewRow || SavePendingRow());
                break;
            case Key.Enter or Key.Tab:
                if (CommitEdit())
                {
                    Move(0, shift ? -1 : 1, wrap: true);
                }

                e.Handled = true;
                break;
            case Key.Escape:
                CancelEdit();
                e.Handled = true;
                break;
            case Key.Up or Key.Down when !Editor.AcceptsReturn:
                if (CommitEdit())
                {
                    Move(e.Key == Key.Up ? -1 : 1, 0, wrap: false);
                }

                e.Handled = true;
                break;
        }
    }

    /// <summary>Moves the current cell (Tab/Enter wrap to the next row like Access).</summary>
    public void Move(int rows, int columns, bool wrap)
    {
        var row = CurrentRow + rows;
        var column = CurrentColumn + columns;
        if (wrap && _source.Fields.Count > 0)
        {
            if (column >= _source.Fields.Count)
            {
                column = 0;
                row++;
            }
            else if (column < 0)
            {
                column = _source.Fields.Count - 1;
                row--;
            }
        }

        if (row >= TotalRows)
        {
            // leaving a typed new record downwards (Enter on its last field, ↓) saves it, and the next new record follows – as in Access
            if (IsNewRow && HasPendingRow)
            {
                if (SavePendingRow())
                {
                    SelectCell(_source.Count, wrap ? 0 : CurrentColumn);
                }

                return;
            }

            row = TotalRows - 1;
            if (wrap)
            {
                column = CurrentColumn;
            }
        }

        SelectCell(Math.Max(0, row), column);
    }

    // ---------------------------------------------------------------- input

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetPosition(this);
        var hit = HitTest(point);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (hit.Area)
        {
            case DatasheetArea.ColumnBorder:
                if (e.ClickCount == 2)
                {
                    AutoFit(hit.Column);
                    break;
                }

                _resizing = hit.Column;
                _resizeStart = point.X;
                _resizeWidth = _widths[hit.Column];
                e.Pointer.Capture(this);
                break;
            case DatasheetArea.HeaderArrow:
                SelectCell(CurrentRow, hit.Column);
                ColumnMenuRequested?.Invoke(this, (hit.Column, new Rect(ColumnLeft(hit.Column), 0, ColumnWidth(hit.Column), HeaderHeight)));
                break;
            case DatasheetArea.Header:
                SelectCell(CurrentRow, hit.Column);
                break;
            case DatasheetArea.Corner:
                SelectAll();
                break;
            case DatasheetArea.Selector:
                if (hit.Row >= _source.Count)
                {
                    SelectCell(hit.Row, CurrentColumn);
                    break;
                }

                SelectRows(shift && _rowAnchor >= 0 ? _rowAnchor : hit.Row, hit.Row);
                _selectingRows = true;
                e.Pointer.Capture(this);
                break;
            case DatasheetArea.Cell:
                if (IsEditing && hit.Row == CurrentRow && hit.Column == CurrentColumn)
                {
                    break;
                }

                if (!SelectCell(hit.Row, hit.Column))
                {
                    break;
                }

                var field = _source.Fields[hit.Column];
                if (field.Type == FieldType.YesNo && CheckBoxRect(CellRect(hit.Row, hit.Column)).Inflate(3).Contains(point))
                {
                    Toggle();
                }
                else if (field.Type == FieldType.Hyperlink && e.KeyModifiers.HasFlag(KeyModifiers.Control) && ValueAt(hit.Row, hit.Column) is string link)
                {
                    LinkRequested?.Invoke(this, FieldValues.HyperlinkAddress(link));
                }
                else if (e.ClickCount == 2)
                {
                    BeginEdit();
                }

                break;
        }

        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_resizing >= 0)
        {
            _widths[_resizing] = Math.Max(24, _resizeWidth + (point.X - _resizeStart) / _scale);
            Layout();
            return;
        }

        if (_selectingRows)
        {
            var row = _firstRow + (int)Math.Floor((point.Y - HeaderHeight) / RowHeight);
            if (row != _rowExtent && row >= 0)
            {
                SelectRows(_rowAnchor, Math.Min(row, _source.Count - 1));
            }

            return;
        }

        var hit = HitTest(point);
        Cursor = hit.Area == DatasheetArea.ColumnBorder ? new Cursor(StandardCursorType.SizeWestEast) : Cursor.Default;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _resizing = -1;
        _selectingRows = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return; // the view zooms
        }

        if (Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _scrollX -= (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y) * 48;
        }
        else
        {
            _firstRow -= (int)Math.Round(e.Delta.Y * 3);
        }

        Layout();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || IsEditing)
        {
            return;
        }

        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Up when shift && SelectedRows.Count > 0:
                SelectRows(_rowAnchor, Math.Max(0, _rowExtent - 1));
                break;
            case Key.Down when shift && SelectedRows.Count > 0:
                SelectRows(_rowAnchor, Math.Min(_source.Count - 1, _rowExtent + 1));
                break;
            case Key.Up:
                Move(-1, 0, wrap: false);
                break;
            case Key.Down:
                Move(1, 0, wrap: false);
                break;
            case Key.Left:
                Move(0, -1, wrap: false);
                break;
            case Key.Right:
                Move(0, 1, wrap: false);
                break;
            case Key.Tab or Key.Enter when !(e.Key == Key.Enter && shift):
                Move(0, shift ? -1 : 1, wrap: true);
                break;
            case Key.Enter:
                SavePendingRow();
                break;
            case Key.Home when control:
                SelectCell(0, 0);
                break;
            case Key.End when control:
                SelectCell(Math.Max(0, TotalRows - 1), _source.Fields.Count - 1);
                break;
            case Key.Home:
                SelectCell(CurrentRow, 0);
                break;
            case Key.End:
                SelectCell(CurrentRow, _source.Fields.Count - 1);
                break;
            case Key.PageDown:
                Move(VisibleRows, 0, wrap: false);
                break;
            case Key.PageUp:
                Move(-VisibleRows, 0, wrap: false);
                break;
            case Key.F2:
                BeginEdit();
                break;
            case Key.Space when !control && _source.Fields.Count > 0 && _source.Fields[CurrentColumn].Type == FieldType.YesNo:
                Toggle();
                break;
            case Key.Escape when HasPendingRow:
                DiscardPendingRow();
                break;
            case Key.Escape:
                ClearRowSelection();
                InvalidateVisual();
                StateChanged?.Invoke(this, EventArgs.Empty);
                break;
            case Key.Delete when SelectedRows.Count > 0:
                DeleteRequested?.Invoke(this, EventArgs.Empty);
                break;
            case Key.Delete or Key.Back when !control:
                ClearCurrentCell();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || IsEditing || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl))
        {
            return;
        }

        if (_source.Fields.Count > 0 && _source.Fields[CurrentColumn].Type == FieldType.YesNo)
        {
            e.Handled = e.Text == " ";
            return;
        }

        e.Handled = BeginEdit(e.Text);
    }

    private void ClearCurrentCell()
    {
        if (_source.Fields.Count == 0 || !CanEditCell(CurrentRow, CurrentColumn) || ValueAt(CurrentRow, CurrentColumn) is null)
        {
            return;
        }

        try
        {
            Store(CurrentRow, CurrentColumn, null);
        }
        catch (BusinessException exception)
        {
            Refused?.Invoke(this, exception);
        }
    }

    /// <summary>Makes a column as wide as its heading and the values in view.</summary>
    public void AutoFit(int column)
    {
        var field = _source.Fields[column];
        var widest = MeasureText(field.Heading, 1) + ArrowWidth + 4;
        for (var row = _firstRow; row < Math.Min(_firstRow + VisibleRows + 1, _source.Count); row++)
        {
            widest = Math.Max(widest, MeasureText(TextAt(row, column), 1));
        }

        _widths[column] = Math.Clamp(widest + Padding * 2 + 2, 30, 600);
        Layout();
    }

    // ---------------------------------------------------------------- drawing

    private double FontSize => Math.Round(13 * _scale, 1);

    private Typeface Typeface => new(GetValue(TextElement.FontFamilyProperty));

    private double MeasureText(string text, double scale) =>
        new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface, 13 * scale, null).Width;

    private FormattedText Text(string text, IBrush brush, double maxWidth, FontWeight weight = FontWeight.Normal)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Typeface.FontFamily, FontStyle.Normal, weight), FontSize, brush)
        {
            MaxTextWidth = Math.Max(1, maxWidth),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        return formatted;
    }

    private static Rect CheckBoxRect(Rect cell)
    {
        var size = Math.Min(14, cell.Height - 6);
        return new Rect(cell.X + (cell.Width - size) / 2, cell.Y + (cell.Height - size) / 2, size, size);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var surface = Ui.Brush("Mat.Surface");
        var headerBrush = Ui.Brush("Mat.Surface2");
        var lineBrush = Ui.Brush("Mat.Border");
        var textBrush = Ui.Brush("Mat.Text");
        var muted = Ui.Brush("Mat.TextMuted");
        var accent = Ui.Brush("Mat.Accent");
        var selection = Ui.Brush("Mat.AccentSoft");
        var line = new Pen(lineBrush, 1);
        context.FillRectangle(surface, bounds);
        var rows = Math.Min(VisibleRows + 1, TotalRows - _firstRow);
        var cellsClip = new Rect(SelectorWidth, 0, Math.Max(0, bounds.Width - SelectorWidth), bounds.Height);

        // rows
        using (context.PushClip(cellsClip))
        {
            var selected = SelectedRows;
            for (var offset = 0; offset < rows; offset++)
            {
                var row = _firstRow + offset;
                var y = HeaderHeight + offset * RowHeight;
                var isSelected = selected.Count > 0 && row >= selected[0] && row <= selected[^1];
                if (isSelected)
                {
                    context.FillRectangle(selection, new Rect(SelectorWidth, y, bounds.Width, RowHeight));
                }

                for (var column = 0; column < _widths.Count; column++)
                {
                    var rect = CellRect(row, column);
                    if (rect.Right < SelectorWidth || rect.X > bounds.Width)
                    {
                        continue;
                    }

                    DrawCell(context, row, column, rect, textBrush, muted, accent);
                    context.DrawLine(line, new Point(rect.Right - 0.5, y), new Point(rect.Right - 0.5, y + RowHeight));
                }

                context.DrawLine(line, new Point(SelectorWidth, y + RowHeight - 0.5), new Point(Math.Min(bounds.Width, ContentWidth - _scrollX), y + RowHeight - 0.5));
            }

            // the current cell
            if (_source.Fields.Count > 0 && CurrentRow >= _firstRow && CurrentRow < _firstRow + rows && SelectedRows.Count == 0)
            {
                var rect = CellRect(CurrentRow, CurrentColumn);
                context.DrawRectangle(null, new Pen(accent, 2), rect.Deflate(1));
            }
        }

        // headings
        context.FillRectangle(headerBrush, new Rect(0, 0, bounds.Width, HeaderHeight));
        using (context.PushClip(new Rect(SelectorWidth, 0, cellsClip.Width, HeaderHeight)))
        {
            for (var column = 0; column < _widths.Count; column++)
            {
                var left = ColumnLeft(column);
                var width = ColumnWidth(column);
                if (left + width < SelectorWidth || left > bounds.Width)
                {
                    continue;
                }

                var field = _source.Fields[column];
                var isCurrent = column == CurrentColumn;
                var heading = Text(field.Heading, isCurrent ? textBrush : textBrush, width - Padding * 2 - ArrowWidth * _scale, isCurrent ? FontWeight.SemiBold : FontWeight.Normal);
                context.DrawText(heading, new Point(left + Padding, (HeaderHeight - heading.Height) / 2));
                DrawHeaderMarks(context, column, new Rect(left, 0, width, HeaderHeight), muted, accent);
                context.DrawLine(line, new Point(left + width - 0.5, 0), new Point(left + width - 0.5, HeaderHeight));
            }
        }

        context.DrawLine(line, new Point(0, HeaderHeight - 0.5), new Point(bounds.Width, HeaderHeight - 0.5));

        // record selectors
        context.FillRectangle(headerBrush, new Rect(0, HeaderHeight, SelectorWidth, bounds.Height - HeaderHeight));
        for (var offset = 0; offset < rows; offset++)
        {
            var row = _firstRow + offset;
            var y = HeaderHeight + offset * RowHeight;
            var rect = new Rect(0, y, SelectorWidth, RowHeight);
            if (SelectedRows.Count > 0 && row >= SelectedRows[0] && row <= SelectedRows[^1])
            {
                context.FillRectangle(selection, rect);
            }

            DrawSelectorMark(context, row, rect, textBrush, accent);
            context.DrawLine(line, new Point(0, y + RowHeight - 0.5), new Point(SelectorWidth, y + RowHeight - 0.5));
        }

        context.DrawLine(line, new Point(SelectorWidth - 0.5, 0), new Point(SelectorWidth - 0.5, bounds.Height));
    }

    private void DrawCell(DrawingContext context, int row, int column, Rect rect, IBrush textBrush, IBrush muted, IBrush accent)
    {
        var field = _source.Fields[column];
        var value = ValueAt(row, column);
        if (row >= _source.Count && value is null)
        {
            // the new row shows the AutoWert placeholder like Access ("(Neu)")
            if (field.IsAutoNumber)
            {
                var placeholder = Text(T("(Neu)", "(New)"), muted, rect.Width - Padding * 2);
                context.DrawText(placeholder, new Point(rect.X + Padding, rect.Y + (rect.Height - placeholder.Height) / 2));
            }

            return;
        }

        if (field.Type == FieldType.YesNo && value is bool or null)
        {
            var box = CheckBoxRect(rect);
            context.DrawRectangle(value is true ? accent : null, new Pen(value is true ? accent : muted, 1.2), box, 2, 2);
            if (value is true)
            {
                var check = new StreamGeometry();
                using (var g = check.Open())
                {
                    g.BeginFigure(new Point(box.X + box.Width * 0.22, box.Y + box.Height * 0.52), false);
                    g.LineTo(new Point(box.X + box.Width * 0.42, box.Y + box.Height * 0.72));
                    g.LineTo(new Point(box.X + box.Width * 0.78, box.Y + box.Height * 0.3));
                    g.EndFigure(false);
                }

                context.DrawGeometry(null, new Pen(Ui.Brush("Mat.OnAccent"), 1.6), check);
            }

            return;
        }

        var text = FieldValues.Format(field, value);
        if (text.Length == 0)
        {
            return;
        }

        var brush = field.Type == FieldType.Hyperlink ? accent : FieldTypes.IsReadOnlyInDatasheet(field.Type) ? muted : textBrush;
        var formatted = Text(text.Replace('\n', ' ').Replace('\r', ' '), brush, rect.Width - Padding * 2);
        var right = FieldTypes.IsNumeric(field.Type) && value is not string;
        var x = right ? rect.Right - Padding - formatted.Width : rect.X + Padding;
        context.DrawText(formatted, new Point(x, rect.Y + (rect.Height - formatted.Height) / 2));
    }

    private void DrawHeaderMarks(DrawingContext context, int column, Rect cell, IBrush muted, IBrush accent)
    {
        var field = _source.Fields[column];
        var query = _source.Query;
        var arrowCenter = new Point(cell.Right - ArrowWidth * _scale / 2 - 2, cell.Height / 2);
        var filtered = query.IsFiltered && query.Filters.Any(filter => string.Equals(filter.Field, field.Name, StringComparison.OrdinalIgnoreCase));
        var sort = query.Sort.FirstOrDefault(key => string.Equals(key.Field, field.Name, StringComparison.OrdinalIgnoreCase));
        var size = 3.5 * _scale;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            if (filtered)
            {
                // a funnel
                g.BeginFigure(new Point(arrowCenter.X - size * 1.3, arrowCenter.Y - size), true);
                g.LineTo(new Point(arrowCenter.X + size * 1.3, arrowCenter.Y - size));
                g.LineTo(new Point(arrowCenter.X + size * 0.3, arrowCenter.Y + size * 0.1));
                g.LineTo(new Point(arrowCenter.X + size * 0.3, arrowCenter.Y + size * 1.3));
                g.LineTo(new Point(arrowCenter.X - size * 0.3, arrowCenter.Y + size * 1.3));
                g.LineTo(new Point(arrowCenter.X - size * 0.3, arrowCenter.Y + size * 0.1));
                g.EndFigure(true);
            }
            else
            {
                // the arrow of the column's menu
                g.BeginFigure(new Point(arrowCenter.X - size, arrowCenter.Y - size / 2), false);
                g.LineTo(new Point(arrowCenter.X, arrowCenter.Y + size / 2));
                g.LineTo(new Point(arrowCenter.X + size, arrowCenter.Y - size / 2));
                g.EndFigure(false);
            }
        }

        context.DrawGeometry(filtered ? accent : null, filtered ? null : new Pen(muted, 1.2), geometry);
        if (sort is not null)
        {
            var x = arrowCenter.X - ArrowWidth * _scale + 2;
            var up = !sort.Descending;
            var mark = new StreamGeometry();
            using (var g = mark.Open())
            {
                g.BeginFigure(new Point(x - size, up ? arrowCenter.Y + size / 2 : arrowCenter.Y - size / 2), true);
                g.LineTo(new Point(x, up ? arrowCenter.Y - size / 2 : arrowCenter.Y + size / 2));
                g.LineTo(new Point(x + size, up ? arrowCenter.Y + size / 2 : arrowCenter.Y - size / 2));
                g.EndFigure(true);
            }

            context.DrawGeometry(accent, null, mark);
        }
    }

    private void DrawSelectorMark(DrawingContext context, int row, Rect rect, IBrush text, IBrush accent)
    {
        var center = rect.Center;
        var size = 4 * _scale;
        if (row >= _source.Count && !(row == CurrentRow && HasPendingRow))
        {
            var star = Text("*", text, rect.Width);
            context.DrawText(star, new Point(center.X - star.Width / 2, center.Y - star.Height / 2 + 1));
            return;
        }

        if (row != CurrentRow)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            if (IsEditing || row >= _source.Count && HasPendingRow)
            {
                // a pencil: the record is being changed
                g.BeginFigure(new Point(center.X - size, center.Y + size), true);
                g.LineTo(new Point(center.X - size * 0.6, center.Y + size * 0.1));
                g.LineTo(new Point(center.X + size * 0.5, center.Y - size));
                g.LineTo(new Point(center.X + size, center.Y - size * 0.5));
                g.LineTo(new Point(center.X - size * 0.1, center.Y + size * 0.6));
                g.EndFigure(true);
            }
            else
            {
                g.BeginFigure(new Point(center.X - size * 0.6, center.Y - size), true);
                g.LineTo(new Point(center.X + size * 0.7, center.Y));
                g.LineTo(new Point(center.X - size * 0.6, center.Y + size));
                g.EndFigure(true);
            }
        }

        context.DrawGeometry(accent, null, geometry);
    }
}
