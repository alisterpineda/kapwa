using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core;
using Kapwa.Core.Reads;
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

    // What anyone may ask: whether visitors may read the tree, and whether they are given source files and memos.
    public sealed record VisitorAccess(bool PublicAccess, bool SourceFiles, bool Memos);

    public sealed record LivingPeopleDefaults(AudienceSettings Visitors, AudienceSettings Viewers, bool InfersDeaths);

    public sealed record AdminAccessDetails(
        bool PublicAccess,
        AudienceSettings Visitors,
        AudienceSettings Viewers,
        LivingPeopleDefaults Defaults,
        int? RecentDeathYears,
        bool InfersDeaths,
        int InferredDeaths);

    public sealed record LivingPeopleDetails(
        AudienceSettings? Visitors, AudienceSettings? Viewers, int? RecentDeathYears = null, bool InfersDeaths = false);

    private static async Task<IResult> GetAsync(InstanceSettings settings, CancellationToken ct)
    {
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        AudienceReads reads = access.ReadsOf(Audience.Visitor);
        return Results.Ok(new VisitorAccess(access.PublicAccess, SourceFiles: reads.SourceFiles, Memos: reads.Memos));
    }

    // InferredDeaths is how many people InfersDeaths shows in full who are otherwise shown as living, whether it is on or off.
    private static async Task<IResult> GetAdminAsync(InstanceSettings settings, ReadAudience audience, CancellationToken ct)
    {
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        AccessSettings defaults = new();
        return Results.Ok(new AdminAccessDetails(
            access.PublicAccess,
            access.Visitors,
            access.Viewers,
            new LivingPeopleDefaults(defaults.Visitors, defaults.Viewers, defaults.InfersDeaths),
            access.RecentDeathYears,
            access.InfersDeaths,
            await audience.CountInferredDeathsAsync(access, ct)));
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
        if (details.RecentDeathYears is < 1 or > 110)
        {
            throw new WriteRejectedException("invalid_value", "Recent deaths must be a whole number of years from 1 to 110.");
        }

        await settings.UpdateAsync<AccessSettings>(ActorClaims.ToWebActor(user), access =>
        {
            access.Visitors = details.Visitors;
            access.Viewers = details.Viewers;
            access.RecentDeathYears = details.RecentDeathYears;
            access.InfersDeaths = details.InfersDeaths;
        }, ct);
        return Results.NoContent();
    }
}