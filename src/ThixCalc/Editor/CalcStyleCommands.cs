using ThixCalc.Core.Editing;
using ThixCalc.Core.Model;
using ThixCalc.Dialogs;
using ThixOffice.Core.Commands;
using ThixOffice.Desktop.Shell;

namespace ThixCalc.Editor;

/// <summary>
/// Start › Formatvorlagen: Bedingte Formatierung (Regeln zum Hervorheben von Zellen – Größer als, Kleiner als, Zwischen, Gleich,
/// Textinhalt, Doppelte Werte –, Obere/untere Regeln, Datenbalken, Farbskalen, Regeln löschen, Regeln verwalten) and the
/// Zellenformatvorlagen gallery (Gut, Schlecht, Neutral, Überschriften, Ergebnis, Eingabe, Berechnung, Notiz, Akzent).
/// </summary>
public static class CalcStyleCommands
{
    /// <summary>The quick rules of the menu: id, label, kind, whether it asks for a value (and a second one).</summary>
    public static IReadOnlyList<(string Id, string Label, HighlightRule Rule, int Values)> Rules =>
    [
        ("greater", T("Größer als …", "Greater Than …"), HighlightRule.GreaterThan, 1),
        ("less", T("Kleiner als …", "Less Than …"), HighlightRule.LessThan, 1),
        ("between", T("Zwischen …", "Between …"), HighlightRule.Between, 2),
        ("equal", T("Gleich …", "Equal To …"), HighlightRule.EqualTo, 1),
        ("text", T("Textinhalt …", "Text that Contains …"), HighlightRule.TextContains, 1),
        ("duplicates", T("Doppelte Werte …", "Duplicate Values …"), HighlightRule.Duplicates, 0),
        ("top10", T("Obere 10 Elemente …", "Top 10 Items …"), HighlightRule.Top10, 1),
        ("bottom10", T("Untere 10 Elemente …", "Bottom 10 Items …"), HighlightRule.Bottom10, 1),
        ("aboveAverage", T("Über dem Durchschnitt …", "Above Average …"), HighlightRule.AboveAverage, 0),
        ("belowAverage", T("Unter dem Durchschnitt …", "Below Average …"), HighlightRule.BelowAverage, 0),
    ];

    public static string RuleId(string id) => $"{CalcCommandIds.ConditionalFormatting}.{id}";

    public static void Add(OfficeWindow window)
    {
        CalcEditor? Editor() => window.Editor as CalcEditor;
        bool Ready() => Editor() is { Editing.IsEditing: false };
        void With(Action<EditingSession> action)
        {
            if (Editor() is { } editor && editor.Editing.Commit())
            {
                action(editor.Session);
            }
        }

        var commands = window.Commands;
        commands.Add(new OfficeCommand(CalcCommandIds.ConditionalFormatting, T("Bedingte Formatierung", "Conditional Formatting"), () => { })
        {
            Icon = "palette", CanExecute = Ready, IsSearchable = false,
        });
        foreach (var (id, label, rule, values) in Rules)
        {
            var kind = rule;
            var count = values;
            var title = label.TrimEnd(' ', '…');
            commands.Add(new OfficeCommand(RuleId(id), label, () => Editor() is { } editor && editor.Editing.Commit() ? ConditionalRuleDialog.ShowAsync(window, editor, kind, title, count) : Task.CompletedTask)
            {
                Icon = "palette", CanExecute = Ready, Keywords = IsGerman ? ["bedingte formatierung", "hervorheben", "regel"] : ["conditional formatting", "highlight", "rule"],
                Description = F("Bedingte Formatierung: hebt Zellen hervor – {0}.", "Conditional formatting: highlights cells – {0}.", title),
            });
        }

        foreach (var (id, label, color) in GridPalette.DataBars)
        {
            var bar = CalcColor.FromHex(color);
            commands.Add(new OfficeCommand(RuleId("databar." + id), F("Datenbalken {0}", "{0} Data Bar", label), () => With(session => session.AddDataBar(bar)))
            {
                Icon = "bar-chart", CanExecute = Ready, Keywords = IsGerman ? ["datenbalken", "balken", "bedingte formatierung"] : ["data bars", "bars", "conditional formatting"],
            });
        }

        foreach (var (id, label, low, middle, high) in GridPalette.ColorScales)
        {
            var (lowColor, middleColor, highColor) = (CalcColor.FromHex(low), middle is null ? (CalcColor?)null : CalcColor.FromHex(middle), CalcColor.FromHex(high));
            commands.Add(new OfficeCommand(RuleId("scale." + id), F("Farbskala {0}", "{0} Color Scale", label), () => With(session => session.AddColorScale(lowColor, middleColor, highColor)))
            {
                Icon = "palette", CanExecute = Ready, Keywords = IsGerman ? ["farbskala", "heatmap", "bedingte formatierung"] : ["color scale", "heatmap", "conditional formatting"],
            });
        }

        foreach (var (set, label) in Core.Editing.EditingSession.IconSets)
        {
            var name = set;
            commands.Add(new OfficeCommand(RuleId("icons." + set), F("Symbolsatz {0}", "{0} Icon Set", label), () => With(session => session.AddIconSet(name)))
            {
                Icon = "star", CanExecute = Ready, Keywords = IsGerman ? ["symbolsätze", "ampel", "pfeile", "bedingte formatierung"] : ["icon sets", "traffic lights", "arrows", "conditional formatting"],
            });
        }

        commands.Add(new OfficeCommand(RuleId("clearSelection"), T("Regeln in ausgewählten Zellen löschen", "Clear Rules from Selected Cells"), () => With(session => session.ClearConditionalFormats(wholeSheet: false)))
        {
            Icon = "x", CanExecute = () => Ready() && Editor()!.Session.ActiveSheet.ConditionalFormats.Count > 0,
        });
        commands.Add(new OfficeCommand(RuleId("clearSheet"), T("Regeln im gesamten Blatt löschen", "Clear Rules from Entire Sheet"), () => With(session => session.ClearConditionalFormats(wholeSheet: true)))
        {
            Icon = "trash", CanExecute = () => Ready() && Editor()!.Session.ActiveSheet.ConditionalFormats.Count > 0,
        });
        commands.Add(new OfficeCommand(RuleId("manage"), T("Regeln verwalten …", "Manage Rules …"), () => Editor() is { } editor && editor.Editing.Commit() ? RulesManagerDialog.ShowAsync(window, editor) : Task.CompletedTask)
        {
            Icon = "list", CanExecute = Ready, Keywords = IsGerman ? ["bedingte formatierung", "regeln"] : ["conditional formatting", "rules"],
        });

        commands.Add(new OfficeValueCommand(CalcCommandIds.CellStyles, T("Zellenformatvorlagen", "Cell Styles"), OfficeValueKind.Choice, () => null, value =>
        {
            var style = GridPalette.CellStyles.FirstOrDefault(entry => entry.Id == value);
            if (style.Id is null)
            {
                return;
            }

            With(session => session.ApplyStyle(current => ApplyCellStyle(current, style), T("Formatvorlage", "Style")));
        })
        {
            Icon = "template", Options = [.. GridPalette.CellStyles.Select(style => style.Id)], CanExecute = Ready,
            Description = T("Gibt den Zellen ein fertiges Aussehen: Gut, Schlecht, Neutral, Überschrift, Ergebnis …", "Gives the cells a ready-made look: Good, Bad, Neutral, Heading, Total …"), Keywords = IsGerman ? ["formatvorlage", "stil", "zellenformat"] : ["style", "cell style", "cell format"],
        });
    }

    private static CellStyle ApplyCellStyle(CellStyle current, (string Id, string Label, string? Fill, string? Font, bool Bold, double? Size, string? Border) style)
    {
        if (style.Id == "normal")
        {
            return current with { Font = CellFont.Default, Fill = CellFill.None, Borders = CellBorders.None };
        }

        var result = current with
        {
            Fill = style.Fill is { } fill ? CellFill.Solid(CalcColor.FromHex(fill)) : CellFill.None,
            Font = current.Font with { Color = style.Font is { } font ? CalcColor.FromHex(font) : null, Bold = style.Bold, Size = style.Size ?? CellFont.Default.Size },
        };
        if (style.Border is { } border)
        {
            var edge = new BorderEdge(style.Id is "heading1" ? BorderStyle.Thick : style.Id is "heading2" ? BorderStyle.Medium : BorderStyle.Thin, CalcColor.FromHex(border));
            result = style.Id is "heading1" or "heading2" or "total"
                ? result with { Borders = CellBorders.None with { Bottom = style.Id == "total" ? new BorderEdge(BorderStyle.Double, CalcColor.FromHex(border)) : edge, Top = style.Id == "total" ? new BorderEdge(BorderStyle.Thin, CalcColor.FromHex(border)) : default } }
                : result with { Borders = new CellBorders { Top = edge, Bottom = edge, Left = edge, Right = edge } };
        }

        return result;
    }
}
