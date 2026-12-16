using System.Globalization;
using ThixCalc.Core.Editing;
using ThixCalc.Core.Layout;
using ThixCalc.Core.Model;
using ThixCalc.Dialogs;
using ThixOffice.Charts;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;

namespace ThixCalc.Editor;

/// <summary>
/// The chart commands: Einfügen › Diagramme (a command per chart type, menus per family), the contextual tabs
/// Diagrammentwurf (Diagrammelement hinzufügen: titles, axes, data labels, gridlines, legend; Farben ändern; Zeile/Spalte
/// wechseln; Daten auswählen; Diagrammtyp ändern) and Format (Höhe, Breite, Anordnen), and Löschen. Every change goes through
/// the session as one undo step.
/// </summary>
public static class CalcChartCommands
{
    /// <summary>The context of the chart tabs (shown while a chart is selected).</summary>
    public const string Context = "chart";

    public const double PointsPerCentimetre = 72 / 2.54;

    public static IReadOnlyList<(string Id, string Label, LegendPosition? Position)> LegendChoices =>
    [
        ("none", T("Keine", "None"), null), ("right", T("Rechts", "Right"), LegendPosition.Right), ("top", T("Oben", "Top"), LegendPosition.Top),
        ("left", T("Links", "Left"), LegendPosition.Left), ("bottom", T("Unten", "Bottom"), LegendPosition.Bottom),
    ];

    public static void Add(OfficeWindow window)
    {
        CalcEditor? Editor() => window.Editor as CalcEditor;
        bool Ready() => Editor() is { Editing.IsEditing: false };
        SheetChart? Selected() => Editor() is { Editing.IsEditing: false } editor ? editor.Session.SelectedChart : null;
        bool Editable() => Selected() is { Chart.IsSupported: true };
        Chart? Current() => Selected()?.Chart;
        void Change(string label, Func<Chart, Chart> change)
        {
            if (Editor() is { } editor && Selected() is { } chart)
            {
                _ = editor.RunAsync(label, () => editor.Session.ChangeChart(chart.Id, label, change));
            }
        }

        var commands = window.Commands;

        // ===== Einfügen › Diagramme =====
        foreach (var family in Enum.GetValues<ChartFamily>())
        {
            commands.Add(new OfficeCommand(CalcCommandIds.ChartFamilyPrefix + family.ToString().ToLowerInvariant(), ChartTemplates.FamilyLabel(family), () => { })
            {
                Icon = IconOf(family), CanExecute = Ready, IsSearchable = false,
                Description = F("Fügt ein {0}diagramm aus den markierten Daten ein.", "Inserts a {0} chart from the selected data.", ChartTemplates.FamilyLabel(family)),
            });
        }

        foreach (var template in ChartTemplates.All)
        {
            var chosen = template;
            commands.Add(new OfficeCommand(CalcCommandIds.InsertChartPrefix + template.Id, template.Label, () => Editor()?.InsertChartAsync(chosen) ?? Task.CompletedTask)
            {
                Icon = IconOf(template.Family), CanExecute = Ready,
                Description = template.Description.Length > 0 ? template.Description : F("Fügt ein Diagramm „{0}“ aus den markierten Daten ein.", "Inserts a “{0}” chart from the selected data.", template.Label),
                Keywords = IsGerman ? ["diagramm", "chart", "grafik", ChartTemplates.FamilyLabel(template.Family).ToLowerInvariant()] : ["chart", "graph", "diagram", ChartTemplates.FamilyLabel(template.Family).ToLowerInvariant()],
            });
        }

        // ===== Diagrammentwurf =====
        commands.Add(new OfficeCommand(CalcCommandIds.ChartAddElement, T("Diagrammelement hinzufügen", "Add Chart Element"), () => { }) { Icon = "plus", CanExecute = Editable, IsSearchable = false });
        commands.Add(new OfficeCommand(CalcCommandIds.ChartTitle, T("Diagrammtitel", "Chart Title"), () => Change(T("Diagrammtitel", "Chart Title"), chart => ChartEdits.SetTitle(chart, !HasTitle(chart))))
        {
            Icon = "type", CanExecute = Editable, IsChecked = () => Current() is { } chart && HasTitle(chart), Keywords = IsGerman ? ["titel", "überschrift"] : ["title", "heading"],
            Description = T("Blendet den Titel über dem Diagramm ein oder aus.", "Shows or hides the title above the chart."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ChartAxes, T("Achsen", "Axes"), () => { }) { Icon = "chart-line", CanExecute = Editable, IsSearchable = false });
        commands.Add(Toggle(CalcCommandIds.ChartAxisHorizontal, T("Primär horizontal", "Primary Horizontal"), AxisRole.PrimaryHorizontal, axis => axis is { Deleted: false }, (chart, on) => ChartEdits.SetAxisVisible(chart, AxisRole.PrimaryHorizontal, on)));
        commands.Add(Toggle(CalcCommandIds.ChartAxisVertical, T("Primär vertikal", "Primary Vertical"), AxisRole.PrimaryVertical, axis => axis is { Deleted: false }, (chart, on) => ChartEdits.SetAxisVisible(chart, AxisRole.PrimaryVertical, on)));
        commands.Add(new OfficeCommand(CalcCommandIds.ChartAxisTitles, T("Achsentitel", "Axis Titles"), () => { }) { Icon = "type", CanExecute = Editable, IsSearchable = false });
        commands.Add(Toggle(CalcCommandIds.ChartAxisTitleHorizontal, T("Primär horizontal", "Primary Horizontal"), AxisRole.PrimaryHorizontal, axis => axis?.Title is not null, (chart, on) => ChartEdits.SetAxisTitle(chart, AxisRole.PrimaryHorizontal, on)));
        commands.Add(Toggle(CalcCommandIds.ChartAxisTitleVertical, T("Primär vertikal", "Primary Vertical"), AxisRole.PrimaryVertical, axis => axis?.Title is not null, (chart, on) => ChartEdits.SetAxisTitle(chart, AxisRole.PrimaryVertical, on)));
        commands.Add(new OfficeCommand(CalcCommandIds.ChartDataLabels, T("Datenbeschriftungen", "Data Labels"), () => Change(T("Datenbeschriftungen", "Data Labels"), chart => ChartEdits.SetDataLabels(chart, !HasLabels(chart))))
        {
            Icon = "tag", CanExecute = Editable, IsChecked = () => Current() is { } chart && HasLabels(chart), Keywords = IsGerman ? ["werte anzeigen", "beschriftung"] : ["show values", "label"],
            Description = T("Zeigt die Werte an den Datenpunkten.", "Shows the values at the data points."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ChartGridlines, T("Gitternetzlinien", "Gridlines"), () => { }) { Icon = "grid", CanExecute = Editable, IsSearchable = false });
        commands.Add(Toggle(CalcCommandIds.ChartGridlinesMajor, T("Primäre horizontale Hauptgitternetzlinien", "Primary Major Horizontal"), AxisRole.PrimaryVertical, axis => axis is { MajorGridlines: true }, (chart, on) => ChartEdits.SetGridlines(chart, AxisRole.PrimaryVertical, on, false)));
        commands.Add(Toggle(CalcCommandIds.ChartGridlinesVertical, T("Primäre vertikale Hauptgitternetzlinien", "Primary Major Vertical"), AxisRole.PrimaryHorizontal, axis => axis is { MajorGridlines: true }, (chart, on) => ChartEdits.SetGridlines(chart, AxisRole.PrimaryHorizontal, on, false)));
        commands.Add(new OfficeCommand(CalcCommandIds.ChartLegend, T("Legende", "Legend"), () => { }) { Icon = "list", CanExecute = Editable, IsSearchable = false });
        foreach (var (id, label, position) in LegendChoices)
        {
            var target = position;
            commands.Add(new OfficeCommand(CalcCommandIds.ChartLegendPrefix + id, label, () => Change(T("Legende", "Legend"), chart => ChartEdits.SetLegend(chart, target)))
            {
                CanExecute = Editable, IsSearchable = false, IsChecked = () => Current() is { } chart && chart.Legend?.Position == target,
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.ChartColors, T("Farben ändern", "Change Colors"), () => { })
        {
            Icon = "palette", CanExecute = Editable, Keywords = IsGerman ? ["farbpalette", "diagrammfarben"] : ["color palette", "chart colors"],
            Description = T("Wählt die Farben der Datenreihen aus den Designfarben.", "Chooses the colors of the data series from the theme colors."),
        });
        foreach (var set in ChartColors.Sets)
        {
            var id = set.Id;
            commands.Add(new OfficeCommand(CalcCommandIds.ChartColorPrefix + id.ToString(CultureInfo.InvariantCulture), set.Label, () => Change(T("Farben ändern", "Change Colors"), chart => ChartEdits.SetColorSet(chart, id)))
            {
                CanExecute = Editable, IsSearchable = false, IsChecked = () => Current()?.ColorSet == id,
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.ChartSwitchRowColumn, T("Zeile/Spalte wechseln", "Switch Row/Column"), () =>
        {
            if (Editor() is { } editor && Selected() is { } chart)
            {
                _ = editor.RunAsync(T("Zeile/Spalte wechseln", "Switch Row/Column"), () => editor.Session.SwitchRowColumn(chart.Id));
            }
        })
        {
            Icon = "refresh", CanExecute = Editable, Keywords = IsGerman ? ["zeilen und spalten", "reihen tauschen"] : ["rows and columns", "swap series"],
            Description = T("Tauscht, was Datenreihen und was Kategorien sind.", "Swaps what are data series and what are categories."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ChartSelectData, T("Daten auswählen", "Select Data"), () => Editor() is { } editor && Selected() is { } chart ? SelectDataDialog.ShowAsync(window, editor, chart) : Task.CompletedTask)
        {
            Icon = "table", CanExecute = Editable, Keywords = IsGerman ? ["datenquelle", "bereich", "datenreihen"] : ["data source", "range", "data series"],
            Description = T("Ändert den Datenbereich des Diagramms.", "Changes the data range of the chart."),
        });
        commands.Add(new OfficeCommand(CalcCommandIds.ChartChangeType, T("Diagrammtyp ändern", "Change Chart Type"), () => Editor() is { } editor && Selected() is { } chart ? ChangeChartTypeDialog.ShowAsync(window, editor, chart) : Task.CompletedTask)
        {
            Icon = "chart-column", CanExecute = Editable, Keywords = IsGerman ? ["diagrammtyp", "typ"] : ["chart type", "type"],
            Description = T("Zeigt die Daten als anderen Diagrammtyp.", "Shows the data as another chart type."),
        });

        // ===== Format =====
        commands.Add(new OfficeValueCommand(CalcCommandIds.ChartHeight, T("Höhe", "Height"), OfficeValueKind.Number,
            () => Editor() is { } editor && Selected() is { } chart ? Centimetres(editor.ChartSize(chart).Height) : null,
            value => Editor()?.ResizeSelectedChart(value, height: true))
        {
            Icon = "", CanExecute = () => Selected() is not null, IsSearchable = false,
        });
        commands.Add(new OfficeValueCommand(CalcCommandIds.ChartWidth, T("Breite", "Width"), OfficeValueKind.Number,
            () => Editor() is { } editor && Selected() is { } chart ? Centimetres(editor.ChartSize(chart).Width) : null,
            value => Editor()?.ResizeSelectedChart(value, height: false))
        {
            Icon = "", CanExecute = () => Selected() is not null, IsSearchable = false,
        });
        foreach (var (id, label, order) in new (string, string, ChartOrder)[]
                 {
                     (CalcCommandIds.ChartBringForward, T("Ebene nach vorne", "Bring Forward"), ChartOrder.BringForward),
                     (CalcCommandIds.ChartBringToFront, T("In den Vordergrund", "Bring to Front"), ChartOrder.BringToFront),
                     (CalcCommandIds.ChartSendBackward, T("Ebene nach hinten", "Send Backward"), ChartOrder.SendBackward),
                     (CalcCommandIds.ChartSendToBack, T("In den Hintergrund", "Send to Back"), ChartOrder.SendToBack),
                 })
        {
            var target = order;
            commands.Add(new OfficeCommand(id, label, () =>
            {
                if (Editor() is { } editor && Selected() is { } chart)
                {
                    _ = editor.RunAsync(label, () => editor.Session.OrderChart(chart.Id, target));
                }
            })
            {
                Icon = "layers", CanExecute = () => Selected() is not null && Editor()!.Session.ActiveSheet.Charts.Count > 1, IsSearchable = false,
            });
        }

        commands.Add(new OfficeCommand(CalcCommandIds.ChartDelete, T("Diagramm löschen", "Delete Chart"), () =>
        {
            if (Editor() is { } editor && Selected() is { } chart)
            {
                _ = editor.RunAsync(T("Diagramm löschen", "Delete Chart"), () => editor.Session.DeleteChart(chart.Id));
            }
        })
        {
            Icon = "trash", CanExecute = () => Selected() is not null, Keywords = IsGerman ? ["diagramm entfernen"] : ["remove chart"],
        });

        OfficeCommand Toggle(string id, string label, AxisRole role, Func<ChartAxis?, bool> isOn, Func<Chart, bool, Chart> change) =>
            new(id, label, () =>
            {
                if (Current() is { } chart)
                {
                    var on = isOn(ChartEdits.AxisOf(chart, role));
                    Change(label, current => change(current, !on));
                }
            })
            {
                CanExecute = () => Editable() && ChartEdits.AxisOf(Current()!, role) is not null,
                IsChecked = () => Current() is { } chart && isOn(ChartEdits.AxisOf(chart, role)),
                IsSearchable = false,
            };
    }

    private static bool HasTitle(Chart chart) => chart.Title is not null || (!chart.AutoTitleDeleted && chart.AllSeries.Count() == 1 && chart.AllSeries.First().Name is not null);

    private static bool HasLabels(Chart chart) => chart.Plots.Any(plot => (plot.Labels?.IsVisible ?? false) || plot.Series.Any(series => series.Labels?.IsVisible == true));

    private static string Centimetres(double points) => Math.Round(points / PointsPerCentimetre, 2).ToString(CultureInfo.InvariantCulture);

    /// <summary>The sprite icon of a chart family (stand-ins where the sprite has none yet; see docs/PLAN.md "Icons für MatDesign").</summary>
    public static string IconOf(ChartFamily family) => family switch
    {
        ChartFamily.Column => "chart-column",
        ChartFamily.Bar => "chart-bar",
        ChartFamily.Line => "chart-line",
        ChartFamily.Pie => "chart-pie",
        ChartFamily.Area => "chart-line",
        ChartFamily.Scatter => "bar-chart",
        _ => "chart-column",
    };
}
