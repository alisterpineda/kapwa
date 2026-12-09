using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

public class IdentityService(IReadProjection projection)
{
    public WhoAmIResult WhoAmI(Actor actor) =>
        projection.Project(actor, new WhoAmIResult(actor.UserId, actor.UserName, actor.ClientId));
}