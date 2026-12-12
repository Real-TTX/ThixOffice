// The page kit of ThixContacts.Web (PageKit): MatUi's markup, as MatCloud's pages draw it (taken over from MatCloud.Core with the module, unchanged output).
// Until MatUi ships these Razor helpers as a package of its own (an open decision, see README.md); then this folder goes.
using System.Globalization;

namespace ThixContacts.Web.PageKit;

/// <summary>
/// Dates as the pages show them: in the time zone of the server (<c>TZ</c>, Europe/Berlin in the image), in German.
/// The database keeps UTC.
/// </summary>
public static class Dates
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static TimeZoneInfo Zone { get; } = TimeZoneInfo.Local;

    public static DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);


    /// <summary>A full stamp: "14.11.2026, 13:47".</summary>
    public static string Stamp(DateTime? utc) => utc is null ? "–" : Local(utc.Value).ToString("dd.MM.yyyy, HH:mm", Invariant);

}
