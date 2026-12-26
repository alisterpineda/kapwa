using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core;
using Kapwa.Core.Reads;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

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

    // What anyone may ask: whether the public may read the tree, whether they are given source files and memos,
    // whether there is a shared password to sign in with, and whether an identity provider is configured to sign in with
    // an account.
    public sealed record PublicReads(bool PublicAccess, bool SourceFiles, bool Memos, bool SharedPasswords, bool AccountSignIn);

    public sealed record LivingPeopleDefaults(AudienceSettings Public, AudienceSettings Guests, bool InfersDeaths);

    public sealed record AdminAccessDetails(
        bool PublicAccess,
        AudienceSettings Public,
        AudienceSettings Guests,
        LivingPeopleDefaults Defaults,
        int? RecentDeathYears,
        bool InfersDeaths,
        int InferredDeaths);

    public sealed record LivingPeopleDetails(
        AudienceSettings? Public, AudienceSettings? Guests, int? RecentDeathYears = null, bool InfersDeaths = false);

    private static async Task<IResult> GetAsync(
        InstanceSettings settings, KapwaDbContext db, IAuthenticationSchemeProvider schemes, CancellationToken ct)
    {
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        AudienceReads reads = access.ReadsOf(Audience.Public);
        return Results.Ok(new PublicReads(
            access.PublicAccess,
            SourceFiles: reads.SourceFiles,
            Memos: reads.Memos,
            SharedPasswords: await db.SharedPasswords.AnyAsync(ct),
            AccountSignIn: await schemes.GetSchemeAsync(AuthEndpoints.OidcScheme) is not null));
    }

    // InferredDeaths is how many people InfersDeaths shows in full who are otherwise shown as living, whether it is on or off.
    private static async Task<IResult> GetAdminAsync(InstanceSettings settings, ReadAudience audience, CancellationToken ct)
    {
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        AccessSettings defaults = new();
        return Results.Ok(new AdminAccessDetails(
            access.PublicAccess,
            access.Public,
            access.Guests,
            new LivingPeopleDefaults(defaults.Public, defaults.Guests, defaults.InfersDeaths),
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
        if (details.Public is null || details.Guests is null)
        {
            throw new WriteRejectedException("invalid_value", "Both the public and guests are required.");
        }

        details.Public.Check();
        details.Guests.Check();
        if (details.RecentDeathYears is < 1 or > 110)
        {
            throw new WriteRejectedException("invalid_value", "Recent deaths must be a whole number of years from 1 to 110.");
        }

        await settings.UpdateAsync<AccessSettings>(ActorClaims.ToWebActor(user), access =>
        {
            access.Public = details.Public;
            access.Guests = details.Guests;
            access.RecentDeathYears = details.RecentDeathYears;
            access.InfersDeaths = details.InfersDeaths;
        }, ct);
        return Results.NoContent();
    }
}