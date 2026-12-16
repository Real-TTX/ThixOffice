using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixData.Core;
using ThixData.Core.Documents;
using ThixData.Core.Editing;
using ThixData.Core.Model;
using ThixOffice.Core.Models;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Controls;
using ThixOffice.Desktop.Dialogs;
using ThixOffice.Desktop.Shell;

namespace ThixData.Editor;

/// <summary>
/// ThixData's part of the window, laid out like Access: the Navigationsbereich at the left ("Alle Access-Objekte": Tabellen, Abfragen and what
/// the file has besides – Formulare, Berichte, Makros, Module, listed and kept), the open objects as tabs (Dokumente im Registerformat) with
/// their view (Datenblatt, Entwurf, SQL, Beziehungen), the status bar with the view's name. Commands act on the current tab.
/// </summary>
public sealed class DataEditor : OfficeEditor
{
    public const string ViewItem = "data.view";
    public const string CountItem = "data.count";

    private readonly Grid _root = new() { ColumnDefinitions = new ColumnDefinitions("240,*") };
    private readonly NavigationPane _navigation;
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    private readonly ContentControl _content = new();
    private readonly List<IObjectView> _open = [];
    private readonly Border _empty;
    private IObjectView? _current;
    private bool _stateQueued;

    public DataEditor(OfficeWindow window, DataDocument document)
    {
        Window = window;
        Document = document;
        _navigation = new NavigationPane(this);
        var tabBar = new Border { Child = new ScrollViewer { Content = _tabs, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }, BorderThickness = new Thickness(0, 0, 0, 1), MinHeight = 34 };
        tabBar.Use(Border.BackgroundProperty, "Mat.Bg");
        tabBar.Use(Border.BorderBrushProperty, "Mat.Border");
        _empty = new Border
        {
            Child = new StackPanel
            {
                Spacing = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new MatIcon { Icon = "database", Size = 40, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = T("Öffnen Sie eine Tabelle oder Abfrage im Navigationsbereich", "Open a table or query in the Navigation Pane"), HorizontalAlignment = HorizontalAlignment.Center }.Themed("MatText.SectionTitle"),
                    new TextBlock { Text = T("Doppelklick öffnet ein Objekt, Erstellen › Tabelle legt eine neue Tabelle an.", "A double-click opens an object, Create › Table makes a new table."), HorizontalAlignment = HorizontalAlignment.Center }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted"),
                },
            },
        };
        _empty.Use(Border.BackgroundProperty, "Mat.Bg");
        var area = new DockPanel();
        DockPanel.SetDock(tabBar, Dock.Top);
        area.Children.Add(tabBar);
        area.Children.Add(_content);
        Grid.SetColumn(area, 1);
        _root.Children.Add(_navigation);
        _root.Children.Add(area);
        _content.Content = _empty;
        window.StatusBar.View.ShowZoom = true;
        Attach(document.Session);
        document.SessionReplaced += OnSessionReplaced;
        Ui.Post(OpenFirstObject);
    }

    public OfficeWindow Window { get; }

    public DataDocument Document { get; }

    public DataSession Session => Document.Session;

    public override Control View => _root;

    public NavigationPane Navigation => _navigation;

    /// <summary>The objects open as tabs, in order.</summary>
    public IReadOnlyList<IObjectView> OpenObjects => _open;

    /// <summary>The tab shown.</summary>
    public IObjectView? Current => _current;

    /// <summary>The current tab as a datasheet (a table's or a query's result), or null.</summary>
    public DatasheetView? Datasheet => _current switch
    {
        DatasheetView datasheet => datasheet,
        QueryView { Result: { } result, View: DataView.Datasheet } => result,
        _ => null,
    };

    /// <summary>Tests answer the parameter questions of queries with this (name → value).</summary>
    public Func<string, object?>? ParameterAnswerForTests { get; set; }

    public override string? OpeningWarning => Document.Notes;

    public bool NavigationVisible => _navigation.IsVisible;

    private DataSession? _attached;

    private void Attach(DataSession session)
    {
        if (ReferenceEquals(_attached, session))
        {
            return;
        }

        if (_attached is not null)
        {
            _attached.Changed -= OnSessionChanged;
        }

        _attached = session;
        session.Changed += OnSessionChanged;
    }

    private void OnSessionReplaced(object? sender, EventArgs e) => Ui.Post(() =>
    {
        foreach (var view in _open.ToList())
        {
            CloseView(view, leave: false);
        }

        Attach(Session);
        _navigation.Refresh();
        OpenFirstObject();
        Window.Commands.Invalidate();
    });

    private void OnSessionChanged(object? sender, DataChange change)
    {
        if (change.Kind == DataChangeKind.Schema)
        {
            _navigation.Refresh();
            foreach (var view in _open.ToList())
            {
                if (view.Kind == DataObjectKind.Table && view is DatasheetView or TableDesignView { TableName: not null } && Session.Schema.Table(view.ObjectName) is null
                    || view.Kind == DataObjectKind.Query && view is QueryView { QueryName: { } name } && Session.Schema.Query(name) is null)
                {
                    CloseView(view, leave: false);
                }
            }
        }

        foreach (var view in _open)
        {
            view.Refresh(change);
        }

        ScheduleState();
    }

    private void OpenFirstObject()
    {
        if (_open.Count > 0)
        {
            return;
        }

        if (Document.StartTable is { } start && Session.Schema.Table(start) is { } first)
        {
            // a new database opens its first table like Access's "Leere Datenbank"
            Open(DataObjectKind.Table, first.Name, DataView.Datasheet);
        }

        _navigation.Refresh();
    }

    // ---------------------------------------------------------------- tabs

    /// <summary>Opens an object in a view (an open one comes to the front in that view).</summary>
    public IObjectView? Open(DataObjectKind kind, string name, DataView view)
    {
        var existing = _open.FirstOrDefault(v => v.Kind == kind && string.Equals(v.ObjectName, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null && (existing.View == view || kind == DataObjectKind.Relationships || view == DataView.Datasheet && existing.View is DataView.Datasheet))
        {
            Activate(existing);
            return existing;
        }

        if (existing is not null && !existing.Leave())
        {
            return null;
        }

        IObjectView? created = kind switch
        {
            DataObjectKind.Table when Session.Schema.Table(name) is { } table => view == DataView.Design
                ? new TableDesignView(this, table)
                : new DatasheetView(this, new TableDatasheetSource(Session, table.Name), table.Name, DataObjectKind.Table),
            DataObjectKind.Query when Session.Schema.Query(name) is { } query => new QueryView(this, query, view == DataView.Design ? DataView.Sql : view),
            DataObjectKind.Relationships => new RelationshipsView(this),
            DataObjectKind.Other => new ObjectInfoView(this, name),
            _ => null,
        };
        if (created is null)
        {
            return null;
        }

        created.ApplyZoom(Zoom);
        if (existing is not null)
        {
            var index = _open.IndexOf(existing);
            _open[index] = created;
        }
        else
        {
            _open.Add(created);
        }

        Activate(created);
        return created;
    }

    /// <summary>Opens a view made by a command (a new table's design, a new query).</summary>
    public void OpenNew(IObjectView view)
    {
        view.ApplyZoom(Zoom);
        _open.Add(view);
        Activate(view);
    }

    /// <summary>Shows a tab (the one shown before is left first; refused input keeps it).</summary>
    public bool Activate(IObjectView view)
    {
        if (_current is not null && !ReferenceEquals(_current, view) && _open.Contains(_current) && !_current.Leave())
        {
            return false;
        }

        _current = view;
        _content.Content = view.Control;
        RebuildTabs();
        ScheduleState();
        Ui.Post(view.FocusView);
        return true;
    }

    /// <summary>Closes a tab (its input is stored first).</summary>
    public bool Close(IObjectView view) => CloseView(view, leave: true);

    private bool CloseView(IObjectView view, bool leave)
    {
        if (leave && !view.Leave())
        {
            return false;
        }

        var index = _open.IndexOf(view);
        if (index < 0)
        {
            return true;
        }

        _open.RemoveAt(index);
        if (ReferenceEquals(_current, view))
        {
            _current = null;
            if (_open.Count > 0)
            {
                _current = _open[Math.Min(index, _open.Count - 1)];
                _content.Content = _current.Control;
            }
            else
            {
                _content.Content = _empty;
            }
        }

        RebuildTabs();
        ScheduleState();
        return true;
    }

    /// <summary>Switches the current object to another view (Ansicht: Datenblatt ⇄ Entwurf ⇄ SQL).</summary>
    public void SwitchView(DataView view)
    {
        if (_current is null || _current.View == view)
        {
            return;
        }

        switch (_current)
        {
            case QueryView query when view == DataView.Sql:
                query.ShowSql();
                return;
            case QueryView query when view == DataView.Datasheet:
                _ = query.RunAsync();
                return;
            case TableDesignView { TableName: null } design:
                if (design.Leave() && design.TableName is { } created)
                {
                    var index = _open.IndexOf(design);
                    var datasheet = new DatasheetView(this, new TableDatasheetSource(Session, created), created, DataObjectKind.Table);
                    datasheet.ApplyZoom(Zoom);
                    _open[index] = datasheet;
                    _current = null;
                    Activate(datasheet);
                }

                return;
        }

        if (_current.Kind == DataObjectKind.Table)
        {
            var name = _current.ObjectName;
            if (!_current.Leave())
            {
                return;
            }

            var index = _open.IndexOf(_current);
            IObjectView next = view == DataView.Design
                ? new TableDesignView(this, Session.TableOf(name))
                : new DatasheetView(this, new TableDatasheetSource(Session, name), name, DataObjectKind.Table);
            next.ApplyZoom(Zoom);
            _open[index] = next;
            _current = null;
            Activate(next);
        }
    }

    private void RebuildTabs()
    {
        _tabs.Children.Clear();
        foreach (var view in _open)
        {
            var isCurrent = ReferenceEquals(view, _current);
            var icon = new MatIcon { Icon = IconOf(view.Kind), Size = 14, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { Text = view.ObjectName, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
            var close = new Button { Content = new MatIcon { Icon = "x", Size = 12 }, Width = 20, Height = 20, MinHeight = 0, Padding = new Thickness(0) }.Themed("MatButton.Ghost");
            AutomationProperties.SetName(close, T($"{view.ObjectName} schließen", $"Close {view.ObjectName}"));
            ToolTip.SetTip(close, T($"{view.ObjectName} schließen", $"Close {view.ObjectName}"));
            close.Click += (_, _) => Close(view);
            var tab = new Border
            {
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, label, close } },
                Padding = new Thickness(10, 4, 4, 4),
                BorderThickness = new Thickness(0, 0, 0, isCurrent ? 2 : 0),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            if (isCurrent)
            {
                tab.Use(Border.BackgroundProperty, "Mat.Surface");
                tab.Use(Border.BorderBrushProperty, "Mat.Accent");
            }

            AutomationProperties.SetName(tab, view.ObjectName);
            tab.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(tab).Properties.IsMiddleButtonPressed)
                {
                    Close(view);
                    return;
                }

                Activate(view);
            };
            _tabs.Children.Add(tab);
        }
    }

    internal static string IconOf(DataObjectKind kind) => kind switch
    {
        DataObjectKind.Table => "table",
        DataObjectKind.Query => "search",
        DataObjectKind.Relationships => "network",
        _ => "file",
    };

    // ---------------------------------------------------------------- state

    /// <summary>A view changed its state (selection, rows, filter): the ribbon, the contextual tabs and the status bar follow once per round.</summary>
    public void ViewStateChanged(IObjectView view) => ScheduleState();

    private void ScheduleState()
    {
        if (_stateQueued)
        {
            return;
        }

        _stateQueued = true;
        Ui.Post(() =>
        {
            _stateQueued = false;
            Window.Commands.Invalidate();
            UpdateContextTabs();
            UpdateStatus(Window.StatusBar);
        });
    }

    private void UpdateContextTabs()
    {
        var ribbon = Window.RibbonDefinition;
        if (_current is DatasheetView { Kind: DataObjectKind.Table })
        {
            ribbon.ShowContext(DataRibbon.TableContext);
        }
        else
        {
            ribbon.HideContext(DataRibbon.TableContext);
        }

        if (_current is TableDesignView)
        {
            ribbon.ShowContext(DataRibbon.DesignContext);
        }
        else
        {
            ribbon.HideContext(DataRibbon.DesignContext);
        }

        if (_current is QueryView)
        {
            ribbon.ShowContext(DataRibbon.QueryContext);
        }
        else
        {
            ribbon.HideContext(DataRibbon.QueryContext);
        }

        if (_current is RelationshipsView)
        {
            ribbon.ShowContext(DataRibbon.RelationshipsContext);
        }
        else
        {
            ribbon.HideContext(DataRibbon.RelationshipsContext);
        }
    }

    public override void UpdateStatus(OfficeStatusBar statusBar)
    {
        statusBar.SetItem(ViewItem, _current?.ViewName ?? T("Bereit", "Ready"));
        var datasheet = Datasheet;
        var text = datasheet is null ? string.Empty
            : datasheet.IsFiltered
                ? T($"Gefiltert: {datasheet.Source.Count:N0} Datensätze", datasheet.Source.Count == 1 ? "Filtered: 1 record" : $"Filtered: {datasheet.Source.Count:N0} records")
                : T($"{datasheet.Source.Count:N0} Datensätze", datasheet.Source.Count == 1 ? "1 record" : $"{datasheet.Source.Count:N0} records");
        if (datasheet is { Grid.Source.Fields.Count: > 0, Grid.IsNewRow: false } && datasheet.Grid.CurrentColumn < datasheet.Source.Fields.Count
            && datasheet.Source.Fields[datasheet.Grid.CurrentColumn].Description is { Length: > 0 } description)
        {
            text = description;
        }

        statusBar.SetItem(CountItem, IsGerman ? text.Replace(",", ".", StringComparison.Ordinal) : text, StatusBarSide.Left);
    }

    protected override void OnZoomChanged(double zoom)
    {
        foreach (var view in _open)
        {
            view.ApplyZoom(zoom);
        }
    }

    public override void FocusDocument()
    {
        if (_current is not null)
        {
            _current.FocusView();
        }
        else
        {
            _navigation.FocusList();
        }
    }

    /// <summary>Before a save: every open view stores its input (a design is applied, a query's SQL saved, a new row saved).</summary>
    /// <summary>The losses the user accepted last (asked again only when the set changes).</summary>
    private IReadOnlyList<string> _acceptedLosses = [];

    /// <summary>Every open view stores its input; then, when the file cannot hold everything (queries in Access files, Access's objects in SQLite), the user decides.</summary>
    public override async Task<bool> ConfirmSaveAsync(string path)
    {
        if (!LeaveAll())
        {
            return false;
        }

        if (ThixDataApp.Definition.SupportedTypeOf(path) is not { } type
            || Document.SaveLosses(type) is not { Count: > 0 } losses
            || !losses.Except(_acceptedLosses).Any())
        {
            return true;
        }

        var lost = string.Join(Environment.NewLine, losses.Select(loss => "• " + loss));
        var save = await QuestionDialog.AskAsync(Window, T($"Als {type.Description} speichern", $"Save as {type.Description}"),
            T($"Folgendes ist in der gespeicherten Datei nicht enthalten:{Environment.NewLine}{lost}{Environment.NewLine}{Environment.NewLine}Möchten Sie trotzdem speichern?",
                $"The saved file won’t contain the following:{Environment.NewLine}{lost}{Environment.NewLine}{Environment.NewLine}Do you want to save anyway?"),
            new DialogChoice(T("Trotzdem speichern", "Save Anyway"), "save", "MatButton.Primary", IsDefault: true),
            new DialogChoice(T("Abbrechen", "Cancel"), "x", IsCancel: true));
        if (save != 0)
        {
            return false;
        }

        _acceptedLosses = losses;
        return true;
    }

    /// <summary>Every open view stores its input; false when one refused (its tab comes to the front).</summary>
    public bool LeaveAll()
    {
        foreach (var view in _open.ToList())
        {
            if (!view.Leave())
            {
                Activate(view);
                return false;
            }
        }

        return true;
    }

    /// <summary>Navigationsbereich ein/aus (F11).</summary>
    public void ToggleNavigation()
    {
        _navigation.IsVisible = !_navigation.IsVisible;
        _root.ColumnDefinitions[0].Width = _navigation.IsVisible ? new GridLength(240) : new GridLength(0);
        ScheduleState();
    }

    public override void Detach()
    {
        if (_attached is not null)
        {
            _attached.Changed -= OnSessionChanged;
        }

        Document.SessionReplaced -= OnSessionReplaced;
    }

    // ---------------------------------------------------------------- objects

    /// <summary>Opens the object of the navigation pane the way a double click does (tables and queries: Datenblatt; an action query asks first).</summary>
    public async Task OpenFromNavigationAsync(NavigationItem item)
    {
        switch (item.Kind)
        {
            case DataObjectKind.Query when Session.Schema.Query(item.Name) is { IsAction: true } query:
                if (!await QuestionDialog.ConfirmAsync(Window, T("Aktionsabfrage ausführen", "Run Action Query"),
                        T($"Die Abfrage „{query.Name}“ ändert Daten ({ActionName(query.Kind)}). Möchten Sie sie ausführen? Rückgängig (Strg+Z) nimmt die Änderung zurück.",
                            $"The query “{query.Name}” changes data ({ActionName(query.Kind)}). Do you want to run it? Undo (Ctrl+Z) takes the change back."), T("Ausführen", "Run")))
                {
                    return;
                }

                var view = new QueryView(this, query, DataView.Sql);
                await view.RunAsync();
                return;
            default:
                Open(item.Kind, item.Name, DataView.Datasheet);
                return;
        }
    }

    private static string ActionName(QueryKind kind) => kind switch
    {
        QueryKind.Update => T("Aktualisierungsabfrage", "update query"),
        QueryKind.Delete => T("Löschabfrage", "delete query"),
        QueryKind.Append => T("Anfügeabfrage", "append query"),
        QueryKind.MakeTable => T("Tabellenerstellungsabfrage", "make-table query"),
        _ => T("Datendefinitionsabfrage", "data-definition query"),
    };

    /// <summary>Umbenennen of a table or query (F2 in the navigation pane).</summary>
    public async Task RenameAsync(NavigationItem item)
    {
        string? error = null;
        var text = item.Name;
        while (true)
        {
            var answer = await TextInputDialog.AskAsync(Window, item.Kind == DataObjectKind.Table ? T("Tabelle umbenennen", "Rename Table") : T("Abfrage umbenennen", "Rename Query"),
                T("Neuer Name", "New name"), text, T("Umbenennen", "Rename"), error);
            if (answer is null || answer == item.Name)
            {
                return;
            }

            try
            {
                var open = _open.FirstOrDefault(v => v.Kind == item.Kind && string.Equals(v.ObjectName, item.Name, StringComparison.OrdinalIgnoreCase));
                if (open is not null && !open.Leave())
                {
                    return;
                }

                if (item.Kind == DataObjectKind.Table)
                {
                    Session.RenameTable(item.Name, answer);
                }
                else
                {
                    Session.RenameQuery(item.Name, answer);
                }

                open?.Renamed(answer);
                RebuildTabs();
                _navigation.Refresh();
                return;
            }
            catch (BusinessException exception)
            {
                error = exception.Message;
                text = answer;
            }
        }
    }

    /// <summary>Löschen of a table or query (asks like Access; Rückgängig brings it back).</summary>
    public async Task DeleteAsync(NavigationItem item)
    {
        var relationships = item.Kind == DataObjectKind.Table
            ? Session.Schema.Relationships.Count(r => string.Equals(r.PrimaryTable, item.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(r.ForeignTable, item.Name, StringComparison.OrdinalIgnoreCase))
            : 0;
        var what = item.Kind == DataObjectKind.Table ? T("die Tabelle", "the table") : T("die Abfrage", "the query");
        var message = IsGerman
            ? $"Möchten Sie {what} „{item.Name}“ löschen?" + (relationships > 0 ? $" Ihre {relationships} Beziehung(en) werden mit gelöscht." : string.Empty) + " Rückgängig (Strg+Z) holt sie zurück."
            : $"Do you want to delete {what} “{item.Name}”?" + (relationships > 0 ? relationships == 1 ? " Its relationship is deleted with it." : $" Its {relationships} relationships are deleted with it." : string.Empty) + " Undo (Ctrl+Z) brings it back.";
        if (!await QuestionDialog.ConfirmAsync(Window, T("Löschen", "Delete"), message, T("Löschen", "Delete"), isDestructive: true))
        {
            return;
        }

        try
        {
            foreach (var view in _open.Where(v => v.Kind == item.Kind && string.Equals(v.ObjectName, item.Name, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                CloseView(view, leave: false);
            }

            if (item.Kind == DataObjectKind.Table)
            {
                Session.DeleteTable(item.Name);
            }
            else
            {
                Session.DeleteQuery(item.Name);
            }
        }
        catch (BusinessException exception)
        {
            Window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        }
    }

    /// <summary>Erstellen › Tabelle: a new table "TabelleN" with the AutoWert key "ID", open in the datasheet.</summary>
    public void CreateTable()
    {
        if (!LeaveCurrent())
        {
            return;
        }

        var name = Session.FreeName(T("Tabelle", "Table"));
        try
        {
            Session.CreateTable(DataDocument.BlankTable(name));
            Open(DataObjectKind.Table, name, DataView.Datasheet);
        }
        catch (BusinessException exception)
        {
            Window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        }
    }

    /// <summary>Erstellen › Tabellenentwurf: an empty design (the table is made when it is left with fields).</summary>
    public void CreateTableDesign()
    {
        if (LeaveCurrent())
        {
            OpenNew(new TableDesignView(this, null));
        }
    }

    /// <summary>Erstellen › Abfrageentwurf: a new query in the SQL-Ansicht.</summary>
    public void CreateQuery()
    {
        if (LeaveCurrent())
        {
            OpenNew(new QueryView(this, null, DataView.Sql));
        }
    }

    private bool LeaveCurrent() => _current is null || _current.Leave();
}

/// <summary>An object of the file ThixData lists but does not open (forms, reports, macros, modules).</summary>
public sealed class ObjectInfoView(DataEditor editor, string name) : Border, IObjectView
{
    private bool _built;

    public string ObjectName => name;

    public DataObjectKind Kind => DataObjectKind.Other;

    public DataView View => DataView.Info;

    public string ViewName => T("Nur gelistet", "Listed only");

    public Control Control
    {
        get
        {
            if (!_built)
            {
                _built = true;
                var kind = editor.Session.Schema.Objects.FirstOrDefault(o => o.Name == name)?.KindName ?? T("Objekt", "Object");
                Child = new StackPanel
                {
                    Margin = new Thickness(32),
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock { Text = T($"{kind} „{name}“", $"{kind} “{name}”") }.Themed("MatText.SectionTitle"),
                        new TextBlock
                        {
                            Text = T($"{kind}e zeigt ThixData noch nicht an. Das Objekt bleibt beim Speichern als Access-Datenbank unverändert erhalten.", $"ThixData doesn’t show objects of the kind “{kind}” yet. The object stays unchanged when you save as an Access database."),
                            TextWrapping = TextWrapping.Wrap,
                        }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted"),
                    },
                };
                this.Use(BackgroundProperty, "Mat.Bg");
            }

            return this;
        }
    }

    public bool Leave() => true;

    public void Refresh(DataChange change)
    {
    }

    public void FocusView()
    {
    }

    public void ApplyZoom(double zoom)
    {
    }

    public void Renamed(string newName)
    {
    }
}
