using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using MatDesktop;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixData.Core.Store;
using ThixOffice.Core.Models;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Dialogs;

namespace ThixData.Editor;

/// <summary>Textfilter / Zahlenfilter / Datumsfilter of a column: the comparison and the value.</summary>
public sealed class FilterDialog : OfficeDialog
{
    private readonly FieldSchema _field;
    private readonly ComboBox _operator = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly TextBox _value = new();
    private readonly MatFormField _valueField;
    private readonly List<(string Label, FilterOperator Operator)> _choices;

    public FilterDialog(FieldSchema field)
        : base(FieldTypes.IsText(field.Type) ? T("Textfilter", "Text Filter") : field.Type == FieldType.DateTime ? T("Datumsfilter", "Date Filter") : T("Zahlenfilter", "Number Filter"), 420)
    {
        _field = field;
        _choices = FieldTypes.IsText(field.Type)
            ?
            [
                (T("Enthält", "Contains"), FilterOperator.Contains), (T("Enthält nicht", "Does Not Contain"), FilterOperator.NotContains), (T("Beginnt mit", "Begins With"), FilterOperator.StartsWith),
                (T("Endet mit", "Ends With"), FilterOperator.EndsWith), (T("Ist gleich", "Equals"), FilterOperator.Equals), (T("Ist nicht gleich", "Does Not Equal"), FilterOperator.NotEquals),
                (T("Ist leer", "Is Blank"), FilterOperator.IsNull), (T("Ist nicht leer", "Is Not Blank"), FilterOperator.IsNotNull),
            ]
            :
            [
                (T("Ist gleich", "Equals"), FilterOperator.Equals), (T("Ist nicht gleich", "Does Not Equal"), FilterOperator.NotEquals), (T("Kleiner als", "Less Than"), FilterOperator.Less),
                (T("Kleiner oder gleich", "Less Than or Equal To"), FilterOperator.LessOrEqual), (T("Größer als", "Greater Than"), FilterOperator.Greater), (T("Größer oder gleich", "Greater Than or Equal To"), FilterOperator.GreaterOrEqual),
                (T("Ist leer", "Is Blank"), FilterOperator.IsNull), (T("Ist nicht leer", "Is Not Blank"), FilterOperator.IsNotNull),
            ];
        foreach (var (label, _) in _choices)
        {
            _operator.Items.Add(label);
        }

        _operator.SelectedIndex = 0;
        _operator.SelectionChanged += (_, _) => _value.IsEnabled = _choices[Math.Max(0, _operator.SelectedIndex)].Operator is not (FilterOperator.IsNull or FilterOperator.IsNotNull);
        _valueField = Field(T("Wert", "Value"), _value);
        SetBody(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = T($"Datensätze anzeigen, deren „{field.Heading}“ …", $"Show records whose “{field.Heading}” …"), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                Field(T("Vergleich", "Comparison"), _operator),
                _valueField,
            },
        });
        Opened += (_, _) => _value.Focus();
    }

    /// <summary>The filter after OK.</summary>
    public RowFilter? Result { get; private set; }

    public ComboBox OperatorBox => _operator;

    public TextBox ValueBox => _value;

    protected override bool Apply()
    {
        var choice = _choices[Math.Max(0, _operator.SelectedIndex)].Operator;
        if (choice is FilterOperator.IsNull or FilterOperator.IsNotNull)
        {
            Result = new RowFilter(_field.Name, choice);
            return true;
        }

        try
        {
            var value = choice is FilterOperator.Contains or FilterOperator.NotContains or FilterOperator.StartsWith or FilterOperator.EndsWith
                ? _value.Text ?? string.Empty
                : FieldValues.Parse(_field with { Size = 255, AllowZeroLength = true }, _value.Text);
            Result = new RowFilter(_field.Name, choice, value);
            return true;
        }
        catch (BusinessException exception)
        {
            _valueField.Error = exception.Message;
            return false;
        }
    }
}

/// <summary>Parameterwert eingeben: the value of one parameter of a query (numbers and dates read the German way, else text).</summary>
public sealed class ParameterDialog : OfficeDialog
{
    private readonly TextBox _value = new();

    public ParameterDialog(string name)
        : base(T("Parameterwert eingeben", "Enter Parameter Value"), 420)
    {
        Name = name;
        SetBody(Field(name, _value));
        Opened += (_, _) => _value.Focus();
    }

    public new string Name { get; }

    public TextBox ValueBox => _value;

    public object? Value { get; private set; }

    protected override bool Apply()
    {
        Value = ValueOf(_value.Text);
        return true;
    }

    /// <summary>What a typed parameter is: a number, a date, else the text (empty: Null).</summary>
    public static object? ValueOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        if (long.TryParse(trimmed, NumberStyles.Integer, FieldValues.Culture, out var whole))
        {
            return whole;
        }

        if (double.TryParse(trimmed, NumberStyles.Float, FieldValues.Culture, out var number))
        {
            return number;
        }

        if (trimmed.Contains('.', StringComparison.Ordinal) && DateTime.TryParse(trimmed, FieldValues.Culture, DateTimeStyles.AllowWhiteSpaces, out var date))
        {
            return date;
        }

        return text;
    }
}

/// <summary>Suchen und Ersetzen in a datasheet (Strg+F / Strg+H): what, with what, where.</summary>
public sealed class FindReplaceDialog : OfficeDialog
{
    private readonly DatasheetView _view;
    private readonly TextBox _find = new();
    private readonly TextBox _replace = new();
    private readonly ComboBox _scope = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, Items = { T("Aktuelles Feld", "Current field"), T("Aktuelles Dokument", "Current document") }, SelectedIndex = 1 };

    public FindReplaceDialog(DatasheetView view, bool replace)
        : base(replace ? T("Suchen und Ersetzen", "Find and Replace") : T("Suchen", "Find"), 460)
    {
        _view = view;
        OkButton.Content = new IconLabel { Icon = "search", Text = T("Weitersuchen", "Find Next") };
        var body = new StackPanel { Spacing = 10, Children = { Field(T("Suchen nach", "Find What"), _find), Field(T("Suchen in", "Look In"), _scope) } };
        if (replace)
        {
            body.Children.Insert(1, Field(T("Ersetzen durch", "Replace With"), _replace));
            var all = new Button { Content = new IconLabel { Icon = "replace", Text = T("Alle ersetzen", "Replace All") } };
            all.Click += (_, _) =>
            {
                var count = _view.ReplaceAll(_find.Text ?? string.Empty, _replace.Text ?? string.Empty, _scope.SelectedIndex == 0);
                _view.FocusView();
                Status.Text = count == 1 ? T("1 Ersetzung.", "1 replacement.") : T($"{count} Ersetzungen.", $"{count} replacements.");
            };
            AddAction(all);
        }

        body.Children.Add(Status);
        SetBody(body);
        Opened += (_, _) => _find.Focus();
    }

    public TextBlock Status { get; } = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    public TextBox FindBox => _find;

    public TextBox ReplaceBox => _replace;

    protected override bool Apply()
    {
        _view.FindNext(_find.Text ?? string.Empty, fromStart: false, currentColumnOnly: _scope.SelectedIndex == 0);
        return false; // stays open like Access's dialog
    }
}

/// <summary>Beziehung bearbeiten: the two tables, the field pairs, referential integrity and its cascades.</summary>
public sealed class RelationshipDialog : OfficeDialog
{
    private readonly DataSession _session;
    private readonly RelationshipSchema? _original;
    private readonly ComboBox _primaryTable = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly ComboBox _foreignTable = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly ComboBox _primaryField = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly ComboBox _foreignField = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly CheckBox _integrity = new() { Content = T("Mit referentieller Integrität", "Enforce Referential Integrity") };
    private readonly CheckBox _cascadeUpdate = new() { Content = T("Aktualisierungsweitergabe an verwandte Felder", "Cascade Update Related Fields") };
    private readonly CheckBox _cascadeDelete = new() { Content = T("Löschweitergabe an verwandte Datensätze", "Cascade Delete Related Records") };
    private readonly MatFormField _errorField;

    public RelationshipDialog(DataSession session, RelationshipSchema? relationship)
        : base(T("Beziehungen bearbeiten", "Edit Relationships"), 520)
    {
        _session = session;
        _original = relationship;
        foreach (var table in session.Schema.Tables)
        {
            _primaryTable.Items.Add(table.Name);
            _foreignTable.Items.Add(table.Name);
        }

        _primaryTable.SelectionChanged += (_, _) => Fill(_primaryField, _primaryTable);
        _foreignTable.SelectionChanged += (_, _) => Fill(_foreignField, _foreignTable);
        _integrity.IsCheckedChanged += (_, _) => _cascadeUpdate.IsEnabled = _cascadeDelete.IsEnabled = _integrity.IsChecked == true;
        _primaryTable.SelectedItem = relationship?.PrimaryTable ?? session.Schema.Tables.FirstOrDefault()?.Name;
        _foreignTable.SelectedItem = relationship?.ForeignTable ?? session.Schema.Tables.Skip(1).FirstOrDefault()?.Name ?? session.Schema.Tables.FirstOrDefault()?.Name;
        Fill(_primaryField, _primaryTable);
        Fill(_foreignField, _foreignTable);
        _primaryField.SelectedItem = relationship?.PrimaryFields.FirstOrDefault() ?? session.Schema.Table((string?)_primaryTable.SelectedItem ?? string.Empty)?.PrimaryKeyFields.FirstOrDefault();
        _foreignField.SelectedItem = relationship?.ForeignFields.FirstOrDefault() ?? GuessForeignField();
        _integrity.IsChecked = relationship?.EnforceIntegrity ?? true;
        _cascadeUpdate.IsChecked = relationship?.CascadeUpdates ?? false;
        _cascadeDelete.IsChecked = relationship?.CascadeDeletes ?? false;
        _errorField = new MatFormField { Content = new StackPanel { Spacing = 6, Children = { _integrity, _cascadeUpdate, _cascadeDelete } } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        void Put(Control control, int row, int column)
        {
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            grid.Children.Add(control);
        }

        Put(Field(T("Tabelle (1-Seite)", "Table (one side)"), _primaryTable), 0, 0);
        Put(Field(T("Verwandte Tabelle (n-Seite)", "Related table (many side)"), _foreignTable), 0, 2);
        Put(Field(T("Feld", "Field"), _primaryField), 1, 0);
        Put(Field(T("Feld", "Field"), _foreignField), 1, 2);
        SetBody(new StackPanel { Spacing = 12, Children = { grid, _errorField } });
    }

    /// <summary>The relationship after OK.</summary>
    public RelationshipSchema? Result { get; private set; }

    private void Fill(ComboBox fields, ComboBox table)
    {
        var selected = fields.SelectedItem as string;
        fields.Items.Clear();
        foreach (var field in _session.Schema.Table((string?)table.SelectedItem ?? string.Empty)?.Fields ?? [])
        {
            fields.Items.Add(field.Name);
        }

        fields.SelectedItem = selected is not null && fields.Items.Contains(selected) ? selected : fields.Items.Count > 0 ? fields.Items[0] : null;
    }

    private string? GuessForeignField()
    {
        var key = _primaryField.SelectedItem as string;
        var foreign = _session.Schema.Table((string?)_foreignTable.SelectedItem ?? string.Empty);
        return foreign?.Fields.FirstOrDefault(f => string.Equals(f.Name, key, StringComparison.OrdinalIgnoreCase)
                                                   || string.Equals(f.Name, (string?)_primaryTable.SelectedItem + key, StringComparison.OrdinalIgnoreCase))?.Name
               ?? foreign?.Fields.FirstOrDefault()?.Name;
    }

    protected override bool Apply()
    {
        if (_primaryTable.SelectedItem is not string primary || _foreignTable.SelectedItem is not string foreign
            || _primaryField.SelectedItem is not string primaryField || _foreignField.SelectedItem is not string foreignField)
        {
            _errorField.Error = T("Wählen Sie beide Tabellen und je ein Feld.", "Choose both tables and one field each.");
            return false;
        }

        var relationship = new RelationshipSchema(_original?.Name ?? primary + foreign, primary, [primaryField], foreign, [foreignField],
            _integrity.IsChecked == true, _cascadeUpdate.IsChecked == true && _integrity.IsChecked == true, _cascadeDelete.IsChecked == true && _integrity.IsChecked == true);
        var others = _session.Schema.Relationships.Where(r => !ReferenceEquals(r, _original)).ToList();
        try
        {
            _session.SetRelationships([.. others, relationship]);
        }
        catch (BusinessException exception)
        {
            _errorField.Error = exception.Message;
            return false;
        }

        Result = relationship;
        return true;
    }
}
