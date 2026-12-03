using System.Security.Claims;

using Kapwa.Core;
using Kapwa.Core.Model;

using Claim = System.Security.Claims.Claim;

namespace Kapwa.Api.Auth;

public static class ActorClaims
{
    public const string ClientId = "kapwa:client_id";
    public const string ClientName = "kapwa:client_name";
    public const string Scope = "kapwa:scope";

    private const string ReadScope = "read";
    private const string WriteScope = "write";

    public static ClaimsPrincipal ToPrincipal(Actor actor, string authenticationType)
    {
        ClaimsIdentity identity = new(
            [
                new Claim(ClaimTypes.NameIdentifier, actor.UserId.ToString()),
                new Claim(ClaimTypes.Name, actor.UserName),
                new Claim(ClientId, actor.ClientId.ToString()),
                new Claim(ClientName, actor.ClientName),
                new Claim(Scope, actor.Scope == TokenScope.ReadWrite ? WriteScope : ReadScope),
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

        TokenScope scope = Required(user, Scope) switch
        {
            WriteScope => TokenScope.ReadWrite,
            ReadScope => TokenScope.ReadOnly,
            _ => throw new InvalidOperationException($"The claim {Scope} has an unknown value."),
        };

        return new Actor(
            Guid.Parse(Required(user, ClaimTypes.NameIdentifier)),
            Required(user, ClaimTypes.Name),
            Guid.Parse(Required(user, ClientId)),
            Required(user, ClientName),
            scope);
    }

    public static Actor ToWebActor(ClaimsPrincipal user) => new(
        Guid.Parse(Required(user, ClaimTypes.NameIdentifier)),
        Required(user, ClaimTypes.Name),
        Actor.WebClientId,
        Actor.WebClientName,
        TokenScope.ReadWrite);

    private static string Required(ClaimsPrincipal user, string type) =>
        user.FindFirst(type)?.Value ?? throw new InvalidOperationException($"The claim {type} is missing.");
}