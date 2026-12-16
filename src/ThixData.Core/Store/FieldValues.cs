using System.Globalization;
using System.Text;
using ThixData.Core.Model;
using ThixOffice.Core.Models;

namespace ThixData.Core.Store;

/// <summary>
/// The values of fields in their three forms: the CLR value the core works with (<c>string</c>, <c>long</c>, <c>double</c>, <c>decimal</c>,
/// <c>DateTime</c>, <c>bool</c>, <c>Guid</c>, <c>byte[]</c>), what the SQLite working copy stores (text, integer, real, blob – dates as
/// ISO text, Ja/Nein as 0/1, GUIDs as "{…}"), and the German text the datasheet shows and reads (Access's formats).
/// </summary>
public static class FieldValues
{
    /// <summary>German numbers and dates; two-digit years 1930–2029 like Access.</summary>
    public static CultureInfo Culture { get; } = CreateCulture();

    /// <summary>Access's day zero: 30.12.1899 (a time without a date is on it).</summary>
    public static readonly DateTime DayZero = new(1899, 12, 30);

    private static readonly string[] DateInputFormats =
    [
        "d.M.yyyy", "d.M.yy", "d.M.", "d.M.yyyy H:m", "d.M.yyyy H:m:s", "d.M.yy H:m", "d.M.yy H:m:s", "d.M.yyyy H:m:s.fff",
        "yyyy-M-d", "yyyy-M-d H:m", "yyyy-M-d H:m:s", "yyyy-M-dTH:m:s", "yyyy-M-dTH:m:s.FFFFFFF", "yyyy-M-d H:m:s.FFFFFFF", "H:m", "H:m:s",
        "d. MMMM yyyy", "dddd, d. MMMM yyyy", "d. MMM yyyy", "d. MMM. yy",
    ];

    private static CultureInfo CreateCulture()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.DateTimeFormat.Calendar.TwoDigitYearMax = 2029;
        return culture;
    }

    /// <summary>
    /// What the working copy stores for a CLR value of <paramref name="field"/> (null stays null); <paramref name="oleDates"/>: dates as Access's day
    /// numbers (the copy of an Access database), else as ISO text (a SQLite file).
    /// </summary>
    public static object? ToStorage(FieldSchema field, object? value, bool oleDates = false)
    {
        if (value is null or DBNull)
        {
            return null;
        }

        switch (field.Type)
        {
            case FieldType.ShortText or FieldType.LongText or FieldType.Hyperlink:
                return value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
            case FieldType.Byte or FieldType.Integer or FieldType.Long or FieldType.BigInt or FieldType.Attachment:
                return value switch
                {
                    bool flag => flag ? 1L : 0L,
                    string text => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : text,
                    _ => Convert.ToInt64(value, CultureInfo.InvariantCulture),
                };
            case FieldType.Single or FieldType.Double or FieldType.Decimal or FieldType.Currency:
                return value switch
                {
                    string text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : text,
                    float single => (double)(decimal)single, // 0.1f as 0.1, not 0.100000001490116
                    _ => Convert.ToDouble(value, CultureInfo.InvariantCulture),
                };
            case FieldType.DateTime:
                return value is DateTime date ? (oleDates ? date.ToOADate() : StorageText(date)) : value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
            case FieldType.YesNo:
                return value switch
                {
                    bool flag => flag ? 1L : 0L,
                    _ => Convert.ToInt64(value, CultureInfo.InvariantCulture) != 0 ? 1L : 0L,
                };
            case FieldType.ReplicationId:
                return value is Guid guid ? guid.ToString("B").ToUpperInvariant() : value as string ?? value.ToString();
            default:
                return value as byte[] ?? (value is string s ? Encoding.UTF8.GetBytes(s) : value);
        }
    }

    /// <summary>The CLR value of what the working copy stores (a value of another kind – SQLite is not strict – comes back as it is).</summary>
    public static object? FromStorage(FieldSchema field, object? stored)
    {
        if (stored is null or DBNull)
        {
            return null;
        }

        switch (field.Type)
        {
            case FieldType.ShortText or FieldType.LongText or FieldType.Hyperlink:
                return stored;
            case FieldType.Byte or FieldType.Integer or FieldType.Long or FieldType.BigInt or FieldType.Attachment:
                return stored is double integral && integral == Math.Floor(integral) && Math.Abs(integral) < 9e15 ? (long)integral : stored;
            case FieldType.Single or FieldType.Double:
                return stored is long count ? (double)count : stored;
            case FieldType.Decimal or FieldType.Currency:
                return stored switch
                {
                    long whole => (decimal)whole,
                    double real when Math.Abs(real) < 7.9e27 => Math.Round((decimal)real, field.Type == FieldType.Currency ? 4 : Math.Clamp(field.Scale, 0, 28)),
                    string text when decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => number,
                    _ => stored,
                };
            case FieldType.DateTime:
                return stored switch
                {
                    double serial when serial is > -657435 and < 2958466 => DateTime.FromOADate(serial),
                    long whole when whole is > -657435 and < 2958466 => DateTime.FromOADate(whole),
                    string text when TryParseStorageDate(text, out var date) => date,
                    _ => stored,
                };
            case FieldType.YesNo:
                return stored switch
                {
                    long number => number != 0,
                    double real => real != 0,
                    string text => text is "1" or "-1" || text.Equals("true", StringComparison.OrdinalIgnoreCase),
                    _ => stored,
                };
            case FieldType.ReplicationId:
                return stored is string guidText && Guid.TryParse(guidText, out var guid) ? guid : stored;
            default:
                return stored;
        }
    }

    /// <summary>A date as the working copy stores it: <c>2026-12-05 14:30:00</c> (milliseconds only when it has some).</summary>
    public static string StorageText(DateTime date) =>
        date.Millisecond == 0
            ? date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : date.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

    /// <summary>Reads a date the way SQLite files write them (ISO text with or without time, "T", "Z").</summary>
    public static bool TryParseStorageDate(string text, out DateTime date)
    {
        date = default;
        if (text.Length < 8)
        {
            return false;
        }

        if (DateTime.TryParseExact(text, ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF",
                "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out date);
    }

    /// <summary>The text the datasheet shows for a CLR value of <paramref name="field"/> (Access's display, the field's Format).</summary>
    public static string Format(FieldSchema field, object? value)
    {
        if (value is null or DBNull)
        {
            return string.Empty;
        }

        switch (value)
        {
            case string text:
                return field.Type == FieldType.Hyperlink ? HyperlinkDisplay(text) : text;
            case bool flag:
                return FormatYesNo(field.Format, flag);
            case DateTime date:
                return FormatDate(field.Format, date);
            case Guid guid:
                return guid.ToString("B").ToUpperInvariant();
            case byte[] bytes:
                return field.Type == FieldType.OleObject ? OleLabel(bytes) : $"<{bytes.Length:N0} Bytes>".Replace(",", ".", StringComparison.Ordinal);
        }

        if (field.Type == FieldType.Attachment)
        {
            return "(Anlage)";
        }

        return FormatNumber(field, value);
    }

    /// <summary>The text an editor starts with (Access shows dates in full and numbers without their format while you type).</summary>
    public static string EditText(FieldSchema field, object? value) => value switch
    {
        null or DBNull => string.Empty,
        DateTime date => date.TimeOfDay == TimeSpan.Zero ? date.ToString("dd.MM.yyyy", Culture)
            : date.Date == DayZero ? date.ToString("HH:mm:ss", Culture) : date.ToString("dd.MM.yyyy HH:mm:ss", Culture),
        double real => real.ToString("R", Culture),
        float single => single.ToString("R", Culture),
        decimal number => number.ToString(Culture),
        long or int or short or byte => Convert.ToString(value, Culture)!,
        string text => text,
        _ => Format(field, value),
    };

    private static string FormatYesNo(string? format, bool flag) => format switch
    {
        "True/False" or "Wahr/Falsch" => flag ? "Wahr" : "Falsch",
        "On/Off" or "Ein/Aus" => flag ? "Ein" : "Aus",
        _ => flag ? "Ja" : "Nein",
    };

    private static string FormatDate(string? format, DateTime date)
    {
        switch (format)
        {
            case "Long Date" or "Datum, lang":
                return date.ToString("dddd, d. MMMM yyyy", Culture);
            case "Medium Date" or "Datum, mittel":
                return date.ToString("dd. MMM. yy", Culture);
            case "Short Date" or "Datum, kurz":
                return date.ToString("dd.MM.yyyy", Culture);
            case "Long Time" or "Zeit, lang":
                return date.ToString("HH:mm:ss", Culture);
            case "Medium Time" or "Zeit, mittel":
                return date.ToString("hh:mm tt", CultureInfo.InvariantCulture);
            case "Short Time" or "Zeit, kurz":
                return date.ToString("HH:mm", Culture);
        }

        if (!string.IsNullOrEmpty(format) && format is not ("General Date" or "Standarddatum"))
        {
            try
            {
                return date.ToString(AccessDateFormat(format), Culture);
            }
            catch (FormatException)
            {
                // falls through to the general date
            }
        }

        // Standarddatum: the date, the time only when it has one, a time without a date alone
        if (date.Date == DayZero && date.TimeOfDay != TimeSpan.Zero)
        {
            return date.ToString("HH:mm:ss", Culture);
        }

        return date.TimeOfDay == TimeSpan.Zero ? date.ToString("dd.MM.yyyy", Culture) : date.ToString("dd.MM.yyyy HH:mm:ss", Culture);
    }

    /// <summary>Access's own date format codes (tt.mm.jjjj, dd.mm.yyyy, hh:nn) as .NET's.</summary>
    private static string AccessDateFormat(string format)
    {
        var result = new StringBuilder(format.Length);
        foreach (var ch in format)
        {
            result.Append(ch switch
            {
                't' or 'T' => 'd',
                'j' or 'J' => 'y',
                'n' or 'N' => 'm',
                'm' or 'M' => 'M',
                'h' => 'H',
                _ => ch,
            });
        }

        return result.ToString();
    }

    private static string FormatNumber(FieldSchema field, object value)
    {
        var number = value switch
        {
            decimal d => d,
            double r when Math.Abs(r) < 7.9e27 && !double.IsNaN(r) => (decimal)r,
            float f when Math.Abs(f) < 7.9e27f && !float.IsNaN(f) => (decimal)f,
            long l => l,
            int i => i,
            short s => s,
            byte b => b,
            _ => (decimal?)null,
        };
        if (number is null)
        {
            return Convert.ToString(value, Culture) ?? string.Empty;
        }

        var places = field.DecimalPlaces;
        string Fixed(string pattern, int defaultPlaces) => number.Value.ToString(pattern + (places ?? defaultPlaces).ToString(CultureInfo.InvariantCulture), Culture);
        switch (field.Format)
        {
            case "Currency" or "Währung" or "Euro":
                return Fixed("N", 2) + " €";
            case "Fixed" or "Festkommazahl":
                return Fixed("F", 2);
            case "Standard" or "Standardzahl":
                return Fixed("N", 2);
            case "Percent" or "Prozentzahl" or "Prozent":
                return (number.Value * 100).ToString("F" + (places ?? 2).ToString(CultureInfo.InvariantCulture), Culture) + " %";
            case "Scientific" or "Exponentialzahl":
                return ((double)number.Value).ToString("0.00E+00", Culture);
            case "Yes/No" or "Ja/Nein":
                return number.Value != 0 ? "Ja" : "Nein";
        }

        if (field.Type == FieldType.Currency && string.IsNullOrEmpty(field.Format))
        {
            return Fixed("N", 2) + " €";
        }

        if (places is { } fixedPlaces)
        {
            return number.Value.ToString("F" + fixedPlaces.ToString(CultureInfo.InvariantCulture), Culture);
        }

        return value switch
        {
            double real => real.ToString("G15", Culture),
            float single => ((double)(decimal)single).ToString("G7", Culture),
            decimal exact => exact.ToString(Culture),
            _ => number.Value.ToString(Culture),
        };
    }

    /// <summary>Access keeps a link as "Text#Adresse#Unteradresse#": the datasheet shows the text (or the address).</summary>
    public static string HyperlinkDisplay(string stored)
    {
        var parts = stored.Split('#');
        if (parts.Length < 2)
        {
            return stored;
        }

        return parts[0].Length > 0 ? parts[0] : parts[1];
    }

    /// <summary>The address of a link field's value (the part after the first #), or the text itself.</summary>
    public static string HyperlinkAddress(string stored)
    {
        var parts = stored.Split('#');
        return parts.Length >= 2 && parts[1].Length > 0 ? parts[1] : parts[0];
    }

    private static string OleLabel(byte[] bytes)
    {
        if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == (byte)'P')
        {
            return T("PNG-Bild", "PNG image");
        }

        if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            return T("JPEG-Bild", "JPEG image");
        }

        return bytes.Length > 2 && bytes[0] == 0x15 && bytes[1] == 0x1C ? T("OLE-Objekt", "OLE Object") : T("Binärdaten", "Binary data");
    }

    /// <summary>
    /// Reads what was typed into a cell of <paramref name="field"/> (German numbers and dates; an empty text is Null). A value that does not fit is a
    /// <see cref="BusinessException"/> with Access's words at the field's name.
    /// </summary>
    public static object? Parse(FieldSchema field, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (FieldTypes.IsText(field.Type) && !string.IsNullOrEmpty(text) && field.AllowZeroLength)
            {
                return text;
            }

            return null;
        }

        var input = text.Trim();
        switch (field.Type)
        {
            case FieldType.ShortText:
                if (text.Length > field.Size)
                {
                    throw new BusinessException(T($"Der Text ist zu lang für das Feld „{field.Name}“: höchstens {field.Size} Zeichen.", $"The text is too long for the field “{field.Name}”: at most {field.Size} characters."), field.Name);
                }

                return text;
            case FieldType.LongText or FieldType.Hyperlink:
                return text;
            case FieldType.Byte:
                return ParseWhole(field, input, 0, 255);
            case FieldType.Integer:
                return ParseWhole(field, input, short.MinValue, short.MaxValue);
            case FieldType.Long:
                return ParseWhole(field, input, int.MinValue, int.MaxValue);
            case FieldType.BigInt:
                return ParseWhole(field, input, long.MinValue, long.MaxValue);
            case FieldType.Single:
                return (double)(decimal)(float)ParseDecimal(field, input);
            case FieldType.Double:
                return ParseDouble(field, input);
            case FieldType.Currency:
                return Math.Round(ParseDecimal(field, input), 4);
            case FieldType.Decimal:
                var number = ParseDecimal(field, input);
                var rounded = Math.Round(number, Math.Clamp(field.Scale, 0, 28));
                if (DigitsBeforePoint(rounded) > field.Precision - field.Scale)
                {
                    throw Mismatch(field);
                }

                return rounded;
            case FieldType.DateTime:
                return ParseDate(field, input);
            case FieldType.YesNo:
                return ParseYesNo(field, input);
            case FieldType.ReplicationId:
                return Guid.TryParse(input, out var guid) ? guid : throw Mismatch(field);
            default:
                throw new BusinessException(T($"Das Feld „{field.Name}“ kann hier nicht geändert werden.", $"The field “{field.Name}” can’t be changed here."), field.Name);
        }
    }

    /// <summary>Access's message for a value of the wrong kind.</summary>
    public static BusinessException Mismatch(FieldSchema field) =>
        new(T($"Der eingegebene Wert passt nicht zum Datentyp „{FieldTypes.DataTypeName(field)}“ des Feldes „{field.Name}“.", $"The value you entered doesn’t match the {FieldTypes.DataTypeName(field)} data type of the field “{field.Name}”."), field.Name);

    private static long ParseWhole(FieldSchema field, string input, long min, long max)
    {
        var number = ParseDecimal(field, input);
        var whole = Math.Round(number, MidpointRounding.ToEven); // Access rounds 2,5 to 2 when it stores a number into an integer field
        if (whole < min || whole > max)
        {
            throw new BusinessException(IsGerman
                ? $"Der Wert ist für das Feld „{field.Name}“ zu groß oder zu klein ({min:N0} bis {max:N0}).".Replace(",", ".", StringComparison.Ordinal)
                : $"The value is too large or too small for the field “{field.Name}” ({min:N0} to {max:N0}).", field.Name);
        }

        return (long)whole;
    }

    private static double ParseDouble(FieldSchema field, string input)
    {
        var text = NormalizeNumber(input);
        return double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, Culture, out var number) && double.IsFinite(number) ? number : throw Mismatch(field);
    }

    private static decimal ParseDecimal(FieldSchema field, string input)
    {
        var text = NormalizeNumber(input);
        var percent = text.EndsWith('%');
        if (percent)
        {
            text = text[..^1].TrimEnd();
        }

        if (!decimal.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, Culture, out var number))
        {
            throw Mismatch(field);
        }

        return percent ? number / 100 : number;
    }

    /// <summary>Takes the currency off and reads "12.5" (no comma, not three digits after the point) as 12,5.</summary>
    private static string NormalizeNumber(string input)
    {
        var text = input.Replace("€", string.Empty, StringComparison.Ordinal).Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(" ", string.Empty, StringComparison.Ordinal).Trim();
        if (!text.Contains(',', StringComparison.Ordinal))
        {
            var point = text.LastIndexOf('.');
            if (point >= 0 && text.IndexOf('.') == point && text.Length - point - 1 != 3)
            {
                text = text.Replace('.', ',');
            }
        }

        return text;
    }

    private static int DigitsBeforePoint(decimal number)
    {
        var whole = Math.Truncate(Math.Abs(number));
        return whole == 0 ? 0 : whole.ToString(CultureInfo.InvariantCulture).Length;
    }

    private static DateTime ParseDate(FieldSchema field, string input)
    {
        if (string.Equals(input, "heute", StringComparison.OrdinalIgnoreCase))
        {
            return DateTime.Today;
        }

        if (DateTime.TryParseExact(input, DateInputFormats, Culture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault, out var date))
        {
            // a time alone sits on day zero like in Access; "5.12." is in this year
            if (date.Year == 1 && date.Month == 1 && date.Day == 1)
            {
                return DayZero + date.TimeOfDay;
            }

            return date;
        }

        if (DateTime.TryParse(input, Culture, DateTimeStyles.AllowWhiteSpaces, out date))
        {
            return date;
        }

        throw Mismatch(field);
    }

    private static bool ParseYesNo(FieldSchema field, string input) => input.ToLowerInvariant() switch
    {
        "ja" or "wahr" or "ein" or "yes" or "true" or "on" or "-1" or "1" or "x" => true,
        "nein" or "falsch" or "aus" or "no" or "false" or "off" or "0" => false,
        _ => throw Mismatch(field),
    };
}
