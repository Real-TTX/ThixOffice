using ThixCalc.Core.Model;

namespace ThixCalc.Core.Editing;

/// <summary>The quick rules of Start › Bedingte Formatierung (Excel's "Regeln zum Hervorheben von Zellen" and "Obere/untere Regeln").</summary>
public enum HighlightRule : byte
{
    GreaterThan,
    LessThan,
    Between,
    EqualTo,
    TextContains,
    Duplicates,
    Top10,
    Bottom10,
    AboveAverage,
    BelowAverage,
}

public sealed partial class EditingSession
{
    /// <summary>
    /// A quick highlight rule on the selection with its look (fill and font colour): Größer als 100, Zwischen 1 und 5, Textinhalt
    /// „offen“, Doppelte Werte, Obere 10 … <paramref name="first"/>/<paramref name="second"/> are values as typed (numbers in the
    /// locale, a text for Textinhalt) or a reference "=$B$1". One undo step.
    /// </summary>
    public void AddHighlightRule(HighlightRule kind, string? first, string? second, CalcColor fill, CalcColor font)
    {
        string Operand(string? text)
        {
            text = (text ?? string.Empty).Trim();
            if (text.StartsWith('='))
            {
                return text[1..];
            }

            return Formatting.ValueParser.TryParseNumber(text, Locale, Workbook.Date1904, out var number)
                ? number.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                : "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        var origin = Selection.First;
        var rule = kind switch
        {
            HighlightRule.GreaterThan => new ConditionalFormatRule { Type = ConditionalFormatType.CellIs, Operator = ComparisonOperator.GreaterThan, Formulas = [Operand(first)] },
            HighlightRule.LessThan => new ConditionalFormatRule { Type = ConditionalFormatType.CellIs, Operator = ComparisonOperator.LessThan, Formulas = [Operand(first)] },
            HighlightRule.Between => new ConditionalFormatRule { Type = ConditionalFormatType.CellIs, Operator = ComparisonOperator.Between, Formulas = [Operand(first), Operand(second)] },
            HighlightRule.EqualTo => new ConditionalFormatRule { Type = ConditionalFormatType.CellIs, Operator = ComparisonOperator.Equal, Formulas = [Operand(first)] },
            HighlightRule.TextContains => new ConditionalFormatRule
            {
                Type = ConditionalFormatType.ContainsText,
                Text = first ?? string.Empty,
                Formulas = [$"NOT(ISERROR(SEARCH(\"{(first ?? string.Empty).Replace("\"", "\"\"", StringComparison.Ordinal)}\",{Model.A1.ColumnName(origin.Column)}{origin.Row + 1})))"],
            },
            HighlightRule.Duplicates => new ConditionalFormatRule { Type = ConditionalFormatType.DuplicateValues },
            HighlightRule.Top10 => new ConditionalFormatRule { Type = ConditionalFormatType.Top10, Rank = ParseRank(first) },
            HighlightRule.Bottom10 => new ConditionalFormatRule { Type = ConditionalFormatType.Top10, Rank = ParseRank(first), Bottom = true },
            HighlightRule.AboveAverage => new ConditionalFormatRule { Type = ConditionalFormatType.AboveAverage, AboveAverage = true },
            _ => new ConditionalFormatRule { Type = ConditionalFormatType.AboveAverage, AboveAverage = false },
        };

        var format = new DifferentialFormat { FillColor = fill, FontColor = font };
        AddRule(rule, format, T("Bedingte Formatierung", "Conditional Formatting"));
    }

    private static int ParseRank(string? text) => int.TryParse(text, out var rank) && rank is > 0 and <= 1000 ? rank : 10;

    /// <summary>Datenbalken in one colour over the selection (from the smallest to the largest value).</summary>
    public void AddDataBar(CalcColor color) => AddRule(new ConditionalFormatRule
    {
        Type = ConditionalFormatType.DataBar,
        Thresholds = [new ConditionalValue(ConditionalValueType.Min), new ConditionalValue(ConditionalValueType.Max)],
        Colors = [color],
    }, null, T("Datenbalken", "Data Bars"));

    /// <summary>Farbskala of two or three colours (low, middle at the 50th percentile, high).</summary>
    public void AddColorScale(CalcColor low, CalcColor? middle, CalcColor high) => AddRule(new ConditionalFormatRule
    {
        Type = ConditionalFormatType.ColorScale,
        Thresholds = middle is null
            ? [new ConditionalValue(ConditionalValueType.Min), new ConditionalValue(ConditionalValueType.Max)]
            : [new ConditionalValue(ConditionalValueType.Min), new ConditionalValue(ConditionalValueType.Percentile, "50"), new ConditionalValue(ConditionalValueType.Max)],
        Colors = middle is { } center ? [low, center, high] : [low, high],
    }, null, T("Farbskala", "Color Scale"));

    /// <summary>The Symbolsätze of the menu (Excel's names: 3Arrows, 3TrafficLights1, 4Arrows, 5Arrows, 3Symbols …) with German labels.</summary>
    public static IReadOnlyList<(string Set, string Label)> IconSets =>
    [
        ("3Arrows", T("3 Pfeile (farbig)", "3 Arrows (Colored)")), ("3ArrowsGray", T("3 Pfeile (grau)", "3 Arrows (Gray)")), ("4Arrows", T("4 Pfeile (farbig)", "4 Arrows (Colored)")), ("5Arrows", T("5 Pfeile (farbig)", "5 Arrows (Colored)")),
        ("3TrafficLights1", T("3 Ampeln", "3 Traffic Lights")), ("4TrafficLights", T("4 Ampeln", "4 Traffic Lights")), ("3Symbols", T("3 Symbole", "3 Symbols")), ("5Quarters", T("5 Viertel", "5 Quarters")),
    ];

    /// <summary>Symbolsatz over the selection (thresholds at equal percent steps, as Excel's presets).</summary>
    public void AddIconSet(string set)
    {
        var count = int.TryParse(set[..1], out var number) ? number : 3;
        AddRule(new ConditionalFormatRule
        {
            Type = ConditionalFormatType.IconSet,
            IconSet = set,
            Thresholds = [.. Enumerable.Range(0, count).Select(index => new ConditionalValue(ConditionalValueType.Percent, (index * 100 / count).ToString(System.Globalization.CultureInfo.InvariantCulture)))],
        }, null, T("Symbolsatz", "Icon Set"));
    }

    private void AddRule(ConditionalFormatRule rule, DifferentialFormat? format, string label)
    {
        var sheet = ActiveSheet;
        var ranges = SelectedRanges.ToList();
        var priority = sheet.ConditionalFormats.SelectMany(existing => existing.Rules).Select(existing => existing.Priority).DefaultIfEmpty(0).Max() + 1;
        Execute(label, () => ChangeSheetState(sheet, () =>
        {
            int? formatId = null;
            if (format is not null)
            {
                var formats = Workbook.Styles.DifferentialFormats;
                var index = formats.IndexOf(format);
                if (index < 0)
                {
                    formats.Add(format);
                    index = formats.Count - 1;
                }

                formatId = index;
            }

            sheet.ConditionalFormats.Add(new ConditionalFormat(ranges, [rule with { Priority = priority, FormatId = formatId }]));
        }));
    }

    /// <summary>Regeln löschen: of the selected cells (rules whose ranges meet the selection) or of the whole sheet.</summary>
    public void ClearConditionalFormats(bool wholeSheet)
    {
        var sheet = ActiveSheet;
        var ranges = SelectedRanges.ToList();
        Execute(T("Regeln löschen", "Clear Rules"), () => ChangeSheetState(sheet, () =>
        {
            if (wholeSheet)
            {
                sheet.ConditionalFormats.Clear();
                return;
            }

            sheet.ConditionalFormats.RemoveAll(format => format.Ranges.Any(range => ranges.Any(range.Intersects)));
        }));
    }

    /// <summary>Regeln verwalten › Regel löschen: one conditional format of the sheet by its index.</summary>
    public void RemoveConditionalFormat(int index)
    {
        var sheet = ActiveSheet;
        if (index < 0 || index >= sheet.ConditionalFormats.Count)
        {
            return;
        }

        Execute(T("Regel löschen", "Delete Rule"), () => ChangeSheetState(sheet, () => sheet.ConditionalFormats.RemoveAt(index)));
    }

    /// <summary>A rule as the rules manager lists it ("Zellwert > 100", "Datenbalken", "Doppelte Werte" …).</summary>
    public string DescribeRule(ConditionalFormatRule rule)
    {
        string Value(int index) => index < rule.Formulas.Count ? "=" + rule.Formulas[index] : string.Empty;
        return rule.Type switch
        {
            ConditionalFormatType.CellIs => rule.Operator switch
            {
                ComparisonOperator.GreaterThan => F("Zellwert > {0}", "Cell Value > {0}", Value(0)),
                ComparisonOperator.LessThan => F("Zellwert < {0}", "Cell Value < {0}", Value(0)),
                ComparisonOperator.Equal => F("Zellwert = {0}", "Cell Value = {0}", Value(0)),
                ComparisonOperator.NotEqual => F("Zellwert <> {0}", "Cell Value <> {0}", Value(0)),
                ComparisonOperator.GreaterThanOrEqual => F("Zellwert >= {0}", "Cell Value >= {0}", Value(0)),
                ComparisonOperator.LessThanOrEqual => F("Zellwert <= {0}", "Cell Value <= {0}", Value(0)),
                ComparisonOperator.NotBetween => F("Zellwert nicht zwischen {0} und {1}", "Cell Value not between {0} and {1}", Value(0), Value(1)),
                _ => F("Zellwert zwischen {0} und {1}", "Cell Value between {0} and {1}", Value(0), Value(1)),
            },
            ConditionalFormatType.Expression => F("Formel: {0}", "Formula: {0}", Value(0)),
            ConditionalFormatType.ColorScale => rule.Colors.Count == 3 ? T("Farbskala (3 Farben)", "Color Scale (3 colors)") : T("Farbskala (2 Farben)", "Color Scale (2 colors)"),
            ConditionalFormatType.DataBar => T("Datenbalken", "Data Bars"),
            ConditionalFormatType.IconSet => T("Symbolsatz", "Icon Set"),
            ConditionalFormatType.Top10 => $"{(rule.Bottom ? T("Untere", "Bottom") : T("Obere", "Top"))} {rule.Rank}{(rule.Percent ? " %" : string.Empty)}",
            ConditionalFormatType.DuplicateValues => T("Doppelte Werte", "Duplicate Values"),
            ConditionalFormatType.UniqueValues => T("Eindeutige Werte", "Unique Values"),
            ConditionalFormatType.ContainsText => F("Zelle enthält „{0}“", "Cell contains “{0}”", rule.Text),
            ConditionalFormatType.NotContainsText => F("Zelle enthält nicht „{0}“", "Cell does not contain “{0}”", rule.Text),
            ConditionalFormatType.BeginsWith => F("Beginnt mit „{0}“", "Begins with “{0}”", rule.Text),
            ConditionalFormatType.EndsWith => F("Endet mit „{0}“", "Ends with “{0}”", rule.Text),
            ConditionalFormatType.AboveAverage => rule.AboveAverage ? T("Über dem Durchschnitt", "Above Average") : T("Unter dem Durchschnitt", "Below Average"),
            ConditionalFormatType.ContainsBlanks => T("Leere Zellen", "Blanks"),
            ConditionalFormatType.ContainsErrors => T("Fehler", "Errors"),
            ConditionalFormatType.TimePeriod => T("Datum", "Date"),
            _ => rule.Type.ToString(),
        };
    }
}
