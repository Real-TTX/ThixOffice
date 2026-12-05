using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using ThixData.Core.Store;

namespace ThixData.Core.Sql;

/// <summary>
/// What ThixData adds to SQLite on a working copy: the collation THIX (German, case-insensitive – the datasheet's order), the helpers of the
/// datasheet's filters (thix_contains/starts/ends), and for an Access database Access's functions as <c>access_&lt;name&gt;</c> (the translator of
/// <see cref="AccessSql"/> calls them), Access's LIKE (* ? # [ ]) and the aggregates First, Last, StDev, StDevP, Var, VarP.
/// Dates of an Access database are stored as Access stores them: days since 30.12.1899 (a REAL), so date arithmetic works like in Access.
/// </summary>
public static class DataFunctions
{
    private static readonly CompareInfo German = CultureInfo.GetCultureInfo("de-DE").CompareInfo;
    private static readonly ConcurrentDictionary<string, Regex> LikePatterns = new(StringComparer.Ordinal);

    /// <summary>The comparison of the collation THIX.</summary>
    public static int Compare(string? a, string? b) => German.Compare(a, b, CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth);

    public static void Register(SqliteConnection connection, bool access)
    {
        connection.CreateCollation("THIX", Compare);
        connection.CreateFunction("thix_contains", (string? text, string? part) => text is null || part is null ? (long?)null
            : German.IndexOf(text, part, CompareOptions.IgnoreCase) >= 0 ? 1L : 0L, isDeterministic: true);
        connection.CreateFunction("thix_starts", (string? text, string? part) => text is null || part is null ? (long?)null
            : German.IsPrefix(text, part, CompareOptions.IgnoreCase) ? 1L : 0L, isDeterministic: true);
        connection.CreateFunction("thix_ends", (string? text, string? part) => text is null || part is null ? (long?)null
            : German.IsSuffix(text, part, CompareOptions.IgnoreCase) ? 1L : 0L, isDeterministic: true);
        if (!access)
        {
            return;
        }

        connection.CreateFunction("like", (string? pattern, object? value) => Like(value, pattern), isDeterministic: true);
        foreach (var (name, function) in AccessFunctions.All)
        {
            connection.CreateFunction("access_" + name, function, isDeterministic: !AccessFunctions.Volatile.Contains(name));
        }

        connection.CreateAggregate("access_first", (object?)null, (object? state, object? value) => state ?? value ?? Missing, state => state is MissingValue ? null : state);
        connection.CreateAggregate("access_last", (object?)null, (object? state, object? value) => value ?? state, state => state);
        RegisterDeviation(connection, "access_stdev", sample: true, root: true);
        RegisterDeviation(connection, "access_stdevp", sample: false, root: true);
        RegisterDeviation(connection, "access_var", sample: true, root: false);
        RegisterDeviation(connection, "access_varp", sample: false, root: false);
    }

    private sealed class MissingValue;

    private static readonly MissingValue Missing = new();

    private static void RegisterDeviation(SqliteConnection connection, string name, bool sample, bool root)
    {
        connection.CreateAggregate(name, (Count: 0L, Mean: 0.0, M2: 0.0), ((long Count, double Mean, double M2) state, object? value) =>
        {
            if (AccessFunctions.ToDouble(value) is not { } x)
            {
                return state;
            }

            var count = state.Count + 1;
            var delta = x - state.Mean;
            var mean = state.Mean + delta / count;
            return (count, mean, state.M2 + delta * (x - mean));
        }, state =>
        {
            var divisor = sample ? state.Count - 1 : state.Count;
            if (divisor <= 0)
            {
                return (double?)null;
            }

            var variance = state.M2 / divisor;
            return root ? Math.Sqrt(variance) : variance;
        });
    }

    /// <summary>Access's LIKE: * any text, ? one character, # one digit, [abc] / [a-z] / [!abc] one of / none of; without case.</summary>
    public static long? Like(object? value, string? pattern)
    {
        if (value is null || pattern is null)
        {
            return null;
        }

        var text = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        var regex = LikePatterns.GetOrAdd(pattern, p => new Regex(LikeToRegex(p), RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant));
        return regex.IsMatch(text) ? 1L : 0L;
    }

    private static string LikeToRegex(string pattern)
    {
        var result = new StringBuilder("^");
        for (var index = 0; index < pattern.Length; index++)
        {
            var ch = pattern[index];
            switch (ch)
            {
                case '*':
                    result.Append(".*");
                    break;
                case '?':
                    result.Append('.');
                    break;
                case '#':
                    result.Append("[0-9]");
                    break;
                case '[':
                    var end = pattern.IndexOf(']', index + 1);
                    if (end < 0)
                    {
                        result.Append(@"\[");
                        break;
                    }

                    var set = pattern[(index + 1)..end];
                    index = end;
                    if (set.Length == 1 && set is "*" or "?" or "#" or "[")
                    {
                        result.Append(Regex.Escape(set));
                        break;
                    }

                    result.Append('[');
                    if (set.StartsWith('!'))
                    {
                        result.Append('^');
                        set = set[1..];
                    }

                    foreach (var member in set)
                    {
                        result.Append(member is '\\' or ']' or '^' ? "\\" + member : member.ToString());
                    }

                    result.Append(']');
                    break;
                default:
                    result.Append(Regex.Escape(ch.ToString()));
                    break;
            }
        }

        return result.Append('$').ToString();
    }

    /// <summary>A date as an Access database stores it in the working copy (days since 30.12.1899).</summary>
    public static double ToSerial(DateTime date) => date.ToOADate();

    /// <summary>A stored Access date (a number) or a date text as a <see cref="DateTime"/>, or null.</summary>
    public static DateTime? ToDate(object? value) => value switch
    {
        null or DBNull => null,
        double serial when serial is > -657435 and < 2958466 => DateTime.FromOADate(serial),
        long whole when whole is > -657435 and < 2958466 => DateTime.FromOADate(whole),
        DateTime date => date,
        string text when FieldValues.TryParseStorageDate(text, out var date) => date,
        string text when DateTime.TryParse(text, FieldValues.Culture, DateTimeStyles.AllowWhiteSpaces, out var date) => date,
        _ => null,
    };
}
