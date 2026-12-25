using System.Security.Claims;

using Kapwa.Core;
using Kapwa.Core.Model;

using Claim = System.Security.Claims.Claim;

namespace Kapwa.Api.Auth;

public static class ActorClaims
{
    public const string ClientId = "kapwa:client_id";

    public static ClaimsPrincipal ToPrincipal(Actor actor, string authenticationType)
    {
        ClaimsIdentity identity = new(
            [
                new Claim(ClaimTypes.NameIdentifier, actor.UserId.ToString()),
                new Claim(ClaimTypes.Name, actor.UserName),
                new Claim(ClientId, actor.ClientId),
            ],
            authenticationType);
        return new ClaimsPrincipal(identity);
    }

    public static Actor ToActor(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
        {
            throw new InvalidOperationException("The caller is not authenticated.");
        }

        return new Actor(
            Guid.Parse(Required(user, ClaimTypes.NameIdentifier)),
            Required(user, ClaimTypes.Name),
            Required(user, ClientId))
        {
            Audience = AudienceOf(user),
        };
    }

    public static Actor ToWebActor(ClaimsPrincipal user) => new(
        Guid.Parse(Required(user, ClaimTypes.NameIdentifier)),
        Required(user, ClaimTypes.Name),
        Actor.WebClientId);

    // The web actor of a signed-in caller; a caller with no session reads as the public actor, since reads only pass the actor to the read projection.
    public static Actor ToReadActor(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true ? ToWebActor(user) with { Audience = AudienceOf(user) } : Actor.Public;

    // Editors and admins read everything, guests and viewers read at the guest level, and no session or no role reads as the public.
    public static Audience AudienceOf(ClaimsPrincipal? user) => user is null ? Audience.Public : RoleOf(user) switch
    {
        UserRole.Admin or UserRole.Editor => Audience.Full,
        UserRole.Guest or UserRole.Viewer => Audience.Guest,
        _ => Audience.Public,
    };

    public static UserRole RoleOf(ClaimsPrincipal user) =>
        Enum.TryParse(user.FindFirst(ClaimTypes.Role)?.Value, out UserRole role) ? role : UserRole.None;

    private static string Required(ClaimsPrincipal user, string type) =>
        user.FindFirst(type)?.Value ?? throw new InvalidOperationException($"The claim {type} is missing.");
}