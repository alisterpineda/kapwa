using Kapwa.Core.Model;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

public class IdentityService(IReadProjection projection)
{
    public WhoAmIResult WhoAmI(Actor actor)
    {
        string[] scopes = actor.Scope == TokenScope.ReadWrite ? ["read", "write"] : ["read"];
        return projection.Project(actor, new WhoAmIResult(actor.UserId, actor.UserName, actor.ClientId, actor.ClientName, scopes));
    }
}