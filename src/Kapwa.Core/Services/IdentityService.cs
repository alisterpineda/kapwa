using Kapwa.Core.Model;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

public class IdentityService(IReadProjection projection, PreferencesService preferences)
{
    public async Task<WhoAmIResult> WhoAmIAsync(Actor actor, UserRole role, CancellationToken ct) =>
        projection.Project(
            AudienceRules.FullFor(actor),
            new WhoAmIResult(actor.UserId, actor.UserName, actor.ClientId, UserRoles.Wire(role), await preferences.SelfPersonIdAsync(actor.UserId, ct)))!;
}