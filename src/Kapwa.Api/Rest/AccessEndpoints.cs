using System.Security.Claims;

using Kapwa.Api.Auth;
using Kapwa.Core.Settings;

using Microsoft.AspNetCore.Authorization;

namespace Kapwa.Api.Rest;

public static class AccessEndpoints
{
    public static IEndpointRouteBuilder MapAccess(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/access", GetAsync).AllowAnonymous();
        app.MapPut("/api/admin/access", SetAsync).RequireAdmin().WithMetadata(new WebWriteMetadata());
        return app;
    }

    public sealed record AccessDetails(bool PublicAccess);

    private static async Task<IResult> GetAsync(InstanceSettings settings, CancellationToken ct) =>
        Results.Ok(new AccessDetails((await settings.GetAsync<AccessSettings>(ct)).PublicAccess));

    private static async Task<IResult> SetAsync(ClaimsPrincipal user, InstanceSettings settings, AccessDetails details, CancellationToken ct)
    {
        await settings.SetAsync(ActorClaims.ToWebActor(user), new AccessSettings { PublicAccess = details.PublicAccess }, ct);
        return Results.NoContent();
    }
}
