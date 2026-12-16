using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Controls;

namespace ThixData.Editor;

/// <summary>
/// Access's Entwurfsansicht of a table: the fields as rows (key, Feldname, Felddatentyp, Beschreibung), the Feldeigenschaften of the chosen field
/// below (Allgemein: Feldgröße, Format, Dezimalstellen, Beschriftung, Standardwert, Gültigkeitsregel, Gültigkeitsmeldung, Eingabe erforderlich,
/// Leere Zeichenfolge, Indiziert). The design is applied to the table when the view is left (another view or tab, saving) as ONE undoable step;
/// a change that would lose values asks first through the message bar.
/// </summary>
public sealed class TableDesignView : DockPanel, IObjectView
{
    private readonly DataEditor _editor;
    private readonly List<DesignRow> _rows = [];
    private readonly StackPanel _rowPanel = new();
    private readonly Grid _properties = new() { ColumnDefinitions = new ColumnDefinitions("200,*"), Margin = new Thickness(12, 8) };
    private readonly TextBlock _propertiesTitle = new() { Margin = new Thickness(12, 10, 12, 0) };
    private string? _tableName;
    private int _current = -1;
    private bool _changed;
    private bool _acceptLosses;
    private bool _filling;

    /// <summary>The design of <paramref name="table"/>, or of a new table (null) that is created when the view is left with fields.</summary>
    public TableDesignView(DataEditor editor, TableSchema? table)
    {
        _editor = editor;
        _tableName = table?.Name;
        Description = table?.Description;
        if (table is not null)
        {
            foreach (var field in table.Fields)
            {
                _rows.Add(new DesignRow(field, field.Name, table.PrimaryKeyFields.Contains(field.Name, StringComparer.OrdinalIgnoreCase), table.IndexingOf(field.Name)));
            }
        }

        var header = new Grid { ColumnDefinitions = Columns(), Margin = new Thickness(0, 0, 0, 0), Height = 28 };
        AddHeading(header, T("Feldname", "Field Name"), 1);
        AddHeading(header, T("Felddatentyp", "Data Type"), 2);
        AddHeading(header, T("Beschreibung (optional)", "Description (Optional)"), 3);
        var headerBorder = new Border { Child = header, BorderThickness = new Thickness(0, 0, 0, 1) };
        headerBorder.Use(Border.BackgroundProperty, "Mat.Surface2");
        headerBorder.Use(Border.BorderBrushProperty, "Mat.Border");
        var rows = new ScrollViewer { Content = _rowPanel, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var top = new DockPanel();
        SetDock(headerBorder, Dock.Top);
        top.Children.Add(headerBorder);
        top.Children.Add(rows);

        _propertiesTitle.Themed("MatText.SectionTitle");
        var properties = new DockPanel();
        SetDock(_propertiesTitle, Dock.Top);
        properties.Children.Add(_propertiesTitle);
        properties.Children.Add(new ScrollViewer { Content = _properties });
        var propertiesBorder = new Border { Child = properties, BorderThickness = new Thickness(0, 1, 0, 0), Height = 300 };
        propertiesBorder.Use(Border.BorderBrushProperty, "Mat.Border");
        propertiesBorder.Use(Border.BackgroundProperty, "Mat.Bg");
        SetDock(propertiesBorder, Dock.Bottom);
        Children.Add(propertiesBorder);
        Children.Add(top);
        this.Use(BackgroundProperty, "Mat.Surface");
        Rebuild();
        Select(_rows.Count > 0 ? 0 : -1);
    }

    private sealed class DesignRow(FieldSchema field, string? source, bool isKey, FieldIndexing indexing)
    {
        public FieldSchema Field { get; set; } = field;

        /// <summary>The field of the table the values come from (null: a new field).</summary>
        public string? Source { get; } = source;

        public bool IsKey { get; set; } = isKey;

        public FieldIndexing Indexing { get; set; } = indexing;
    }

    public string ObjectName => _tableName ?? T("Neue Tabelle", "New Table");

    public DataObjectKind Kind => DataObjectKind.Table;

    public DataView View => DataView.Design;

    public string ViewName => T("Entwurfsansicht", "Design View");

    public Control Control => this;

    public string? Description { get; set; }

    /// <summary>The table's name (null while a new table has not been created).</summary>
    public string? TableName => _tableName;

    /// <summary>The fields as they are designed now (tests).</summary>
    public IReadOnlyList<FieldSchema> Fields => _rows.Select(r => r.Field).ToList();

    /// <summary>The index of the chosen field.</summary>
    public int CurrentField => _current;

    public bool IsChanged => _changed;

    public void FocusView()
    {
        if (_rowPanel.Children.Count > 0)
        {
            ((Control)((Grid)_rowPanel.Children[Math.Max(0, _current)]).Children[1]).Focus();
        }
    }

    public void ApplyZoom(double zoom)
    {
    }

    public void Renamed(string newName) => _tableName = newName;

    public void Refresh(DataChange change)
    {
        if (_changed || _tableName is null || _editor.Session.Schema.Table(_tableName) is not { } table)
        {
            return;
        }

        // undo/redo changed the design: show it as it is now
        _rows.Clear();
        foreach (var field in table.Fields)
        {
            _rows.Add(new DesignRow(field, field.Name, table.PrimaryKeyFields.Contains(field.Name, StringComparer.OrdinalIgnoreCase), table.IndexingOf(field.Name)));
        }

        Rebuild();
        Select(Math.Min(_current, _rows.Count - 1));
    }

    // ---------------------------------------------------------------- rows

    private static ColumnDefinitions Columns() => new("26,220,170,*");

    private static void AddHeading(Grid grid, string text, int column)
    {
        var heading = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        Grid.SetColumn(heading, column);
        grid.Children.Add(heading);
    }

    private void Rebuild()
    {
        _filling = true;
        _rowPanel.Children.Clear();
        for (var index = 0; index <= _rows.Count; index++)
        {
            _rowPanel.Children.Add(RowControl(index));
        }

        _filling = false;
    }

    private Grid RowControl(int index)
    {
        var isNew = index >= _rows.Count;
        var row = isNew ? null : _rows[index];
        var grid = new Grid { ColumnDefinitions = Columns(), MinHeight = 36 };
        var key = new MatIcon { Icon = "key", Size = 14, IsVisible = row?.IsKey == true, HorizontalAlignment = HorizontalAlignment.Center };
        key.Use(MatIcon.ForegroundProperty, "Mat.Accent");
        var name = new TextBox { Text = row?.Field.Name ?? string.Empty, Watermark = isNew ? T("Neues Feld", "New field") : null, MinHeight = 0, Margin = new Thickness(2) };
        AutomationProperties.SetName(name, T("Feldname", "Field name"));
        var type = new ComboBox { ItemsSource = FieldTypes.DataTypeChoices, SelectedItem = row is null ? null : FieldTypes.DataTypeName(row.Field), HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 0, Margin = new Thickness(2) };
        AutomationProperties.SetName(type, T("Felddatentyp", "Data type"));
        var description = new TextBox { Text = row?.Field.Description ?? string.Empty, MinHeight = 0, Margin = new Thickness(2) };
        AutomationProperties.SetName(description, T("Beschreibung", "Description"));
        Grid.SetColumn(key, 0);
        Grid.SetColumn(name, 1);
        Grid.SetColumn(type, 2);
        Grid.SetColumn(description, 3);
        grid.Children.Add(key);
        grid.Children.Add(name);
        grid.Children.Add(type);
        grid.Children.Add(description);
        foreach (var control in new Control[] { name, type, description })
        {
            control.GotFocus += (_, _) => Select(_rowPanel.Children.IndexOf(grid));
        }

        name.LostFocus += (_, _) => SetName(_rowPanel.Children.IndexOf(grid), name.Text);
        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                SetName(_rowPanel.Children.IndexOf(grid), name.Text);
                type.Focus();
                e.Handled = true;
            }
        };
        type.SelectionChanged += (_, _) =>
        {
            if (!_filling && type.SelectedItem is string choice)
            {
                SetType(_rowPanel.Children.IndexOf(grid), choice);
            }
        };
        description.LostFocus += (_, _) => Change(_rowPanel.Children.IndexOf(grid), field => field with { Description = Empty(description.Text) });
        return grid;
    }

    private static string? Empty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private void SetName(int index, string? text)
    {
        var name = (text ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return;
        }

        if (index >= _rows.Count)
        {
            _rows.Add(new DesignRow(new FieldSchema(name, FieldType.ShortText), null, false, FieldIndexing.None));
            _changed = true;
            Rebuild();
            Select(index);
            ((Control)((Grid)_rowPanel.Children[index]).Children[2]).Focus();
            return;
        }

        Change(index, field => field with { Name = name });
    }

    private void SetType(int index, string choice)
    {
        if (index >= _rows.Count)
        {
            var name = NewFieldName();
            _rows.Add(new DesignRow(new FieldSchema(name, FieldType.ShortText), null, false, FieldIndexing.None));
            Rebuild();
        }

        Change(index, field =>
        {
            var type = FieldTypes.TypeOfChoice(choice);
            if (choice == T("Zahl", "Number") && FieldTypes.NumberSizeName(field.Type) is not null && !field.IsAutoNumber)
            {
                type = field.Type;
            }

            return field with
            {
                Type = type,
                IsAutoNumber = choice == T("AutoWert", "AutoNumber"),
                Expression = choice == T("Berechnet", "Calculated") ? field.Expression ?? "0" : null,
                Size = type == FieldType.ShortText ? Math.Clamp(field.Size, 1, 255) : field.Size,
            };
        });
        Select(index);
    }

    private string NewFieldName()
    {
        for (var number = 1; ; number++)
        {
            var name = T("Feld", "Field") + number.ToString(CultureInfo.InvariantCulture);
            if (_rows.All(r => !string.Equals(r.Field.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return name;
            }
        }
    }

    private void Change(int index, Func<FieldSchema, FieldSchema> change)
    {
        if (_filling || index < 0 || index >= _rows.Count)
        {
            return;
        }

        var before = _rows[index].Field;
        var after = change(before);
        if (after == before)
        {
            return;
        }

        _rows[index].Field = after;
        _changed = true;
        _acceptLosses = false;
        if (index == _current)
        {
            ShowProperties();
        }

        _editor.ViewStateChanged(this);
    }

    /// <summary>Chooses the field whose properties show below.</summary>
    public void Select(int index)
    {
        if (index == _current && index >= 0)
        {
            return;
        }

        _current = index;
        for (var at = 0; at < _rowPanel.Children.Count; at++)
        {
            var grid = (Grid)_rowPanel.Children[at];
            if (at == index)
            {
                grid.Use(Panel.BackgroundProperty, "Mat.AccentSoft");
            }
            else
            {
                grid.Background = null;
            }
        }

        ShowProperties();
        _editor.ViewStateChanged(this);
    }

    // ---------------------------------------------------------------- commands of the design tab

    /// <summary>Primärschlüssel: the chosen field becomes the key (or the only key field stops being one).</summary>
    public void TogglePrimaryKey()
    {
        if (_current < 0 || _current >= _rows.Count)
        {
            return;
        }

        var wasKey = _rows[_current].IsKey;
        foreach (var row in _rows)
        {
            row.IsKey = false;
        }

        _rows[_current].IsKey = !wasKey;
        _rows[_current].Field = _rows[_current].Field with { Required = _rows[_current].IsKey || _rows[_current].Field.Required };
        _changed = true;
        var at = _current;
        Rebuild();
        _current = -1;
        Select(at);
    }

    public bool CurrentIsKey => _current >= 0 && _current < _rows.Count && _rows[_current].IsKey;

    public bool HasCurrentField => _current >= 0 && _current < _rows.Count;

    /// <summary>Zeilen einfügen: a new field above the chosen one.</summary>
    public void InsertRow()
    {
        var at = Math.Clamp(_current, 0, _rows.Count);
        _rows.Insert(at, new DesignRow(new FieldSchema(NewFieldName(), FieldType.ShortText), null, false, FieldIndexing.None));
        _changed = true;
        Rebuild();
        _current = -1;
        Select(at);
    }

    /// <summary>Zeilen löschen: the chosen field goes (with its values, when the design is applied).</summary>
    public void DeleteRow()
    {
        if (_current < 0 || _current >= _rows.Count)
        {
            return;
        }

        _rows.RemoveAt(_current);
        _changed = true;
        Rebuild();
        var next = Math.Min(_current, _rows.Count - 1);
        _current = -1;
        Select(next);
    }

    // ---------------------------------------------------------------- properties

    private void ShowProperties()
    {
        _filling = true;
        _properties.Children.Clear();
        _properties.RowDefinitions.Clear();
        if (_current < 0 || _current >= _rows.Count)
        {
            _propertiesTitle.Text = T("Feldeigenschaften", "Field Properties");
            _filling = false;
            return;
        }

        var row = _rows[_current];
        var field = row.Field;
        _propertiesTitle.Text = T($"Feldeigenschaften – {field.Name}", $"Field Properties – {field.Name}");
        void Add(string label, Control control)
        {
            var at = _properties.RowDefinitions.Count;
            _properties.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3) };
            Grid.SetRow(text, at);
            Grid.SetRow(control, at);
            Grid.SetColumn(control, 1);
            control.Margin = new Thickness(0, 2);
            AutomationProperties.SetName(control, label);
            _properties.Children.Add(text);
            _properties.Children.Add(control);
        }

        TextBox Text(string? value, Func<FieldSchema, string?, FieldSchema> apply)
        {
            var box = new TextBox { Text = value ?? string.Empty, MinHeight = 0 };
            box.LostFocus += (_, _) => Change(_current, f => apply(f, Empty(box.Text)));
            return box;
        }

        ComboBox Choice(IReadOnlyList<string> choices, string? selected, Action<string> apply)
        {
            var box = new ComboBox { ItemsSource = choices, SelectedItem = selected, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 0 };
            box.SelectionChanged += (_, _) =>
            {
                if (!_filling && box.SelectedItem is string choice)
                {
                    apply(choice);
                }
            };
            return box;
        }

        if (field.Type == FieldType.ShortText)
        {
            Add(T("Feldgröße", "Field Size"), Text(field.Size.ToString(CultureInfo.InvariantCulture), (f, text) =>
                int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) ? f with { Size = Math.Clamp(size, 1, 255) } : f));
        }

        if (FieldTypes.NumberSizeName(field.Type) is { } sizeName && !field.IsAutoNumber && field.Expression is null)
        {
            Add(T("Feldgröße", "Field Size"), Choice(FieldTypes.NumberSizeChoices, sizeName, choice => Change(_current, f => f with { Type = FieldTypes.TypeOfNumberSize(choice) })));
        }

        if (field.IsAutoNumber)
        {
            Add(T("Feldgröße", "Field Size"), Choice(["Long Integer", T("Replikations-ID", "Replication ID")], field.Type == FieldType.ReplicationId ? T("Replikations-ID", "Replication ID") : "Long Integer",
                choice => Change(_current, f => f with { Type = choice == T("Replikations-ID", "Replication ID") ? FieldType.ReplicationId : FieldType.Long })));
        }

        if (field.Type == FieldType.Decimal)
        {
            Add(T("Genauigkeit", "Precision"), Text(field.Precision.ToString(CultureInfo.InvariantCulture), (f, text) =>
                int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? f with { Precision = Math.Clamp(p, 1, 28) } : f));
            Add(T("Dezimalstellen (Skalierung)", "Scale"), Text(field.Scale.ToString(CultureInfo.InvariantCulture), (f, text) =>
                int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? f with { Scale = Math.Clamp(s, 0, f.Precision) } : f));
        }

        if (field.Expression is not null)
        {
            Add(T("Ausdruck", "Expression"), Text(field.Expression, (f, text) => f with { Expression = text ?? "0" }));
        }

        var formats = field.Type switch
        {
            FieldType.DateTime => IsGerman
                ? new[] { "", "Standarddatum", "Datum, lang", "Datum, mittel", "Datum, kurz", "Zeit, lang", "Zeit, mittel", "Zeit, kurz" }
                : new[] { "", "General Date", "Long Date", "Medium Date", "Short Date", "Long Time", "Medium Time", "Short Time" },
            FieldType.YesNo => IsGerman ? new[] { "", "Ja/Nein", "Wahr/Falsch", "Ein/Aus" } : new[] { "", "Yes/No", "True/False", "On/Off" },
            _ when FieldTypes.IsNumeric(field.Type) => IsGerman
                ? new[] { "", "Allgemeine Zahl", "Währung", "Euro", "Festkommazahl", "Standardzahl", "Prozentzahl", "Exponentialzahl" }
                : new[] { "", "General Number", "Currency", "Euro", "Fixed", "Standard", "Percent", "Scientific" },
            _ => null,
        };
        if (formats is not null)
        {
            var formatBox = new ComboBox { ItemsSource = formats, SelectedItem = formats.Contains(DisplayFormat(field.Format)) ? DisplayFormat(field.Format) : string.Empty, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 0 };
            formatBox.SelectionChanged += (_, _) =>
            {
                if (!_filling && formatBox.SelectedItem is string format)
                {
                    Change(_current, f => f with { Format = format.Length == 0 ? null : StoredFormat(format) });
                }
            };
            Add("Format", formatBox);
        }
        else if (FieldTypes.IsText(field.Type))
        {
            Add("Format", Text(field.Format, (f, text) => f with { Format = text }));
        }

        if (FieldTypes.IsNumeric(field.Type) && field.Type is not (FieldType.Byte or FieldType.Integer or FieldType.Long or FieldType.BigInt))
        {
            Add(T("Dezimalstellenanzeige", "Decimal Places"), Choice([T("Automatisch", "Auto"), "0", "1", "2", "3", "4", "5", "6"], field.DecimalPlaces?.ToString(CultureInfo.InvariantCulture) ?? T("Automatisch", "Auto"),
                choice => Change(_current, f => f with { DecimalPlaces = int.TryParse(choice, out var places) ? places : null })));
        }

        Add(T("Beschriftung", "Caption"), Text(field.Caption, (f, text) => f with { Caption = text }));
        if (!field.IsAutoNumber && field.Expression is null && !FieldTypes.IsReadOnlyInDatasheet(field.Type))
        {
            Add(T("Standardwert", "Default Value"), Text(field.DefaultValue, (f, text) => f with { DefaultValue = text }));
            Add(T("Gültigkeitsregel", "Validation Rule"), Text(field.ValidationRule, (f, text) => f with { ValidationRule = text }));
            Add(T("Gültigkeitsmeldung", "Validation Text"), Text(field.ValidationText, (f, text) => f with { ValidationText = text }));
            Add(T("Eingabe erforderlich", "Required"), Choice([T("Nein", "No"), T("Ja", "Yes")], field.Required ? T("Ja", "Yes") : T("Nein", "No"), choice => Change(_current, f => f with { Required = choice == T("Ja", "Yes") })));
        }

        if (FieldTypes.IsText(field.Type))
        {
            Add(T("Leere Zeichenfolge", "Allow Zero Length"), Choice([T("Nein", "No"), T("Ja", "Yes")], field.AllowZeroLength ? T("Ja", "Yes") : T("Nein", "No"), choice => Change(_current, f => f with { AllowZeroLength = choice == T("Ja", "Yes") })));
        }

        if (field.Type is not (FieldType.OleObject or FieldType.Attachment or FieldType.LongText or FieldType.Binary) && field.Expression is null)
        {
            var indexChoices = new[] { T("Nein", "No"), T("Ja (Duplikate möglich)", "Yes (Duplicates OK)"), T("Ja (Ohne Duplikate)", "Yes (No Duplicates)") };
            Add(T("Indiziert", "Indexed"), Choice(indexChoices, row.IsKey ? indexChoices[2] : indexChoices[(int)row.Indexing], choice =>
            {
                if (_current >= 0 && _current < _rows.Count)
                {
                    _rows[_current].Indexing = (FieldIndexing)Array.IndexOf(indexChoices, choice);
                    _changed = true;
                    _editor.ViewStateChanged(this);
                }
            }));
        }

        _filling = false;
    }

    private static string DisplayFormat(string? format) => !IsGerman ? format ?? string.Empty : format switch
    {
        null => string.Empty,
        "General Date" => "Standarddatum",
        "Long Date" => "Datum, lang",
        "Medium Date" => "Datum, mittel",
        "Short Date" => "Datum, kurz",
        "Long Time" => "Zeit, lang",
        "Medium Time" => "Zeit, mittel",
        "Short Time" => "Zeit, kurz",
        "Yes/No" => "Ja/Nein",
        "True/False" => "Wahr/Falsch",
        "On/Off" => "Ein/Aus",
        "General Number" => "Allgemeine Zahl",
        "Currency" => "Währung",
        "Fixed" => "Festkommazahl",
        "Standard" => "Standardzahl",
        "Percent" => "Prozentzahl",
        "Scientific" => "Exponentialzahl",
        _ => format,
    };

    /// <summary>Access stores the named formats in English (the German names are what its UI shows; the English UI shows the stored names).</summary>
    private static string StoredFormat(string format) => format switch
    {
        "Standarddatum" => "General Date",
        "Datum, lang" => "Long Date",
        "Datum, mittel" => "Medium Date",
        "Datum, kurz" => "Short Date",
        "Zeit, lang" => "Long Time",
        "Zeit, mittel" => "Medium Time",
        "Zeit, kurz" => "Short Time",
        "Ja/Nein" => "Yes/No",
        "Wahr/Falsch" => "True/False",
        "Ein/Aus" => "On/Off",
        "Allgemeine Zahl" => "General Number",
        "Währung" => "Currency",
        "Festkommazahl" => "Fixed",
        "Standardzahl" => "Standard",
        "Prozentzahl" => "Percent",
        "Exponentialzahl" => "Scientific",
        _ => format,
    };

    // ---------------------------------------------------------------- applying

    /// <summary>The design as a table schema (the key and the single-field indexes from the rows; other indexes of the table are kept).</summary>
    public TableSchema Design()
    {
        var old = _tableName is null ? null : _editor.Session.Schema.Table(_tableName);
        var fields = _rows.Select(r => r.Field).ToList();
        var indexes = new List<IndexSchema>();
        var key = _rows.Where(r => r.IsKey).Select(r => new IndexColumn(r.Field.Name)).ToList();
        if (key.Count > 0)
        {
            indexes.Add(new IndexSchema("PrimaryKey", key, IsUnique: true, IsPrimary: true) { Source = old?.PrimaryKey?.Source });
        }

        foreach (var row in _rows.Where(r => r.Indexing != FieldIndexing.None && !r.IsKey))
        {
            var existing = old?.Indexes.FirstOrDefault(i => !i.IsPrimary && i.Columns.Count == 1 && string.Equals(i.Columns[0].Field, row.Source, StringComparison.OrdinalIgnoreCase));
            indexes.Add(new IndexSchema(existing?.Name ?? row.Field.Name, [new IndexColumn(row.Field.Name)], row.Indexing == FieldIndexing.Unique) { Source = existing?.Source });
        }

        // indexes over several fields stay (renamed fields follow, removed fields take their index with them)
        if (old is not null)
        {
            foreach (var index in old.Indexes.Where(i => !i.IsPrimary && (i.Columns.Count > 1 || i.IsForeignKey)))
            {
                var columns = index.Columns.Select(c => _rows.FirstOrDefault(r => string.Equals(r.Source, c.Field, StringComparison.OrdinalIgnoreCase)) is { } r ? c with { Field = r.Field.Name } : null).ToList();
                if (columns.All(c => c is not null))
                {
                    indexes.Add(index with { Columns = columns! });
                }
            }
        }

        return new TableSchema(_tableName ?? string.Empty, fields) { Indexes = indexes, Description = Description ?? old?.Description, Source = old?.Source, SourceSql = old?.SourceSql };
    }

    public bool Leave()
    {
        // the field that has the keyboard writes its text first
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox { IsFocused: true } box && Avalonia.VisualTree.VisualExtensions.IsVisualAncestorOf(this, box))
        {
            _editor.Window.Focus();
        }

        if (!_changed)
        {
            return true;
        }

        var session = _editor.Session;
        try
        {
            if (_tableName is null)
            {
                if (_rows.Count == 0)
                {
                    return true;
                }

                var name = session.FreeName(T("Tabelle", "Table"));
                session.CreateTable(Design() with { Name = name });
                _tableName = name;
            }
            else
            {
                var design = Design() with { Name = _tableName };
                var sources = _rows.Where(r => r.Source is not null).ToDictionary(r => r.Field.Name, r => r.Source!, StringComparer.OrdinalIgnoreCase);
                if (!_acceptLosses && session.CountLostValues(_tableName, design, sources) is var lost and > 0)
                {
                    _editor.Window.ShowMessage(T($"Beim Ändern des Entwurfs gehen {lost} Werte verloren, die nicht zum neuen Datentyp oder zur Feldgröße passen.",
                            lost == 1 ? "Changing the design loses 1 value that doesn’t fit the new data type or field size." : $"Changing the design loses {lost} values that don’t fit the new data type or field size."),
                        InfoSeverity.Warning, isClosable: true, T("Trotzdem ändern", "Change Anyway"), () =>
                        {
                            _acceptLosses = true;
                            _editor.Window.ShowMessage(null);
                            Leave();
                        });
                    return false;
                }

                session.ChangeTable(_tableName, design, sources);
            }
        }
        catch (BusinessException exception)
        {
            _editor.Window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
            return false;
        }

        _changed = false;
        _acceptLosses = false;
        var table = session.Schema.Table(_tableName!)!;
        _rows.Clear();
        foreach (var field in table.Fields)
        {
            _rows.Add(new DesignRow(field, field.Name, table.PrimaryKeyFields.Contains(field.Name, StringComparer.OrdinalIgnoreCase), table.IndexingOf(field.Name)));
        }

        Rebuild();
        var current = _current;
        _current = -1;
        Select(Math.Min(current, _rows.Count - 1));
        return true;
    }
}
