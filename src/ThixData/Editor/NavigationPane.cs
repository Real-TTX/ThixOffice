using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixData.Core.Model;
using ThixOffice.Desktop;
using ThixOffice.Desktop.Shell;

namespace ThixData.Editor;

/// <summary>An entry of the navigation pane: a group heading ("Tabellen") or an object.</summary>
public sealed record NavigationItem(DataObjectKind Kind, string Name, bool IsHeading = false, string? Detail = null);

/// <summary>
/// Access's Navigationsbereich (T("Alle Access-Objekte", "All Access Objects")): a search box, then the objects grouped – Tabellen, Abfragen, then what ThixData lists but
/// does not open (Formulare, Berichte, Makros, Module, verknüpfte Tabellen). Double click or Enter opens, F2 renames, Entf deletes; the context menu
/// has Öffnen, Entwurfsansicht, Umbenennen, Löschen.
/// </summary>
public sealed class NavigationPane : Border
{
    private readonly DataEditor _editor;
    private readonly TextBox _search = new() { Watermark = T("Suchen …", "Search …"), Margin = new Thickness(10, 4, 10, 8), MinHeight = 0 };
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Single };

    public NavigationPane(DataEditor editor)
    {
        _editor = editor;
        this.Use(BackgroundProperty, "Mat.NavBg");
        this.Use(BorderBrushProperty, "Mat.Border");
        BorderThickness = new Thickness(0, 0, 1, 0);
        AutomationProperties.SetName(_search, T("Navigationsbereich durchsuchen", "Search the Navigation Pane"));
        _search.InnerLeftContent = new MatIcon { Icon = "search", Size = 14, Margin = new Thickness(8, 0, 0, 0) };
        _search.TextChanged += (_, _) => Refresh();
        AutomationProperties.SetName(_list, T("Alle Access-Objekte", "All Access Objects"));
        _list.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x))
        {
            Setters =
            {
                new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(10, 3)),
                new Avalonia.Styling.Setter(Avalonia.Layout.Layoutable.MinHeightProperty, 0d),
            },
        });
        _list.ItemTemplate = new FuncDataTemplate<NavigationItem>((item, _) => item is null ? new TextBlock() : Row(item), supportsRecycling: false);
        _list.DoubleTapped += async (_, _) => await OpenSelectedAsync();
        _list.KeyDown += async (_, e) =>
        {
            if (Selected is not { IsHeading: false } item)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.Enter:
                    e.Handled = true;
                    await OpenSelectedAsync();
                    break;
                case Key.F2 when item.Kind is DataObjectKind.Table or DataObjectKind.Query:
                    e.Handled = true;
                    await _editor.RenameAsync(item);
                    break;
                case Key.Delete when item.Kind is DataObjectKind.Table or DataObjectKind.Query:
                    e.Handled = true;
                    await _editor.DeleteAsync(item);
                    break;
            }
        };
        _list.ContextMenu = OfficeCommandMenu.Create(editor.Window,
        [
            DataCommandIds.NavigationOpen, DataCommandIds.NavigationDesign, null, DataCommandIds.NavigationRename, DataCommandIds.NavigationDelete,
        ]);
        var title = new TextBlock { Text = T("Alle Access-Objekte", "All Access Objects"), Margin = new Thickness(12, 12, 12, 4) }.Themed("MatText.SectionTitle");
        var panel = new DockPanel();
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(_search, Dock.Top);
        panel.Children.Add(title);
        panel.Children.Add(_search);
        panel.Children.Add(_list);
        Child = panel;
    }

    public TextBox SearchBox => _search;

    public ListBox List => _list;

    /// <summary>The entries shown (headings and objects).</summary>
    public IReadOnlyList<NavigationItem> Items => _list.Items.OfType<NavigationItem>().ToList();

    /// <summary>The selected object (null for a heading or nothing).</summary>
    public NavigationItem? Selected => _list.SelectedItem as NavigationItem;

    public void FocusList() => _list.Focus();

    /// <summary>Selects an object by kind and name.</summary>
    public void Select(DataObjectKind kind, string name) =>
        _list.SelectedItem = Items.FirstOrDefault(item => !item.IsHeading && item.Kind == kind && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));

    public async Task OpenSelectedAsync()
    {
        if (Selected is { IsHeading: false } item)
        {
            await _editor.OpenFromNavigationAsync(item);
        }
    }

    /// <summary>Builds the list again from the schema (after a change of the design).</summary>
    public void Refresh()
    {
        var selected = Selected;
        var filter = (_search.Text ?? string.Empty).Trim();
        bool Matches(string name) => filter.Length == 0 || name.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
        var schema = _editor.Session.Schema;
        var items = new List<NavigationItem>();
        void Group(string heading, DataObjectKind kind, IEnumerable<(string Name, string? Detail)> objects)
        {
            var list = objects.Where(o => Matches(o.Name)).OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (list.Count == 0)
            {
                return;
            }

            items.Add(new NavigationItem(kind, heading, IsHeading: true));
            items.AddRange(list.Select(o => new NavigationItem(kind, o.Name, Detail: o.Detail)));
        }

        Group(T("Tabellen", "Tables"), DataObjectKind.Table, schema.Tables.Select(t => (t.Name, t.IsReadOnly ? T("nur lesen", "read-only") : (string?)null)));
        Group(T("Abfragen", "Queries"), DataObjectKind.Query, schema.Queries.Select(q => (q.Name, KindLabel(q.Kind))));
        foreach (var kind in schema.Objects.GroupBy(o => o.Kind))
        {
            var heading = kind.Key switch
            {
                DatabaseObjectKind.Form => T("Formulare", "Forms"),
                DatabaseObjectKind.Report => T("Berichte", "Reports"),
                DatabaseObjectKind.Macro => T("Makros", "Macros"),
                DatabaseObjectKind.Module => T("Module", "Modules"),
                _ => T("Verknüpfte Tabellen", "Linked Tables"),
            };
            Group(heading, DataObjectKind.Other, kind.Select(o => (o.Name, (string?)null)));
        }

        _list.ItemsSource = items;
        if (selected is not null)
        {
            _list.SelectedItem = items.FirstOrDefault(item => item == selected);
        }
    }

    private static string? KindLabel(QueryKind kind) => kind switch
    {
        QueryKind.Crosstab => T("Kreuztabelle", "Crosstab"),
        QueryKind.MakeTable => T("Tabellenerstellung", "Make Table"),
        QueryKind.Append => T("Anfügen", "Append"),
        QueryKind.Update => T("Aktualisieren", "Update"),
        QueryKind.Delete => T("Löschen", "Delete"),
        QueryKind.Union => "Union",
        QueryKind.PassThrough => "Pass-Through",
        QueryKind.DataDefinition => T("Datendefinition", "Data Definition"),
        _ => null,
    };

    private static Control Row(NavigationItem item)
    {
        if (item.IsHeading)
        {
            var heading = new TextBlock { Text = item.Name, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 2), FontSize = 12 };
            heading.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            return heading;
        }

        var icon = new MatIcon { Icon = DataEditor.IconOf(item.Kind), Size = 14, VerticalAlignment = VerticalAlignment.Center };
        icon.Use(MatIcon.ForegroundProperty, item.Kind == DataObjectKind.Other ? "Mat.TextMuted" : "Mat.Accent");
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(6, 0, 0, 0), Children = { icon, new TextBlock { Text = item.Name, VerticalAlignment = VerticalAlignment.Center } } };
        if (item.Detail is { } detail)
        {
            panel.Children.Add(new TextBlock { Text = detail, FontSize = 11, VerticalAlignment = VerticalAlignment.Center }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted"));
        }

        return panel;
    }
}
