using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Api.Auth;

// The instance always keeps one admin: neither the Users page nor a group sync takes the role from the only one.
public static class Admins
{
    public static async Task<bool> IsOnlyAdminAsync(KapwaDbContext db, User user, CancellationToken ct = default) =>
        user.Role == UserRole.Admin && !await db.Users.AnyAsync(u => u.Role == UserRole.Admin && u.Id != user.Id, ct);
}
