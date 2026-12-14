using Kapwa.Core.Model;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

public class IdentityService(IReadProjection projection)
{
    public WhoAmIResult WhoAmI(Actor actor, UserRole role) =>
        projection.Project(actor, new WhoAmIResult(actor.UserId, actor.UserName, actor.ClientId, UserRoles.Wire(role)));
}