namespace ThixContacts.Web.Business;

/// <summary>The answer of a change in the business layer: what came out of it, or what is wrong (already worded for the person, in German).</summary>
internal sealed record Outcome<T>(T? Value, string? Error, string? Field = null, bool NotFound = false)
{
    public bool Ok => Error is null && !NotFound;

    public static Outcome<T> Success(T value) => new(value, null);

    public static Outcome<T> Fail(string error, string? field = null) => new(default, error, field);

    /// <summary>The record does not exist or the actor may not see it: both answer the same (404), so nothing can be probed.</summary>
    public static Outcome<T> Missing() => new(default, null, null, true);
}

/// <summary>An outcome without a value.</summary>
internal sealed record Outcome(string? Error, string? Field = null, bool NotFound = false)
{
    public bool Ok => Error is null && !NotFound;

    public static Outcome Success() => new((string?)null);

    public static Outcome Fail(string error, string? field = null) => new(error, field);

    public static Outcome Missing() => new(null, null, true);
}

/// <summary>Raised when the actor may not read or change the contacts, or the app is switched off (the pages answer 404, the routes 404 or 403).</summary>
internal sealed class NotAllowedException(string message) : Exception(message);
