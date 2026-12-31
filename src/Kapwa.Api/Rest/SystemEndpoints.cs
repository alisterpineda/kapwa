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
        app.MapPut("/api/admin/system/maps", SetMapsAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        return app;
    }

    public sealed record SiteDetails(string SiteName, MapsView Maps);

    // Whether pages show maps and the styles to draw them with, the dark one being the light one while none is set. Both
    // are null while maps are off.
    public sealed record MapsView(bool Enabled, string? LightStyleUrl, string? DarkStyleUrl);

    // The site name to set, or null to unset it so the default shows.
    public sealed record SystemDetails(string? SiteName);

    // How maps are drawn, to set. A null or blank style URL unsets it.
    public sealed record MapSettingsDetails(bool Enabled, string? LightStyleUrl, string? DarkStyleUrl);

    // How maps are drawn as set, also while they are off, with the defaults to go back to, the OpenFreeMap styles to offer
    // and the longest URL taken.
    public sealed record AdminMapsDetails(
        bool Enabled,
        string? LightStyleUrl,
        string? DarkStyleUrl,
        MapSettingsDetails Defaults,
        string OpenFreeMapLightStyleUrl,
        string OpenFreeMapDarkStyleUrl,
        int StyleUrlMax);

    // The site name as set, or null while it is unset, with the name that shows then and the longest name taken.
    public sealed record AdminSystemDetails(string? SiteName, string DefaultSiteName, int SiteNameMax, AdminMapsDetails Maps);

    // What the web app shows of the instance before anyone signs in: the name set, or the default, and how maps are drawn.
    private static async Task<IResult> GetSiteAsync(InstanceSettings settings, CancellationToken ct)
    {
        SystemSettings system = await settings.GetAsync<SystemSettings>(ct);
        return Results.Ok(new SiteDetails(system.ShownSiteName, ShownMaps(system)));
    }

    private static MapsView ShownMaps(SystemSettings system) =>
        system.MapsEnabled
            ? new(true, system.MapLightStyleUrl, system.MapDarkStyleUrl ?? system.MapLightStyleUrl)
            : new(false, null, null);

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

    private static async Task<IResult> GetAdminAsync(InstanceSettings settings, CancellationToken ct)
    {
        SystemSettings system = await settings.GetAsync<SystemSettings>(ct);
        SystemSettings defaults = new();
        return Results.Ok(new AdminSystemDetails(
            system.SiteName,
            SystemSettings.DefaultSiteName,
            SystemSettings.SiteNameMax,
            new AdminMapsDetails(
                system.MapsEnabled,
                system.MapLightStyleUrl,
                system.MapDarkStyleUrl,
                new MapSettingsDetails(defaults.MapsEnabled, defaults.MapLightStyleUrl, defaults.MapDarkStyleUrl),
                SystemSettings.OpenFreeMapLightStyleUrl,
                SystemSettings.OpenFreeMapDarkStyleUrl,
                SystemSettings.MapStyleUrlMax)));
    }

    private static async Task<IResult> SetAsync(ClaimsPrincipal user, InstanceSettings settings, SystemDetails details, CancellationToken ct)
    {
        string? siteName = SystemSettings.CheckSiteName(details.SiteName);
        await settings.UpdateAsync<SystemSettings>(ActorClaims.ToWebActor(user), system => system.SiteName = siteName, ct);
        return Results.NoContent();
    }

    // Answers with how maps are drawn from now on, as the site's own details give it.
    private static async Task<IResult> SetMapsAsync(
        ClaimsPrincipal user, InstanceSettings settings, MapSettingsDetails details, CancellationToken ct)
    {
        MapsView? shown = null;
        await settings.UpdateAsync<SystemSettings>(
            ActorClaims.ToWebActor(user),
            system =>
            {
                system.SetMaps(details.Enabled, details.LightStyleUrl, details.DarkStyleUrl);
                shown = ShownMaps(system);
            },
            ct);
        return Results.Ok(shown);
    }
}
