using Kapwa.Api.Auth;
using Kapwa.Api.Mcp;
using Kapwa.Api.Setup;
using Kapwa.Core;

using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

using ModelContextProtocol.AspNetCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

string? connectionString = builder.Configuration["ConnectionStrings:Kapwa"];
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("Missing configuration value 'ConnectionStrings:Kapwa'.");
}

string? mediaPath = builder.Configuration["Media:Path"];
if (string.IsNullOrWhiteSpace(mediaPath))
{
    throw new InvalidOperationException("Missing configuration value 'Media:Path'.");
}

builder.Services.AddKapwaCore(connectionString, mediaPath);

builder.Services
    .AddAuthentication(TokenAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, TokenAuthenticationHandler>(TokenAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization();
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

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", async (KapwaDbContext db, CancellationToken cancellationToken) =>
    await db.Database.CanConnectAsync(cancellationToken)
        ? Results.Json(new { status = "ok" })
        : Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable));

app.MapSetup();

app.MapMcp("/mcp").RequireAuthorization(p => p
    .AddAuthenticationSchemes(TokenAuthenticationHandler.SchemeName)
    .RequireAuthenticatedUser());

app.Run();

public partial class Program { }