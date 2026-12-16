using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

using Microsoft.AspNetCore.Authorization;

namespace Kapwa.Api.Rest;

public static class AccessEndpoints
{
    public static IEndpointRouteBuilder MapAccess(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/access", GetAsync).AllowAnonymous();
        app.MapGet("/api/admin/access", GetAdminAsync).RequireAdmin();
        app.MapPut("/api/admin/access", SetAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        app.MapPut("/api/admin/access/living", SetLivingAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        return app;
    }

    public sealed record AccessDetails(bool PublicAccess);

    public sealed record LivingPeopleDefaults(AudienceSettings Visitors, AudienceSettings Viewers);

    public sealed record AdminAccessDetails(
        bool PublicAccess,
        AudienceSettings Visitors,
        AudienceSettings Viewers,
        LivingPeopleDefaults Defaults);

    public sealed record LivingPeopleDetails(AudienceSettings? Visitors, AudienceSettings? Viewers);

    private static async Task<IResult> GetAsync(InstanceSettings settings, CancellationToken ct) =>
        Results.Ok(new AccessDetails((await settings.GetAsync<AccessSettings>(ct)).PublicAccess));

    private static async Task<IResult> GetAdminAsync(InstanceSettings settings, CancellationToken ct)
    {
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        AccessSettings defaults = new();
        return Results.Ok(new AdminAccessDetails(
            access.PublicAccess,
            access.Visitors,
            access.Viewers,
            new LivingPeopleDefaults(defaults.Visitors, defaults.Viewers)));
    }

    private static async Task<IResult> SetAsync(ClaimsPrincipal user, InstanceSettings settings, AccessDetails details, CancellationToken ct)
    {
        await settings.UpdateAsync<AccessSettings>(ActorClaims.ToWebActor(user), access => access.PublicAccess = details.PublicAccess, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> SetLivingAsync(ClaimsPrincipal user, InstanceSettings settings, LivingPeopleDetails details, CancellationToken ct)
    {
        if (details.Visitors is null || details.Viewers is null)
        {
            throw new WriteRejectedException("invalid_value", "Both visitors and viewers are required.");
        }

        details.Visitors.Check();
        details.Viewers.Check();
        await settings.UpdateAsync<AccessSettings>(ActorClaims.ToWebActor(user), access =>
        {
            access.Visitors = details.Visitors;
            access.Viewers = details.Viewers;
        }, ct);
        return Results.NoContent();
    }
}
