using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MatDesktop;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Controls;

namespace ThixData.Editor;

/// <summary>
/// A query: its SQL-Ansicht (the statement in the database's dialect – Access SQL in an Access file) and its Datenblattansicht (the result,
/// read-only). Ausführen (!) runs it: a selection shows its rows, an action query changes the data as one undoable step and says how many
/// records it changed. Parameters are asked for like Access does. The SQL is saved into the query when the view is left.
/// </summary>
public sealed class QueryView : DockPanel, IObjectView
{
    private readonly DataEditor _editor;
    private readonly TextBox _sql = new()
    {
        AcceptsReturn = true,
        AcceptsTab = false,
        TextWrapping = TextWrapping.Wrap,
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(16, 12),
    };
    private readonly ContentControl _host = new();
    private string? _queryName;
    private string _savedSql;
    private DatasheetView? _result;

    /// <summary>A saved query (<paramref name="query"/>) or a new one (null), shown in <paramref name="view"/>.</summary>
    public QueryView(DataEditor editor, QuerySchema? query, DataView view)
    {
        _editor = editor;
        _queryName = query?.Name;
        _savedSql = query?.Sql ?? string.Empty;
        _sql.Text = _savedSql.Length > 0 ? _savedSql : editor.Session.IsSqliteFile ? "SELECT " : "SELECT ";
        _sql.Use(TextBox.FontFamilyProperty, "Mat.Mono");
        _sql.Use(TextBox.BackgroundProperty, "Mat.Surface");
        AutomationProperties.SetName(_sql, "SQL-Anweisung");
        _sql.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                _ = RunAsync();
                e.Handled = true;
            }
        };
        Children.Add(_host);
        View = view;
        if (view == DataView.Datasheet && _savedSql.Length > 0)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RunAsync());
            _host.Content = Placeholder("Die Abfrage wird ausgeführt …");
        }
        else
        {
            View = DataView.Sql;
            _host.Content = _sql;
        }
    }

    public string ObjectName => _queryName ?? "Neue Abfrage";

    public DataObjectKind Kind => DataObjectKind.Query;

    public DataView View { get; private set; }

    public string ViewName => View == DataView.Sql ? "SQL-Ansicht" : "Datenblattansicht";

    public Control Control => this;

    public TextBox SqlBox => _sql;

    /// <summary>The datasheet of the last result (null before one).</summary>
    public DatasheetView? Result => _result;

    /// <summary>The query's name (null while a new query has not been saved).</summary>
    public string? QueryName => _queryName;

    public void FocusView()
    {
        if (View == DataView.Sql)
        {
            _sql.Focus();
        }
        else
        {
            _result?.FocusView();
        }
    }

    public void ApplyZoom(double zoom)
    {
        _sql.FontSize = 13 * zoom / 100;
        _result?.ApplyZoom(zoom);
    }

    public void Renamed(string newName) => _queryName = newName;

    public void Refresh(DataChange change)
    {
        if (_queryName is not null && _editor.Session.Schema.Query(_queryName) is { } query && View == DataView.Sql && _sql.Text == _savedSql)
        {
            _savedSql = query.Sql;
            _sql.Text = query.Sql;
        }
    }

    private static Control Placeholder(string text) =>
        new TextBlock { Text = text, Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");

    /// <summary>SQL-Ansicht.</summary>
    public void ShowSql()
    {
        View = DataView.Sql;
        _host.Content = _sql;
        _editor.ViewStateChanged(this);
        _sql.Focus();
    }

    /// <summary>Ausführen (!): runs the SQL as it is in the view (parameters asked for); a selection is shown as the Datenblattansicht.</summary>
    public async Task<QueryResult?> RunAsync()
    {
        var sql = _sql.Text ?? string.Empty;
        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in _editor.Session.DeclaredParameters(sql))
        {
            if (await AskParameterAsync(name) is not { } value)
            {
                return null;
            }

            parameters[name] = value.Value;
        }

        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                var result = _editor.Session.Run(sql, parameters, _queryName);
                ShowResult(result);
                return result;
            }
            catch (ParameterRequiredException missing)
            {
                if (await AskParameterAsync(missing.Name) is not { } value)
                {
                    return null;
                }

                parameters[missing.Name] = value.Value;
            }
            catch (BusinessException exception)
            {
                _editor.Window.ShowMessage(exception.Message, InfoSeverity.Error, isClosable: true);
                if (View != DataView.Sql)
                {
                    ShowSql();
                }

                return null;
            }
        }

        return null;
    }

    private async Task<(object? Value, bool Given)?> AskParameterAsync(string name)
    {
        if (_editor.ParameterAnswerForTests is { } answer)
        {
            return (answer(name), true);
        }

        var dialog = new ParameterDialog(name);
        return await dialog.ShowAsync(_editor.Window) ? (dialog.Value, true) : null;
    }

    private void ShowResult(QueryResult result)
    {
        if (result.IsAction)
        {
            var text = result.Kind switch
            {
                QueryKind.Update => $"{result.AffectedRows} Datensätze wurden aktualisiert.",
                QueryKind.Delete => $"{result.AffectedRows} Datensätze wurden gelöscht.",
                QueryKind.Append => $"{result.AffectedRows} Datensätze wurden angefügt.",
                QueryKind.MakeTable => $"Die Tabelle wurde mit {result.AffectedRows} Datensätzen erstellt.",
                _ => "Die Anweisung wurde ausgeführt.",
            };
            _editor.Window.ShowMessage(text + " Rückgängig (Strg+Z) nimmt die Änderung zurück.", InfoSeverity.Success, isClosable: true);
            return;
        }

        _result = new DatasheetView(_editor, new ResultDatasheetSource(result), ObjectName, DataObjectKind.Query);
        _result.ApplyZoom(_editor.Zoom);
        _host.Content = _result;
        View = DataView.Datasheet;
        if (result.IsTruncated)
        {
            _editor.Window.ShowMessage($"Die Abfrage liefert mehr als {DataSession.MaxResultRows:N0} Datensätze; ThixData zeigt die ersten.".Replace(",", ".", StringComparison.Ordinal),
                InfoSeverity.Info, isClosable: true);
        }

        _editor.ViewStateChanged(this);
    }

    /// <summary>Saves the SQL into the query (a new query gets a free name "Abfrage1" …); false when the database refused it.</summary>
    public bool Leave()
    {
        var sql = (_sql.Text ?? string.Empty).Trim();
        if (sql == _savedSql.Trim() || sql.Length == 0 || sql.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            var session = _editor.Session;
            var kind = KindOf(sql);
            if (_queryName is null)
            {
                var name = session.FreeName("Abfrage");
                session.SaveQuery(new QuerySchema(name, sql, kind));
                _queryName = name;
            }
            else
            {
                var existing = session.Schema.Query(_queryName);
                session.SaveQuery((existing ?? new QuerySchema(_queryName, sql)) with { Sql = sql, Kind = kind }, _queryName);
            }

            _savedSql = sql;
            return true;
        }
        catch (BusinessException exception)
        {
            _editor.Window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
            return false;
        }
    }

    /// <summary>What a statement does, by its first words.</summary>
    public static QueryKind KindOf(string sql)
    {
        var text = sql.TrimStart();
        if (text.StartsWith("PARAMETERS", StringComparison.OrdinalIgnoreCase) && text.IndexOf(';', StringComparison.Ordinal) is var end and > 0)
        {
            text = text[(end + 1)..].TrimStart();
        }

        static bool Starts(string text, string word) => text.StartsWith(word, StringComparison.OrdinalIgnoreCase);
        if (Starts(text, "TRANSFORM"))
        {
            return QueryKind.Crosstab;
        }

        if (Starts(text, "INSERT"))
        {
            return QueryKind.Append;
        }

        if (Starts(text, "UPDATE"))
        {
            return QueryKind.Update;
        }

        if (Starts(text, "DELETE"))
        {
            return QueryKind.Delete;
        }

        if (Starts(text, "CREATE") || Starts(text, "ALTER") || Starts(text, "DROP"))
        {
            return QueryKind.DataDefinition;
        }

        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"\bINTO\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            return QueryKind.MakeTable;
        }

        return text.Contains(" UNION ", StringComparison.OrdinalIgnoreCase) ? QueryKind.Union : QueryKind.Select;
    }
}
