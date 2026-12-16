using System.Globalization;
using System.Text;
using ThixData.Core.Store;

namespace ThixData.Core.Sql;

/// <summary>
/// Access's functions of queries, as SQLite functions over the working copy's values (text, integer, real; dates are days since 30.12.1899).
/// Null goes in → Null comes out, like Access; text compares without case (Option Compare Database); numbers become text the German way.
/// True is 1 (the working copy's Ja/Nein), False 0.
/// </summary>
public static class AccessFunctions
{
    private static readonly CultureInfo German = FieldValues.Culture;

    /// <summary>Functions whose result changes from call to call (never folded by SQLite).</summary>
    public static IReadOnlySet<string> Volatile { get; } = new HashSet<string>(StringComparer.Ordinal) { "now", "date", "time", "rnd", "timer" };

    /// <summary>Every function by its lower-case Access name.</summary>
    public static IReadOnlyList<(string Name, Func<object?[], object?> Function)> All { get; } =
    [
        ("nz", a => Arg(a, 0) ?? (a.Length > 1 ? Arg(a, 1) : string.Empty)),
        ("concat", Concat),
        ("pow", a => ToDouble(Arg(a, 0)) is { } x && ToDouble(Arg(a, 1)) is { } y ? Math.Pow(x, y) : null),
        ("mod", a => Int(a, 0) is { } x && Int(a, 1) is { } y && y != 0 ? x % y : null),
        ("intdiv", a => Int(a, 0) is { } x && Int(a, 1) is { } y && y != 0 ? x / y : null),
        ("left", a => Text(a, 0) is { } s && Int(a, 1) is { } n ? s[..(int)Math.Clamp(n, 0, s.Length)] : null),
        ("right", a => Text(a, 0) is { } s && Int(a, 1) is { } n ? s[(s.Length - (int)Math.Clamp(n, 0, s.Length))..] : null),
        ("mid", Mid),
        ("len", a => Text(a, 0) is { } s ? s.Length : null),
        ("instr", InStr),
        ("instrrev", InStrRev),
        ("ucase", a => Text(a, 0)?.ToUpper(German)),
        ("lcase", a => Text(a, 0)?.ToLower(German)),
        ("trim", a => Text(a, 0)?.Trim(' ')),
        ("ltrim", a => Text(a, 0)?.TrimStart(' ')),
        ("rtrim", a => Text(a, 0)?.TrimEnd(' ')),
        ("space", a => Int(a, 0) is { } n ? new string(' ', (int)Math.Clamp(n, 0, 65535)) : null),
        ("string", a => Int(a, 0) is { } n && Arg(a, 1) is { } c ? new string(c is string s && s.Length > 0 ? s[0] : (char)Convert.ToInt32(c, CultureInfo.InvariantCulture), (int)Math.Clamp(n, 0, 65535)) : null),
        ("replace", Replace),
        ("strreverse", a => Text(a, 0) is { } s ? new string(s.Reverse().ToArray()) : null),
        ("strcomp", a => Text(a, 0) is { } x && Text(a, 1) is { } y ? (long)Math.Sign(Int(a, 2) == 0 ? string.CompareOrdinal(x, y) : DataFunctions.Compare(x, y)) : null),
        ("asc", a => Text(a, 0) is { Length: > 0 } s ? (long)s[0] : null),
        ("ascw", a => Text(a, 0) is { Length: > 0 } s ? (long)s[0] : null),
        ("chr", a => Int(a, 0) is { } n ? ((char)n).ToString() : null),
        ("chrw", a => Int(a, 0) is { } n ? ((char)n).ToString() : null),
        ("hex", a => Int(a, 0) is { } n ? n.ToString("X", CultureInfo.InvariantCulture) : null),
        ("oct", a => Int(a, 0) is { } n ? Convert.ToString(n, 8) : null),
        ("val", a => Val(Text(a, 0))),
        ("str", a => ToDouble(Arg(a, 0)) is { } d ? (d >= 0 ? " " : string.Empty) + d.ToString("G15", CultureInfo.InvariantCulture) : null),
        ("format", Format),
        ("cstr", a => Arg(a, 0) is { } v ? TextOf(v) : null),
        ("cint", a => ToDouble(Arg(a, 0)) is { } d ? (long)Math.Round(d, MidpointRounding.ToEven) : null),
        ("clng", a => ToDouble(Arg(a, 0)) is { } d ? (long)Math.Round(d, MidpointRounding.ToEven) : null),
        ("cbyte", a => ToDouble(Arg(a, 0)) is { } d ? (long)Math.Round(d, MidpointRounding.ToEven) : null),
        ("cdbl", a => ToDouble(Arg(a, 0))),
        ("csng", a => ToDouble(Arg(a, 0)) is { } d ? (double)(float)d : null),
        ("ccur", a => ToDouble(Arg(a, 0)) is { } d ? Math.Round(d, 4, MidpointRounding.ToEven) : null),
        ("cdec", a => ToDouble(Arg(a, 0))),
        ("cvar", a => Arg(a, 0)),
        ("cdate", a => DataFunctions.ToDate(Arg(a, 0)) is { } d ? d.ToOADate() : null),
        ("cbool", a => ToDouble(Arg(a, 0)) is { } d ? (d != 0 ? 1L : 0L) : Text(a, 0) is { } s ? (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("wahr", StringComparison.OrdinalIgnoreCase) ? 1L : 0L) : null),
        ("int", a => ToDouble(Arg(a, 0)) is { } d ? Whole(Math.Floor(d)) : null),
        ("fix", a => ToDouble(Arg(a, 0)) is { } d ? Whole(Math.Truncate(d)) : null),
        ("abs", a => Arg(a, 0) is long l ? Math.Abs(l) : ToDouble(Arg(a, 0)) is { } d ? Math.Abs(d) : null),
        ("sgn", a => ToDouble(Arg(a, 0)) is { } d ? (long)Math.Sign(d) : null),
        ("sqr", a => ToDouble(Arg(a, 0)) is { } d ? Math.Sqrt(d) : null),
        ("exp", a => ToDouble(Arg(a, 0)) is { } d ? Math.Exp(d) : null),
        ("log", a => ToDouble(Arg(a, 0)) is { } d ? Math.Log(d) : null),
        ("sin", a => ToDouble(Arg(a, 0)) is { } d ? Math.Sin(d) : null),
        ("cos", a => ToDouble(Arg(a, 0)) is { } d ? Math.Cos(d) : null),
        ("tan", a => ToDouble(Arg(a, 0)) is { } d ? Math.Tan(d) : null),
        ("atn", a => ToDouble(Arg(a, 0)) is { } d ? Math.Atan(d) : null),
        ("round", a => ToDouble(Arg(a, 0)) is { } d ? Math.Round(d, (int)Math.Clamp(Int(a, 1) ?? 0, 0, 15), MidpointRounding.ToEven) : null),
        ("rnd", _ => Random.Shared.NextDouble()),
        ("timer", _ => DateTime.Now.TimeOfDay.TotalSeconds),
        ("date", _ => DateTime.Today.ToOADate()),
        ("now", _ => Seconds(DateTime.Now).ToOADate()),
        ("time", _ => (FieldValues.DayZero + Seconds(DateTime.Now).TimeOfDay).ToOADate()),
        ("year", a => DateOf(a, 0) is { } d ? d.Year : null),
        ("month", a => DateOf(a, 0) is { } d ? d.Month : null),
        ("day", a => DateOf(a, 0) is { } d ? d.Day : null),
        ("hour", a => DateOf(a, 0) is { } d ? d.Hour : null),
        ("minute", a => DateOf(a, 0) is { } d ? d.Minute : null),
        ("second", a => DateOf(a, 0) is { } d ? d.Second : null),
        ("weekday", a => DateOf(a, 0) is { } d ? Weekday(d, (int)(Int(a, 1) ?? 1)) : null),
        ("dateserial", DateSerial),
        ("timeserial", a => Int(a, 0) is { } h && Int(a, 1) is { } m && Int(a, 2) is { } s ? (FieldValues.DayZero + new TimeSpan((int)h, (int)m, (int)s)).ToOADate() : null),
        ("datevalue", a => DateOf(a, 0) is { } d ? d.Date.ToOADate() : null),
        ("timevalue", a => DateOf(a, 0) is { } d ? (FieldValues.DayZero + d.TimeOfDay).ToOADate() : null),
        ("dateadd", DateAdd),
        ("datediff", DateDiff),
        ("datepart", DatePart),
        ("monthname", a => Int(a, 0) is { } m and >= 1 and <= 12 ? (Int(a, 1) is { } abbr && abbr != 0 ? German.DateTimeFormat.AbbreviatedMonthNames[m - 1] : German.DateTimeFormat.MonthNames[m - 1]) : null),
        ("weekdayname", WeekdayName),
        ("isnull", a => Arg(a, 0) is null ? 1L : 0L),
        ("isnumeric", a => Arg(a, 0) switch { null => 0L, long or double => 1L, string s => double.TryParse(s.Replace(",", ".", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? 1L : 0L, _ => 0L }),
        ("isdate", a => Arg(a, 0) is string s ? (DataFunctions.ToDate(s) is not null ? 1L : 0L) : 0L),
    ];

    private static object? Arg(object?[] args, int index) => index < args.Length && args[index] is not DBNull ? args[index] : null;

    private static string? Text(object?[] args, int index) => Arg(args, index) is { } value ? TextOf(value) : null;

    private static long? Int(object?[] args, int index) => ToDouble(Arg(args, index)) is { } d ? (long)Math.Round(d, MidpointRounding.ToEven) : null;

    private static object Whole(double value) => Math.Abs(value) < 9e18 ? (long)value : value;

    private static DateTime Seconds(DateTime time) => new(time.Ticks - time.Ticks % TimeSpan.TicksPerSecond, time.Kind);

    /// <summary>A value as Access writes it into text: numbers the German way, everything else as it is.</summary>
    public static string TextOf(object value) => value switch
    {
        string s => s,
        double d => d.ToString("G15", German),
        long l => l.ToString(German),
        byte[] bytes => Encoding.Unicode.GetString(bytes),
        _ => Convert.ToString(value, German) ?? string.Empty,
    };

    /// <summary>A number of a value (text like "12,5" or "12.5" too), or null.</summary>
    public static double? ToDouble(object? value) => value switch
    {
        null or DBNull => null,
        long l => l,
        double d => d,
        int i => i,
        string s when double.TryParse(s, NumberStyles.Float, German, out var d) => d,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };

    private static DateTime? DateOf(object?[] args, int index) => DataFunctions.ToDate(Arg(args, index));

    /// <summary>The &amp; operator: Null counts as empty text; two Nulls give Null.</summary>
    private static object? Concat(object?[] args)
    {
        if (args.All(arg => arg is null or DBNull))
        {
            return null;
        }

        var result = new StringBuilder();
        foreach (var arg in args)
        {
            if (arg is not null and not DBNull)
            {
                result.Append(TextOf(arg));
            }
        }

        return result.ToString();
    }

    private static object? Mid(object?[] args)
    {
        if (Text(args, 0) is not { } s || Int(args, 1) is not { } start || start < 1)
        {
            return null;
        }

        var from = (int)Math.Min(start - 1, s.Length);
        var length = args.Length > 2 && Int(args, 2) is { } n ? (int)Math.Clamp(n, 0, s.Length - from) : s.Length - from;
        return s.Substring(from, length);
    }

    private static object? InStr(object?[] args)
    {
        var offset = 0;
        long start = 1;
        if (args.Length >= 3 && Arg(args, 0) is long or double)
        {
            start = Int(args, 0) ?? 1;
            offset = 1;
        }

        if (Text(args, offset) is not { } text || Text(args, offset + 1) is not { } part)
        {
            return null;
        }

        if (start < 1 || start > text.Length + 1)
        {
            return 0L;
        }

        var binary = args.Length > offset + 2 && Int(args, offset + 2) == 0;
        var found = binary
            ? text.IndexOf(part, (int)start - 1, StringComparison.Ordinal)
            : German.CompareInfo.IndexOf(text, part, (int)start - 1, CompareOptions.IgnoreCase);
        return found + 1L;
    }

    private static object? InStrRev(object?[] args)
    {
        if (Text(args, 0) is not { } text || Text(args, 1) is not { } part)
        {
            return null;
        }

        var start = args.Length > 2 && Int(args, 2) is { } s && s > 0 ? (int)Math.Min(s, text.Length) : text.Length;
        if (text.Length == 0)
        {
            return 0L;
        }

        var found = German.CompareInfo.LastIndexOf(text, part, start - 1, start, CompareOptions.IgnoreCase);
        return found + 1L;
    }

    private static object? Replace(object?[] args)
    {
        if (Text(args, 0) is not { } text || Text(args, 1) is not { } find || Text(args, 2) is not { } with)
        {
            return null;
        }

        var start = args.Length > 3 && Int(args, 3) is { } s ? (int)Math.Clamp(s, 1, text.Length + 1) : 1;
        var count = args.Length > 4 && Int(args, 4) is { } c ? c : -1;
        var binary = args.Length > 5 && Int(args, 5) == 0;
        var source = text[(start - 1)..];
        if (find.Length == 0)
        {
            return source;
        }

        var result = new StringBuilder();
        var at = 0;
        var done = 0L;
        while (count < 0 || done < count)
        {
            var next = binary ? source.IndexOf(find, at, StringComparison.Ordinal) : German.CompareInfo.IndexOf(source, find, at, CompareOptions.IgnoreCase);
            if (next < 0)
            {
                break;
            }

            result.Append(source, at, next - at).Append(with);
            at = next + find.Length;
            done++;
        }

        return result.Append(source, at, source.Length - at).ToString();
    }

    private static object? Val(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var digits = new StringBuilder();
        var seenPoint = false;
        foreach (var ch in text.Replace(" ", string.Empty, StringComparison.Ordinal))
        {
            if (char.IsDigit(ch) || ch is '-' or '+' && digits.Length == 0)
            {
                digits.Append(ch);
            }
            else if (ch == '.' && !seenPoint)
            {
                seenPoint = true;
                digits.Append(ch);
            }
            else
            {
                break;
            }
        }

        return double.TryParse(digits.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0.0;
    }

    private static int Weekday(DateTime date, int firstDay)
    {
        // Access: 1 = Sunday … 7 = Saturday with vbSunday (1); vbMonday (2) makes Monday 1
        var sundayBased = (int)date.DayOfWeek + 1;
        var first = Math.Clamp(firstDay, 1, 7);
        return (sundayBased - first + 7) % 7 + 1;
    }

    private static object? WeekdayName(object?[] args)
    {
        if (Int(args, 0) is not { } day || day is < 1 or > 7)
        {
            return null;
        }

        var abbreviate = args.Length > 1 && Int(args, 1) is { } a && a != 0;
        var first = args.Length > 2 && Int(args, 2) is { } f ? (int)f : 1;
        var index = (int)((day - 1 + first - 1) % 7);
        return abbreviate ? German.DateTimeFormat.AbbreviatedDayNames[index] : German.DateTimeFormat.DayNames[index];
    }

    private static object? DateSerial(object?[] args)
    {
        if (Int(args, 0) is not { } year || Int(args, 1) is not { } month || Int(args, 2) is not { } day)
        {
            return null;
        }

        if (year is >= 0 and < 30)
        {
            year += 2000;
        }
        else if (year is >= 30 and < 100)
        {
            year += 1900;
        }

        var date = new DateTime((int)Math.Clamp(year, 100, 9999), 1, 1).AddMonths((int)month - 1).AddDays(day - 1);
        return date.ToOADate();
    }

    private static object? DateAdd(object?[] args)
    {
        if (Text(args, 0) is not { } interval || ToDouble(Arg(args, 1)) is not { } amount || DateOf(args, 2) is not { } date)
        {
            return null;
        }

        var n = (int)Math.Truncate(amount);
        var result = interval.ToLowerInvariant() switch
        {
            "yyyy" => date.AddYears(n),
            "q" => date.AddMonths(3 * n),
            "m" => date.AddMonths(n),
            "y" or "d" or "w" => date.AddDays(n),
            "ww" => date.AddDays(7 * n),
            "h" => date.AddHours(n),
            "n" => date.AddMinutes(n),
            "s" => date.AddSeconds(n),
            _ => throw new ArgumentException(T("Ungültiges Intervall: ", "Invalid interval: ") + interval),
        };
        return result.ToOADate();
    }

    private static object? DateDiff(object?[] args)
    {
        if (Text(args, 0) is not { } interval || DateOf(args, 1) is not { } first || DateOf(args, 2) is not { } second)
        {
            return null;
        }

        var firstDay = args.Length > 3 && Int(args, 3) is { } f ? (int)f : 1;
        static long Floor(double value) => (long)Math.Floor(value);
        var zero = FieldValues.DayZero;
        return interval.ToLowerInvariant() switch
        {
            "yyyy" => (long)(second.Year - first.Year),
            "q" => (long)((second.Year * 4 + (second.Month - 1) / 3) - (first.Year * 4 + (first.Month - 1) / 3)),
            "m" => (long)((second.Year * 12 + second.Month) - (first.Year * 12 + first.Month)),
            "y" or "d" => (long)(second.Date - first.Date).TotalDays,
            "w" => (long)((second.Date - first.Date).TotalDays / 7),
            "ww" => Floor(((second.Date - zero).TotalDays - Weekday(second, firstDay) + 1) / 7) - Floor(((first.Date - zero).TotalDays - Weekday(first, firstDay) + 1) / 7),
            "h" => Floor((second - zero).TotalHours) - Floor((first - zero).TotalHours),
            "n" => Floor((second - zero).TotalMinutes) - Floor((first - zero).TotalMinutes),
            "s" => Floor((second - zero).TotalSeconds) - Floor((first - zero).TotalSeconds),
            _ => throw new ArgumentException(T("Ungültiges Intervall: ", "Invalid interval: ") + interval),
        };
    }

    private static object? DatePart(object?[] args)
    {
        if (Text(args, 0) is not { } interval || DateOf(args, 1) is not { } date)
        {
            return null;
        }

        var firstDay = args.Length > 2 && Int(args, 2) is { } f ? (int)f : 1;
        var firstWeek = args.Length > 3 && Int(args, 3) is { } w ? (int)w : 1;
        return interval.ToLowerInvariant() switch
        {
            "yyyy" => (long)date.Year,
            "q" => (long)((date.Month - 1) / 3 + 1),
            "m" => (long)date.Month,
            "y" => (long)date.DayOfYear,
            "d" => (long)date.Day,
            "w" => (long)Weekday(date, firstDay),
            "ww" => (long)WeekOfYear(date, firstDay, firstWeek),
            "h" => (long)date.Hour,
            "n" => (long)date.Minute,
            "s" => (long)date.Second,
            _ => throw new ArgumentException(T("Ungültiges Intervall: ", "Invalid interval: ") + interval),
        };
    }

    private static int WeekOfYear(DateTime date, int firstDay, int firstWeek)
    {
        var rule = firstWeek switch
        {
            2 => CalendarWeekRule.FirstFourDayWeek,
            3 => CalendarWeekRule.FirstFullWeek,
            _ => CalendarWeekRule.FirstDay,
        };
        var day = (DayOfWeek)((Math.Clamp(firstDay, 1, 7) - 1) % 7);
        return CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(date, rule, day);
    }

    /// <summary>Access's Format(): named formats ("Short Date", "Currency" …) and its codes for dates (yyyy mm dd hh nn ss q ww), numbers (0 # , . %) and text (@ &gt; &lt;).</summary>
    private static object? Format(object?[] args)
    {
        var value = Arg(args, 0);
        if (value is null)
        {
            return null;
        }

        var format = args.Length > 1 ? Text(args, 1) : null;
        if (string.IsNullOrEmpty(format))
        {
            return TextOf(value);
        }

        switch (format.ToLowerInvariant())
        {
            case "general date" or "standarddatum":
                return DataFunctions.ToDate(value) is { } g ? (g.TimeOfDay == TimeSpan.Zero ? g.ToString("dd.MM.yyyy", German) : g.ToString("dd.MM.yyyy HH:mm:ss", German)) : TextOf(value);
            case "long date" or "datum, lang":
                return DataFunctions.ToDate(value)?.ToString("dddd, d. MMMM yyyy", German);
            case "medium date" or "datum, mittel":
                return DataFunctions.ToDate(value)?.ToString("dd. MMM. yy", German);
            case "short date" or "datum, kurz":
                return DataFunctions.ToDate(value)?.ToString("dd.MM.yyyy", German);
            case "long time" or "zeit, lang":
                return DataFunctions.ToDate(value)?.ToString("HH:mm:ss", German);
            case "medium time" or "zeit, mittel":
                return DataFunctions.ToDate(value)?.ToString("hh:mm tt", CultureInfo.InvariantCulture);
            case "short time" or "zeit, kurz":
                return DataFunctions.ToDate(value)?.ToString("HH:mm", German);
            case "currency" or "euro" or "währung":
                return ToDouble(value) is { } c ? c.ToString("N2", German) + " €" : TextOf(value);
            case "fixed" or "festkommazahl":
                return ToDouble(value) is { } x ? x.ToString("F2", German) : TextOf(value);
            case "standard" or "standardzahl":
                return ToDouble(value) is { } st ? st.ToString("N2", German) : TextOf(value);
            case "percent" or "prozent" or "prozentzahl":
                return ToDouble(value) is { } p ? (p * 100).ToString("F2", German) + " %" : TextOf(value);
            case "scientific":
                return ToDouble(value) is { } sc ? sc.ToString("0.00E+00", German) : TextOf(value);
            case "general number":
                return ToDouble(value) is { } gn ? gn.ToString("G15", German) : TextOf(value);
            case "yes/no" or "ja/nein":
                return ToDouble(value) is { } yn ? (yn != 0 ? "Ja" : "Nein") : TextOf(value);
            case "true/false" or "wahr/falsch":
                return ToDouble(value) is { } tf ? (tf != 0 ? "Wahr" : "Falsch") : TextOf(value);
            case "on/off" or "ein/aus":
                return ToDouble(value) is { } oo ? (oo != 0 ? "Ein" : "Aus") : TextOf(value);
        }

        if (format.Contains('@', StringComparison.Ordinal) || format.StartsWith('>') || format.StartsWith('<'))
        {
            var text = TextOf(value);
            return format.StartsWith('>') ? text.ToUpper(German) : format.StartsWith('<') ? text.ToLower(German) : format.Replace("@", text, StringComparison.Ordinal);
        }

        if (IsDateFormat(format) && DataFunctions.ToDate(value) is { } date)
        {
            return FormatDate(date, format);
        }

        return ToDouble(value) is { } number ? number.ToString(format, German) : TextOf(value);
    }

    private static bool IsDateFormat(string format) =>
        !format.Contains('0', StringComparison.Ordinal) && !format.Contains('#', StringComparison.Ordinal)
        && format.IndexOfAny(['y', 'm', 'd', 'h', 'n', 's', 'q', 'w', 'Y', 'M', 'D', 'H', 'N', 'S', 'j', 't', 'J', 'T']) >= 0;

    private static string FormatDate(DateTime date, string format)
    {
        var result = new StringBuilder();
        var index = 0;
        while (index < format.Length)
        {
            var ch = char.ToLowerInvariant(format[index]);
            var run = 1;
            while (index + run < format.Length && char.ToLowerInvariant(format[index + run]) == ch)
            {
                run++;
            }

            var previousIsHour = result.Length > 0 && index > 0 && format.LastIndexOfAny(['h', 'H'], index - 1) is var h && h >= 0
                                 && format[(h + 1)..index].All(c => !char.IsLetter(c));
            switch (ch)
            {
                case 'y' or 'j':
                    result.Append(run >= 4 ? date.ToString("yyyy", German) : run >= 2 ? date.ToString("yy", German) : date.DayOfYear.ToString(German));
                    break;
                case 'm' when previousIsHour:
                case 'n':
                    result.Append(run >= 2 ? date.ToString("mm", German) : date.Minute.ToString(German));
                    break;
                case 'm':
                    result.Append(run switch { >= 4 => date.ToString("MMMM", German), 3 => date.ToString("MMM", German), 2 => date.ToString("MM", German), _ => date.Month.ToString(German) });
                    break;
                case 'd' or 't':
                    result.Append(run switch { >= 4 => date.ToString("dddd", German), 3 => date.ToString("ddd", German), 2 => date.ToString("dd", German), _ => date.Day.ToString(German) });
                    break;
                case 'h':
                    result.Append(run >= 2 ? date.ToString("HH", German) : date.Hour.ToString(German));
                    break;
                case 's':
                    result.Append(run >= 2 ? date.ToString("ss", German) : date.Second.ToString(German));
                    break;
                case 'q':
                    result.Append(((date.Month - 1) / 3 + 1).ToString(German));
                    break;
                case 'w' when run >= 2:
                    result.Append(WeekOfYear(date, 2, 2).ToString(German));
                    break;
                case 'w':
                    result.Append(Weekday(date, 1).ToString(German));
                    break;
                case '\\' when index + 1 < format.Length:
                    result.Append(format[index + 1]);
                    index += 2;
                    continue;
                default:
                    result.Append(format, index, run);
                    break;
            }

            index += run;
        }

        return result.ToString();
    }
}
