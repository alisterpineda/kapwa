using Kapwa.Api.Setup;
using Kapwa.Core;

using Microsoft.EntityFrameworkCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

string? connectionString = builder.Configuration["ConnectionStrings:Kapwa"];
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("Missing configuration value 'ConnectionStrings:Kapwa'.");
}

builder.Services.AddKapwaCore(connectionString);

WebApplication app = builder.Build();

await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
{
    KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
    await db.Database.MigrateAsync();
}

app.MapGet("/healthz", async (KapwaDbContext db, CancellationToken cancellationToken) =>
    await db.Database.CanConnectAsync(cancellationToken)
        ? Results.Json(new { status = "ok" })
        : Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable));

app.MapSetup();

app.Run();

public partial class Program { }