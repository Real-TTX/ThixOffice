using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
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
/// Datenbanktools › Beziehungen: the tables that take part in relationships as cards with their fields (key fields marked), the relationships as
/// lines between their fields (1 and ∞ at the ends when integrity is enforced), and below the list with Neue Beziehung, Bearbeiten, Löschen.
/// </summary>
public sealed class RelationshipsView : DockPanel, IObjectView
{
    private readonly DataEditor _editor;
    private readonly RelationshipCanvas _canvas;
    private readonly ListBox _list = new() { Height = 150 };

    public RelationshipsView(DataEditor editor)
    {
        _editor = editor;
        _canvas = new RelationshipCanvas(editor);
        AutomationProperties.SetName(_list, T("Beziehungen", "Relationships"));
        _list.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x))
        {
            Setters =
            {
                new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(10, 3)),
                new Avalonia.Styling.Setter(Avalonia.Layout.Layoutable.MinHeightProperty, 0d),
            },
        });
        _list.ItemTemplate = new FuncDataTemplate<RelationshipSchema>((relationship, _) => relationship is null ? new TextBlock() : new TextBlock
        {
            Text = Describe(relationship),
            Margin = new Thickness(4, 2),
        }, supportsRecycling: false);
        _list.SelectionChanged += (_, _) =>
        {
            _canvas.Selected = _list.SelectedItem as RelationshipSchema;
            _editor.ViewStateChanged(this);
        };
        _list.DoubleTapped += async (_, _) => await EditAsync();
        var add = new Button { Content = new IconLabel { Icon = "plus", Text = T("Neue Beziehung", "New Relationship") } }.Themed("MatButton.Primary");
        add.Click += async (_, _) => await AddAsync();
        var edit = new Button { Content = new IconLabel { Icon = "edit", Text = T("Bearbeiten", "Edit") } };
        edit.Click += async (_, _) => await EditAsync();
        var delete = new Button { Content = new IconLabel { Icon = "trash", Text = T("Löschen", "Delete") } }.Themed("MatButton.Danger");
        delete.Click += async (_, _) => await DeleteAsync();
        ActionBar.SetSeparated(delete, true);
        var actions = new ActionBar { Margin = new Thickness(12, 8), Children = { add, edit, delete } };
        var bottom = new DockPanel();
        DockPanel.SetDock(actions, Dock.Bottom);
        bottom.Children.Add(actions);
        bottom.Children.Add(_list);
        var border = new Border { Child = bottom, BorderThickness = new Thickness(0, 1, 0, 0) };
        border.Use(Border.BorderBrushProperty, "Mat.Border");
        border.Use(Border.BackgroundProperty, "Mat.Surface");
        SetDock(border, Dock.Bottom);
        Children.Add(border);
        Children.Add(new ScrollViewer { Content = _canvas, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Refresh(new DataChange(DataChangeKind.Schema));
    }

    public string ObjectName => T("Beziehungen", "Relationships");

    public DataObjectKind Kind => DataObjectKind.Relationships;

    public DataView View => DataView.Relationships;

    public string ViewName => T("Beziehungen", "Relationships");

    public Control Control => this;

    public ListBox List => _list;

    public RelationshipSchema? Selected => _list.SelectedItem as RelationshipSchema;

    public static string Describe(RelationshipSchema r) =>
        $"{r.PrimaryTable}.{string.Join(", ", r.PrimaryFields)} → {r.ForeignTable}.{string.Join(", ", r.ForeignFields)}"
        + (r.EnforceIntegrity ? T("  ·  referentielle Integrität", "  ·  referential integrity") : string.Empty)
        + (r.CascadeUpdates ? T("  ·  Aktualisierungsweitergabe", "  ·  cascade updates") : string.Empty)
        + (r.CascadeDeletes ? T("  ·  Löschweitergabe", "  ·  cascade deletes") : string.Empty);

    public bool Leave() => true;

    public void Refresh(DataChange change)
    {
        var selected = Selected;
        _list.ItemsSource = _editor.Session.Schema.Relationships.ToList();
        _list.SelectedItem = _editor.Session.Schema.Relationships.FirstOrDefault(r => r == selected);
        _canvas.Rebuild();
    }

    public void FocusView() => _list.Focus();

    public void ApplyZoom(double zoom)
    {
    }

    public void Renamed(string newName)
    {
    }

    public async Task AddAsync()
    {
        if (_editor.Session.Schema.Tables.Count == 0)
        {
            return;
        }

        var dialog = new RelationshipDialog(_editor.Session, null);
        if (await dialog.ShowAsync(_editor.Window))
        {
            _list.SelectedItem = dialog.Result;
        }
    }

    public async Task EditAsync()
    {
        if (Selected is not { } relationship)
        {
            return;
        }

        var dialog = new RelationshipDialog(_editor.Session, relationship);
        await dialog.ShowAsync(_editor.Window);
    }

    public async Task DeleteAsync()
    {
        if (Selected is not { } relationship)
        {
            return;
        }

        if (!await ThixOffice.Desktop.Dialogs.QuestionDialog.ConfirmAsync(_editor.Window, T("Beziehung löschen", "Delete Relationship"),
                T($"Möchten Sie die Beziehung zwischen „{relationship.PrimaryTable}“ und „{relationship.ForeignTable}“ löschen?", $"Do you want to delete the relationship between “{relationship.PrimaryTable}” and “{relationship.ForeignTable}”?"), T("Löschen", "Delete"), isDestructive: true))
        {
            return;
        }

        try
        {
            _editor.Session.SetRelationships(_editor.Session.Schema.Relationships.Where(r => !ReferenceEquals(r, relationship)).ToList());
        }
        catch (BusinessException exception)
        {
            _editor.Window.ShowMessage(exception.Message, InfoSeverity.Warning, isClosable: true);
        }
    }
}

/// <summary>The diagram: table cards in rows, lines between related fields.</summary>
internal sealed class RelationshipCanvas(DataEditor editor) : Control
{
    private const double CardWidth = 190;
    private const double RowHeight = 20;
    private const double TitleHeight = 28;
    private const double Gap = 70;
    private readonly Dictionary<string, Rect> _cards = new(StringComparer.OrdinalIgnoreCase);
    private RelationshipSchema? _selected;

    public RelationshipSchema? Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
        }
    }

    private IEnumerable<TableSchema> Tables
    {
        get
        {
            var schema = editor.Session.Schema;
            var names = schema.Relationships.SelectMany(r => new[] { r.PrimaryTable, r.ForeignTable }).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return names.Count == 0 ? [] : schema.Tables.Where(t => names.Contains(t.Name));
        }
    }

    /// <summary>Lays the cards out in layers: tables only on the "1" side first, each related table one column right of its primary table.</summary>
    public void Rebuild()
    {
        _cards.Clear();
        var schema = editor.Session.Schema;
        var tables = Tables.ToList();
        var depth = tables.ToDictionary(t => t.Name, _ => 0, StringComparer.OrdinalIgnoreCase);
        for (var round = 0; round < tables.Count; round++)
        {
            foreach (var relationship in schema.Relationships)
            {
                if (depth.TryGetValue(relationship.PrimaryTable, out var parent) && depth.TryGetValue(relationship.ForeignTable, out var child)
                    && child <= parent && !string.Equals(relationship.PrimaryTable, relationship.ForeignTable, StringComparison.OrdinalIgnoreCase))
                {
                    depth[relationship.ForeignTable] = Math.Min(parent + 1, tables.Count);
                }
            }
        }

        foreach (var column in tables.GroupBy(t => depth[t.Name]).OrderBy(g => g.Key))
        {
            var y = 24.0;
            foreach (var table in column)
            {
                var height = TitleHeight + table.Fields.Count * RowHeight + 8;
                _cards[table.Name] = new Rect(24 + column.Key * (CardWidth + Gap), y, CardWidth, height);
                y += height + Gap / 2;
            }
        }

        Width = _cards.Count == 0 ? 400 : _cards.Values.Max(r => r.Right) + 24;
        Height = _cards.Count == 0 ? 200 : _cards.Values.Max(r => r.Bottom) + 24;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Ui.Brush("Mat.Bg"), new Rect(Bounds.Size));
        var typeface = new Typeface(GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty));
        FormattedText Text(string text, IBrush brush, FontWeight weight = FontWeight.Normal) =>
            new(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(typeface.FontFamily, FontStyle.Normal, weight), 12.5, brush)
            {
                MaxTextWidth = CardWidth - 30,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
        if (_cards.Count == 0)
        {
            context.DrawText(Text(T("Noch keine Beziehungen. „Neue Beziehung“ verbindet zwei Tabellen.", "No relationships yet. “New Relationship” joins two tables."), Ui.Brush("Mat.TextMuted")), new Point(24, 24));
            return;
        }

        var schema = editor.Session.Schema;
        Point FieldPoint(string table, string field, bool right)
        {
            var card = _cards[table];
            var index = Math.Max(0, schema.Table(table)?.IndexOf(field) ?? 0);
            return new Point(right ? card.Right : card.X, card.Y + TitleHeight + index * RowHeight + RowHeight / 2);
        }

        foreach (var relationship in schema.Relationships)
        {
            if (!_cards.TryGetValue(relationship.PrimaryTable, out var from) || !_cards.TryGetValue(relationship.ForeignTable, out var to))
            {
                continue;
            }

            var fromRight = from.X <= to.X;
            var start = FieldPoint(relationship.PrimaryTable, relationship.PrimaryFields[0], fromRight);
            var end = FieldPoint(relationship.ForeignTable, relationship.ForeignFields[0], !fromRight);
            var selected = relationship == _selected;
            var pen = new Pen(selected ? Ui.Brush("Mat.Accent") : Ui.Brush("Mat.TextMuted"), selected ? 2.5 : 1.5);
            // the line turns in the gap before the related table; when its way there crosses another table it runs below the tables between
            var leave = fromRight ? from.Right + Gap / 2 : from.X - Gap / 2;
            var arrive = fromRight ? to.X - Gap / 2 : to.Right + Gap / 2;
            var between = _cards.Where(c => !string.Equals(c.Key, relationship.PrimaryTable, StringComparison.OrdinalIgnoreCase)
                                            && !string.Equals(c.Key, relationship.ForeignTable, StringComparison.OrdinalIgnoreCase)
                                            && c.Value.Right > Math.Min(leave, arrive) && c.Value.X < Math.Max(leave, arrive))
                .Select(c => c.Value).ToList();
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(start, false);
                if (between.Any(card => card.Top <= start.Y && start.Y <= card.Bottom))
                {
                    var lane = between.Max(card => card.Bottom) + Gap / 4;
                    g.LineTo(new Point(leave, start.Y));
                    g.LineTo(new Point(leave, lane));
                    g.LineTo(new Point(arrive, lane));
                }
                else
                {
                    g.LineTo(new Point(arrive, start.Y));
                }

                g.LineTo(new Point(arrive, end.Y));
                g.LineTo(end);
                g.EndFigure(false);
            }

            context.DrawGeometry(null, pen, geometry);
            if (relationship.EnforceIntegrity)
            {
                var one = Text("1", pen.Brush!, FontWeight.SemiBold);
                var many = Text("∞", pen.Brush!, FontWeight.SemiBold);
                context.DrawText(one, new Point(start.X + (fromRight ? 4 : -4 - one.Width), start.Y - one.Height));
                context.DrawText(many, new Point(end.X + (fromRight ? -4 - many.Width : 4), end.Y - many.Height));
            }
        }

        foreach (var table in Tables)
        {
            var card = _cards[table.Name];
            context.DrawRectangle(Ui.Brush("Mat.Surface"), new Pen(Ui.Brush("Mat.Border"), 1), card, 6, 6);
            context.FillRectangle(Ui.Brush("Mat.AccentSoft"), new Rect(card.X + 1, card.Y + 1, card.Width - 2, TitleHeight - 2));
            context.DrawText(Text(table.Name, Ui.Brush("Mat.Text"), FontWeight.SemiBold), new Point(card.X + 10, card.Y + 6));
            for (var index = 0; index < table.Fields.Count; index++)
            {
                var field = table.Fields[index];
                var isKey = table.PrimaryKeyFields.Contains(field.Name, StringComparer.OrdinalIgnoreCase);
                var text = Text(field.Name, Ui.Brush(isKey ? "Mat.Accent" : "Mat.Text"), isKey ? FontWeight.SemiBold : FontWeight.Normal);
                context.DrawText(text, new Point(card.X + 12, card.Y + TitleHeight + index * RowHeight + 2));
            }
        }
    }
}
