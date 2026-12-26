using System.Security.Claims;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace Kapwa.Api.Auth;

// Gives every authenticated principal the role the database holds now, so a change applies to the next request.
public sealed class RoleClaimsTransformation(KapwaDbContext db) : IClaimsTransformation
{
    public const string AuthenticationType = "kapwa-role";

    private readonly Dictionary<Guid, UserRole> roles = [];

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true
            || principal.Identities.Any(i => i.AuthenticationType == AuthenticationType))
        {
            return principal;
        }

        // A shared password's session has the role of its entry, and any other the role of its user.
        Guid id;
        IQueryable<UserRole> stored;
        if (ActorClaims.SharedPasswordIdOf(principal) is Guid sharedPasswordId)
        {
            id = sharedPasswordId;
            stored = db.SharedPasswords.Where(s => s.Id == id).Select(s => s.Role);
        }
        else if (Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out id))
        {
            stored = db.Users.Where(u => u.Id == id).Select(u => u.Role);
        }
        else
        {
            return principal;
        }

        if (!roles.TryGetValue(id, out UserRole role))
        {
            role = await stored.SingleOrDefaultAsync();
            roles[id] = role;
        }

        ClaimsIdentity identity = new(AuthenticationType, ClaimTypes.Name, ClaimTypes.Role);
        if (role != UserRole.None)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, role.ToString()));
        }

        ClaimsPrincipal result = new(principal.Identities.Append(identity));
        return result;
    }
}
