using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThixContacts.Web.Hosting;

namespace ThixContacts.Web.Tests;

/// <summary>
/// A host of ThixContacts.Web in memory, as small as a host can be: Razor Pages with this assembly's test layout, a sign-in by the header
/// <see cref="FakeContactsHost.UserHeader"/>, <see cref="FakeContactsHost"/> as the seam, the device routes on an unguarded group (the host's guard is
/// the host's test), the page routes behind the sign-in. Antiforgery is left out (a page test is not about it).
/// </summary>
internal sealed class ContactsTestServer : IAsyncDisposable
{
    private ContactsTestServer(WebApplication app, FakeContactsHost host, string data)
    {
        App = app;
        Host = host;
        DataDirectory = data;
    }

    public WebApplication App { get; }

    public FakeContactsHost Host { get; }

    public string DataDirectory { get; }

    public static async Task<ContactsTestServer> StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ApplicationName = typeof(ContactsTestServer).Assembly.GetName().Name });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var host = new FakeContactsHost();
        var data = Directory.CreateTempSubdirectory("thixcontacts-web-").FullName;
        builder.Services.AddSingleton(host);
        builder.Services.AddScoped<IContactsHost>(provider => provider.GetRequiredService<FakeContactsHost>());
        builder.Services.AddContactsWeb(_ => data);
        builder.Services.AddAuthentication(HeaderSignIn.SchemeName).AddScheme<AuthenticationSchemeOptions, HeaderSignIn>(HeaderSignIn.SchemeName, null);
        builder.Services.AddAuthorization();
        builder.Services.AddRazorPages(options => options.Conventions.ConfigureFilter(new IgnoreAntiforgeryTokenAttribute()))
            .AddApplicationPart(typeof(ContactsWeb).Assembly)
            .AddApplicationPart(typeof(ContactsTestServer).Assembly);

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapRazorPages();
        ContactsWeb.MapDeviceRoutes(app.MapGroup(string.Empty));
        ContactsWeb.MapPageRoutes(app);
        await app.StartAsync();
        return new ContactsTestServer(app, host, data);
    }

    /// <summary>A client of the account <paramref name="account"/> (null: not signed in); redirects are not followed.</summary>
    public HttpClient Client(long? account = 1)
    {
        var client = App.GetTestServer().CreateClient();
        if (account is { } id)
        {
            client.DefaultRequestHeaders.Add(FakeContactsHost.UserHeader, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return client;
    }

    public async ValueTask DisposeAsync() => await App.DisposeAsync();

    /// <summary>Signed in when the request names an account.</summary>
    private sealed class HeaderSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestHeader";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(FakeContactsHost.UserHeader, out var account))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, account.ToString())], SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }
}
