using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ThixContacts.Web.Business;
using ThixContacts.Web.Hosting;

namespace ThixContacts.Web.Api;

/// <summary>
/// The routes of the contacts. For the devices (on the group the host guards – the one group its grant reaches besides the host's sync: ThixContacts,
/// ThixMail, and ThixCalendar for the GET): the pictures of contacts, <c>POST /api/v1/contacts/photos</c> and <c>GET /api/v1/contacts/photos/{id}</c>
/// (the contacts themselves travel in the sync). For the pages (the cookie of the browser, 401 without a session): the long poll of the live list, the
/// suggestions of the field that picks contacts, and the pictures. The answers of the device routes are the contract's (<see cref="ApiError"/> with
/// <see cref="CloudContract.Json"/>), as every device route of the host answers.
/// </summary>
internal static class ContactsEndpoints
{
    public static void MapDevices(RouteGroupBuilder group)
    {
        // what the business layer refuses (a reading guest uploads, the app went off meanwhile) is the contract's 403 with the message
        var api = group.MapGroup(string.Empty).AddEndpointFilter(RefusedAsync);
        api.MapPost(ContactsContract.Photos, async (HttpContext http, IContactsHost host, ContactPhotoStore store) =>
        {
            var bytes = await ReadBodyAsync(http.Request, ContactsContract.MaxPhotoBytes, http.RequestAborted);
            if (bytes is null)
            {
                return Error(StatusCodes.Status413PayloadTooLarge, $"Ein Bild hat höchstens {ContactsContract.MaxPhotoBytes / 1024 / 1024} MB.", "photo");
            }

            return Answer(await ContactPhotos.UploadAsync(host, host.DeviceActor(http), store, bytes, http.RequestAborted));
        });
        api.MapGet(ContactsContract.Photos + "/{id}", async (HttpContext http, IContactsHost host, ContactPhotoStore store, string id) =>
        {
            var photo = await ContactPhotos.ReadAsync(host, host.DeviceActor(http), store, id, http.RequestAborted);
            return photo.Ok
                ? Picture(http, photo.Value.Bytes, photo.Value.Type)
                : Error(StatusCodes.Status404NotFound, "Nicht gefunden.");
        });
    }

    public static void MapPages(IEndpointRouteBuilder app)
    {
        var live = app.MapGroup("/live/contacts").RequireAuthorization();
        live.MapGet("/revision", async (HttpContext http, IContactsHost host, long? since, int? timeout) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            try
            {
                var latest = await ContactBook.WaitAsync(host, host.BrowserActor(http), since ?? 0, WaitTime(timeout), http.RequestAborted);
                return Results.Json(new { latest });
            }
            catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
            {
                return Results.Empty;
            }
            catch (NotAllowedException)
            {
                return Results.NotFound();
            }
        });
        // the field that picks contacts (MatUi FORM-25: a list too long for the page): ?q=&page= → { items: [{ value, name, description }], more, total }
        live.MapGet("/suggest", async (HttpContext http, IContactsHost host, string? q, int? page) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            try
            {
                const int size = 30;
                var number = Math.Max(1, page ?? 1);
                var found = await ContactBook.ListAsync(host, host.BrowserActor(http), new ContactQuery(q, Offset: (number - 1) * size, Limit: size), http.RequestAborted);
                var items = found.Items.Select(c => new { value = c.Key, name = c.Name, description = c.Data.Emails.FirstOrDefault()?.Value ?? c.Data.Company });
                return Results.Json(new { items, more = number * size < found.Matching, total = found.Matching });
            }
            catch (NotAllowedException)
            {
                return Results.NotFound();
            }
        });
        live.MapGet("/photo/{id}", async (HttpContext http, IContactsHost host, ContactPhotoStore store, string id) =>
        {
            try
            {
                var photo = await ContactPhotos.ReadAsync(host, host.BrowserActor(http), store, id, http.RequestAborted);
                return photo.Ok ? Picture(http, photo.Value.Bytes, photo.Value.Type) : Results.NotFound();
            }
            catch (NotAllowedException)
            {
                return Results.NotFound();
            }
        });
    }

    /// <summary>A picture: its id is its content, so it may be kept by the browser for long.</summary>
    private static IResult Picture(HttpContext http, byte[] bytes, string type)
    {
        http.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Bytes(bytes, type);
    }

    // ---- the contract's answers ----

    private static async ValueTask<object?> RefusedAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (NotAllowedException exception)
        {
            return Error(StatusCodes.Status403Forbidden, exception.Message);
        }
    }

    private static IResult Error(int status, string message, string? field = null) => Results.Json(new ApiError(message, field), CloudContract.Json, statusCode: status);

    /// <summary>The answer of an outcome: the value, 404, or 400 with the message at its field.</summary>
    private static IResult Answer<T>(Outcome<T> outcome)
    {
        if (outcome.NotFound)
        {
            return Error(StatusCodes.Status404NotFound, "Nicht gefunden.");
        }

        return outcome.Ok ? Results.Json(outcome.Value, CloudContract.Json) : Error(StatusCodes.Status400BadRequest, outcome.Error!, outcome.Field);
    }

    /// <summary>The wait of a long poll: the asked one, between 1 and <see cref="CloudContract.MaxWaitSeconds"/> seconds (25 without one).</summary>
    private static TimeSpan WaitTime(int? timeout) => TimeSpan.FromSeconds(Math.Clamp(timeout ?? 25, 1, CloudContract.MaxWaitSeconds));

    /// <summary>The body, or null when it is larger than <paramref name="limit"/>.</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, long limit, CancellationToken ct)
    {
        if (request.ContentLength > limit)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
