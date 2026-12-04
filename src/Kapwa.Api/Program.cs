using Kapwa.Api.Auth;
using Kapwa.Api.Health;
using Kapwa.Api.Mcp;
using Kapwa.Api.Rest;
using Kapwa.Api.Setup;
using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

using ModelContextProtocol.AspNetCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

string connectionString = RequiredSetting("ConnectionStrings:Kapwa");
string mediaPath = RequiredSetting("Media:Path");

builder.Services.AddKapwaCore(connectionString, mediaPath);

// The keys that sign session cookies live in the database, so a replaced container or a second copy keeps every session.
// A fixed application name stops the cookies depending on the app's folder path.
builder.Services.AddDataProtection().SetApplicationName("Kapwa").PersistKeysToDbContext<KapwaDbContext>();

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

// An empty set of allowed characters turns the user-name character check off: /api/setup accepts any printable name.
builder.Services
    .AddIdentityCore<User>(o => o.User.AllowedUserNameCharacters = "")
    .AddEntityFrameworkStores<KapwaDbContext>()
    .AddSignInManager();
AuthenticationBuilder authentication = builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme);
authentication.AddIdentityCookies(cookies => cookies.ApplicationCookie!.Configure(o =>
{
    o.Cookie.Name = ".Kapwa.Session";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    o.SlidingExpiration = true;
    o.ExpireTimeSpan = TimeSpan.FromDays(14);
}));
authentication.AddScheme<AuthenticationSchemeOptions, TokenAuthenticationHandler>(TokenAuthenticationHandler.SchemeName, null);

// The identity provider is optional as a set: with none of its settings the API runs without web sign-in.
string[] oidcKeys = ["Oidc:Authority", "Oidc:ClientId", "Oidc:ClientSecret"];
if (oidcKeys.Any(k => !string.IsNullOrWhiteSpace(builder.Configuration[k])))
{
    string authority = RequiredSetting(oidcKeys[0]);
    string clientId = RequiredSetting(oidcKeys[1]);
    string clientSecret = RequiredSetting(oidcKeys[2]);
    authentication.AddOpenIdConnect(AuthEndpoints.OidcScheme, o =>
    {
        o.Authority = authority;
        o.ClientId = clientId;
        o.ClientSecret = clientSecret;
        o.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        o.ResponseType = "code";
        o.SaveTokens = false;
        o.MapInboundClaims = false;
        o.GetClaimsFromUserInfoEndpoint = true;
        o.Scope.Clear();
        o.Scope.Add("openid");
        o.Scope.Add("profile");
        o.CallbackPath = "/signin-oidc";
        o.SignInScheme = IdentityConstants.ExternalScheme;
    });
}

builder.Services.AddScoped<ExternalLoginService>();
builder.Services.AddAuthorization(o => o.AddPolicy(AuthEndpoints.WebSessionPolicy, p => p
    .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
    .RequireAuthenticatedUser()));
builder.Services.AddAntiforgery(o => o.HeaderName = "X-XSRF-TOKEN");
builder.Services
    .AddMcpServer()
    .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)
    .WithTools<KapwaTools>()
    .AddAuthorizationFilters();

WebApplication app = builder.Build();

await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
{
    KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
    await db.Database.MigrateAsync();
}

app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.Use(async (context, next) =>
{
    if (context.GetEndpoint()?.Metadata.GetMetadata<WebWriteMetadata>() is not null)
    {
        try
        {
            await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { code = "antiforgery_failed", message = "The page is out of date. Reload it and try again." });
            return;
        }
    }

    await next();
});

app.MapDefaultEndpoints();

app.MapSetup();
app.MapAuth();
app.MapPersons();
app.MapConclusions();
app.MapCitations();
app.MapPlaces();
app.MapRepositories();
app.MapSearch();
app.MapMedia();

app.MapMcp("/mcp").RequireAuthorization(p => p
    .AddAuthenticationSchemes(TokenAuthenticationHandler.SchemeName)
    .RequireAuthenticatedUser());

// A miss under /api is a client error, not a page of the app. POST is left out here: a catch-all
// for every method would answer body-less POSTs meant for endpoints such as /api/setup. PUT and
// DELETE are included so a route that has been removed answers 404 and not 405.
app.MapMethods("/api/{**rest}", [HttpMethods.Get, HttpMethods.Head, HttpMethods.Put, HttpMethods.Delete], () => RestResults.NotFound("not_found", "No such endpoint."))
    .AllowAnonymous()
    .ExcludeFromDescription();

// A POST carrying JSON to a path with no endpoint is a miss too. The route accepts JSON alone, so a
// POST without it that is meant for a real endpoint is still answered by that endpoint's own refusal.
app.MapPost("/api/{**rest}", () => RestResults.NotFound("not_found", "No such endpoint."))
    .Accepts<object>("application/json")
    .AllowAnonymous()
    .ExcludeFromDescription();

app.MapFallbackToFile("index.html", new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache",
}).AllowAnonymous();

app.Run();

string RequiredSetting(string key)
{
    string? value = builder.Configuration[key];
    return string.IsNullOrWhiteSpace(value)
        ? throw new InvalidOperationException($"Missing configuration value '{key}'.")
        : value;
}

public partial class Program { }