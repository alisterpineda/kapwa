using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Kapwa.Api.Auth;

// Lists users and sets their roles from the Users page. When groups are configured the identity provider owns the roles.
public sealed class UserRoleService(KapwaDbContext db, IOptions<GroupOptions> groupOptions)
{
    public sealed record UserRow(Guid Id, string UserName, string Role, DateTimeOffset CreatedAt);

    public bool RolesFromGroups => groupOptions.Value.Configured;

    public async Task<IReadOnlyList<UserRow>> ListAsync(CancellationToken ct)
    {
        List<User> users = await db.Users.AsNoTracking().OrderBy(u => u.UserName).ToListAsync(ct);
        return [.. users.Select(u => new UserRow(u.Id, u.UserName!, UserRoles.Wire(u.Role), u.CreatedAt))];
    }

    public async Task SetRoleAsync(Guid userId, UserRole role, CancellationToken ct)
    {
        if (RolesFromGroups)
        {
            throw new WriteRejectedException("roles_from_groups", "Roles come from the identity provider's groups, so they cannot be changed here.");
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        await RecordLocks.LockUserCreationAsync(db, ct);

        User user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new WriteRejectedException("record_not_found", "That user does not exist.");
        if (role != UserRole.Admin && await Admins.IsOnlyAdminAsync(db, user, ct))
        {
            throw new WriteRejectedException("last_admin", "Kapwa needs at least one admin.");
        }

        user.Role = role;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
