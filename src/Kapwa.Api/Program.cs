using System.Security.Claims;

using Kapwa.Api;
using Kapwa.Api.Auth;
using Kapwa.Api.Health;
using Kapwa.Api.Live;
using Kapwa.Api.Mcp;
using Kapwa.Api.Rest;
using Kapwa.Api.Security;
using Kapwa.Core;
using Kapwa.Core.Lives;
using Kapwa.Core.Media;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Server;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

string connectionString = RequiredSetting("ConnectionStrings:Kapwa");
string storagePath = RequiredSetting(StorageFolders.PathSetting);
StorageFolders storageFolders = StorageFolders.Resolve(
    storagePath,
    builder.Configuration[StorageFolders.MediaPathSetting],
    builder.Configuration[StorageFolders.CachePathSetting]);

long? maxHoldingFileBytes = builder.Configuration.GetValue<long?>("Media:MaxHoldingFileBytes");

builder.Services.AddKapwaCore(
    connectionString, storageFolders, maxHoldingFileBytes ?? MediaLimits.DefaultMaxHoldingFileBytes);

// The keys that sign session cookies live in the database, so a replaced container or a second copy keeps every session.
// A fixed application name stops the cookies depending on the app's folder path.
builder.Services.AddDataProtection().SetApplicationName("Kapwa").PersistKeysToDbContext<KapwaDbContext>();

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

// An empty set of allowed characters turns the user-name character check off: User.IsValidUserName handles validation.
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

    // A shared password's session has no user, so it is checked and renewed by rules of its own.
    Func<CookieValidatePrincipalContext, Task> validateAccount = o.Events.OnValidatePrincipal;
    o.Events.OnValidatePrincipal = context => SharedPasswordSession.ValidateAsync(context, validateAccount);
    o.Events.OnCheckSlidingExpiration = SharedPasswordSession.CheckSlidingExpiration;

    // The web app signs in through /api/auth/login, so a refusal is a 401 and never a redirect to a login page.
    o.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    o.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
}));

// MCP OAuth is optional as a pair: with neither setting the API runs without /mcp or protected-resource metadata.
string[] mcpAuthKeys = ["McpAuth:Authority", "McpAuth:Audience"];
bool mcpAuthEnabled = mcpAuthKeys.Any(k => !string.IsNullOrWhiteSpace(builder.Configuration[k]));
if (mcpAuthEnabled)
{
    string mcpAuthority = RequiredSetting(mcpAuthKeys[0]);
    string mcpAudience = RequiredSetting(mcpAuthKeys[1]);
    if (Actor.IsReservedClientId(mcpAudience))
    {
        throw new InvalidOperationException(
            $"Configuration value '{mcpAuthKeys[1]}' cannot be '{mcpAudience}' because it is reserved.");
    }

    authentication
        .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            o.Authority = mcpAuthority;
            o.Audience = mcpAudience;
            o.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
            o.MapInboundClaims = false;
            o.ForwardChallenge = McpAuthenticationDefaults.AuthenticationScheme;
            o.Events = new JwtBearerEvents
            {
                OnTokenValidated = McpTokenValidation.OnTokenValidatedAsync,
            };
        })
        .AddMcp(o => o.ResourceMetadata = new ProtectedResourceMetadata
        {
            AuthorizationServers = [mcpAuthority],
            BearerMethodsSupported = ["header"],
        });
}

builder.Services.Configure<GroupOptions>(builder.Configuration.GetSection(GroupOptions.Section));
string groupsClaim = builder.Configuration.GetSection(GroupOptions.Section).Get<GroupOptions>()?.GroupsClaim
    ?? new GroupOptions().GroupsClaim;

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

        // A provider that sends the groups only from userinfo still gets them onto the external principal.
        o.ClaimActions.MapJsonKey(groupsClaim, groupsClaim);
    });
}

builder.Services.AddScoped<ExternalLoginService>();
builder.Services.AddScoped<UserRoleService>();
builder.Services.AddScoped<SharedPasswordService>();
builder.Services.AddSingleton<WrongPasswordLimit>();
builder.Services.AddScoped<IClaimsTransformation, RoleClaimsTransformation>();
builder.Services.AddScoped<IAuthorizationHandler, TreeReadHandler>();
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy(AuthEndpoints.WebSessionPolicy, p => p
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireAuthenticatedUser());

    // A session of a user, for what is kept on the server for them: a shared password's session has no user.
    o.AddPolicy(AuthEndpoints.AccountSessionPolicy, p => p
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireAuthenticatedUser()
        .RequireClaim(ClaimTypes.NameIdentifier));

    // No RequireAuthenticatedUser: the handler lets a caller with no session through while public access is on.
    o.AddPolicy(KapwaPolicies.TreeRead, p => p
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .AddRequirements(new TreeReadRequirement()));
    o.AddPolicy(KapwaPolicies.TreeReadAll, p => p
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireRole(KapwaPolicies.FullReaderRoles.Split(',')));
    o.AddPolicy(KapwaPolicies.TreeWrite, p => p
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireRole(KapwaPolicies.WriterRoles.Split(',')));
    o.AddPolicy(KapwaPolicies.AdminOnly, p => p
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireRole(nameof(UserRole.Admin)));

    // An endpoint mapped without authorization metadata needs a session; open routes say AllowAnonymous.
    o.FallbackPolicy = new AuthorizationPolicyBuilder()
        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
        .RequireAuthenticatedUser()
        .Build();
});

// Only the upload addresses that create_citation_image_upload and create_source_file_upload hand out answer another site's
// script: the token in the address is the whole credential, and no cookie is ever read there.
builder.Services.AddCors(o => o.AddPolicy(MediaEndpoints.UploadCorsPolicy, p => p.AllowAnyOrigin().WithMethods(HttpMethods.Post).AllowAnyHeader()));
builder.Services.AddSingleton<MediaUploadTickets>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddAntiforgery(o => o.HeaderName = "X-XSRF-TOKEN");
builder.Services.AddKapwaRateLimits(builder.Configuration);
builder.Services.AddTrustedProxies(builder.Configuration);
builder.Services.AddWebAppCompression();
builder.Services.AddSignalR();
builder.Services.AddHostedService<IssueWorker>();
builder.Services
    .AddMcpServer(o => o.ServerInstructions = McpInstructions.Text)
    .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)
    .WithTools<KapwaTools>()
    .AddAuthorizationFilters()
    .WithRequestFilters(filters => filters.AddCallToolFilter(KapwaTools.CheckArguments));

WebApplication app = builder.Build();

ToolSchemas.Correct(app.Services.GetServices<McpServerTool>());

app.Logger.LogInformation("Kapwa {Version} is starting.", BuildVersion.Current);

storageFolders.Prepare(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Kapwa.Storage"));

await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
{
    KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
    await NewerDatabase.RefuseAsync(db);
    bool migrating = (await db.Database.GetPendingMigrationsAsync()).Any();
    await db.Database.MigrateAsync();
    if (migrating)
    {
        // A migration's search text is filled in SQL, which only comes close to how Kapwa writes it.
        int corrected = await SearchTextRefresh.RunAsync(db, CancellationToken.None);
        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Kapwa.Migrations")
            .LogInformation("Corrected {Count} search texts after migrating.", corrected);
    }

    await PersonLifeRefresh.RunAsync(db, CancellationToken.None);
}

// Everything after this, the HSTS check, the cookie's Secure flag and the rate limits, sees the client's own
// scheme and address when a proxy Kapwa trusts forwarded them.
app.UseTrustedProxies();

// Kapwa sends these itself, so an instance is protected whatever proxy sits in front of it.
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseFrameProtection();
app.UseNoIndex();
app.UseWebAppFiles();
app.UseAuthentication();

// The limits run before authorization, so a request that authorization refuses still counts against its
// user or address. A request carrying an MCP token is checked here first, so it counts against its user.
app.UseKapwaRateLimits(mcpAuthEnabled);
app.UseCors();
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

app.MapAuth();
app.MapAccess();
app.MapSystem();
app.MapUsers();
app.MapSharedPasswords();
app.MapPersons();
app.MapPreferences();
app.MapHome();
app.MapFacts();
app.MapRelationships();
app.MapAssociations();
app.MapPossibleMatches();
app.MapCitations();
app.MapLanguages();
app.MapPlaces();
app.MapRepositories();
app.MapMemos();
app.MapIssues();
app.MapChanges();
app.MapSearch();
app.MapMedia();
app.MapRobotsTxt();
app.MapLiveHub();

if (mcpAuthEnabled)
{
    app.MapMcp("/mcp").RequireAuthorization(p => p
        .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
        .RequireAuthenticatedUser());
}
else
{
    app.Map("/mcp", () => Results.NotFound()).AllowAnonymous().ExcludeFromDescription();
    app.Map("/.well-known/oauth-protected-resource/{**rest}", () => Results.NotFound()).AllowAnonymous().ExcludeFromDescription();
}

// A miss under /api is a client error, not a page of the app. POST is left out here: a catch-all
// for every method would answer body-less POSTs meant for endpoints such as /api/auth/logout. PUT and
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

app.MapWebAppPages();

app.Run();

string RequiredSetting(string key)
{
    string? value = builder.Configuration[key];
    return string.IsNullOrWhiteSpace(value)
        ? throw new InvalidOperationException($"Missing configuration value '{key}'.")
        : value;
}

public partial class Program { }