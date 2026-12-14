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
            || principal.Identities.Any(i => i.AuthenticationType == AuthenticationType)
            || !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out Guid userId))
        {
            return principal;
        }

        if (!roles.TryGetValue(userId, out UserRole role))
        {
            role = await db.Users.Where(u => u.Id == userId).Select(u => u.Role).SingleOrDefaultAsync();
            roles[userId] = role;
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
