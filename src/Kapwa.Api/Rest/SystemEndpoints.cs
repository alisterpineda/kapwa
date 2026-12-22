using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

namespace Kapwa.Api.Rest;

public static class SystemEndpoints
{
    public static IEndpointRouteBuilder MapSystem(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/site", GetSiteAsync).AllowAnonymous();
        // An endpoint and not a file in the web app's public folder: the manifest carries the site name.
        app.MapGet("/manifest.webmanifest", GetManifestAsync).AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/api/admin/system", GetAdminAsync).RequireAdmin();
        app.MapPut("/api/admin/system", SetAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        return app;
    }

    public sealed record SiteDetails(string SiteName);

    // The site name to set, or null to unset it so the default shows.
    public sealed record SystemDetails(string? SiteName);

    // The site name as set, or null while it is unset, with the name that shows then and the longest name taken.
    public sealed record AdminSystemDetails(string? SiteName, string DefaultSiteName, int SiteNameMax);

    // What the web app shows of the instance before anyone signs in: the name set, or the default.
    private static async Task<IResult> GetSiteAsync(InstanceSettings settings, CancellationToken ct) =>
        Results.Ok(new SiteDetails((await settings.GetAsync<SystemSettings>(ct)).ShownSiteName));

    // What a browser reads to install the web app. Not cached without asking again, so a new site name is picked up.
    private static async Task<IResult> GetManifestAsync(HttpResponse response, InstanceSettings settings, CancellationToken ct)
    {
        SystemSettings system = await settings.GetAsync<SystemSettings>(ct);
        response.Headers.CacheControl = "no-cache";
        return Results.Json(
            new
            {
                id = "/",
                name = system.ShownSiteName,
                start_url = "/",
                scope = "/",
                display = "standalone",
                background_color = "#ffffff",
                theme_color = "#ffffff",
                icons = new[]
                {
                    new { src = "/icon-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
                    new { src = "/icon-512.png", sizes = "512x512", type = "image/png", purpose = "any" },
                    new { src = "/icon-maskable-512.png", sizes = "512x512", type = "image/png", purpose = "maskable" },
                },
            },
            contentType: "application/manifest+json");
    }

    private static async Task<IResult> GetAdminAsync(InstanceSettings settings, CancellationToken ct) =>
        Results.Ok(new AdminSystemDetails(
            (await settings.GetAsync<SystemSettings>(ct)).SiteName,
            SystemSettings.DefaultSiteName,
            SystemSettings.SiteNameMax));

    private static async Task<IResult> SetAsync(ClaimsPrincipal user, InstanceSettings settings, SystemDetails details, CancellationToken ct)
    {
        string? siteName = SystemSettings.CheckSiteName(details.SiteName);
        await settings.UpdateAsync<SystemSettings>(ActorClaims.ToWebActor(user), system => system.SiteName = siteName, ct);
        return Results.NoContent();
    }
}
