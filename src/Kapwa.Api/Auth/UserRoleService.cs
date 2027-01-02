using System.Linq.Expressions;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Kapwa.Api.Auth;

// Lists users, each with who they are in the tree, and sets their roles from the Users page. When groups are configured the identity provider owns the roles.
public sealed class UserRoleService(KapwaDbContext db, IOptions<GroupOptions> groupOptions, PreferencesService preferences)
{
    public bool RolesFromGroups => groupOptions.Value.Configured;

    // The users the query keeps, one page of them in its order, and how many users each role would keep under the search
    // alone.
    public async Task<UserTableResult> ListAsync(UserListQuery query, CancellationToken ct)
    {
        IQueryable<User> searched = db.Users.AsNoTracking();
        if (query.Text is not null)
        {
            string like = $"%{ListQuery.EscapeLike(query.Text)}%";
            searched = searched.Where(u => EF.Functions.ILike(u.UserName!, like, "\\"));
        }

        Dictionary<UserRole, int> counts = await searched.GroupBy(u => u.Role).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        Dictionary<string, int> roleFacet = Enum.GetValues<UserRole>().ToDictionary(UserRoles.Wire, r => counts.GetValueOrDefault(r));

        IReadOnlyList<UserRole> roles = query.Roles ?? [];
        IQueryable<User> matching = roles.Count > 0 ? searched.Where(u => roles.Contains(u.Role)) : searched;
        int total = roles.Count > 0 ? roles.Sum(r => counts.GetValueOrDefault(r)) : counts.Values.Sum();

        long skip = (long)(query.Page - 1) * query.PageSize;
        List<User> page = skip >= total
            ? []
            : await Ordered(matching, query).Skip((int)skip).Take(query.PageSize).ToListAsync(ct);

        Dictionary<Guid, RelatedPersonView> people = await preferences.SelfPeopleAsync([.. page.Select(u => u.Id)], ct);
        return new UserTableResult(
            [.. page.Select(u => new UserTableItem(u.Id, u.UserName!, UserRoles.Wire(u.Role), u.CreatedAt, people.GetValueOrDefault(u.Id)))],
            total,
            query.Page,
            query.PageSize,
            RolesFromGroups,
            new UserListFacets(roleFacet));
    }

    private static IQueryable<User> Ordered(IQueryable<User> users, UserListQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<User> By<T>(Expression<Func<User, T>> value) =>
            ListQuery.OrderBy(users, descending, value, null, u => u.CreatedAt, u => u.Id);

        return query.Sort switch
        {
            UserListQuery.ByCreated => ListQuery.OrderByAdded(users, descending, u => u.CreatedAt, u => u.Id),
            UserListQuery.ByName => By(u => u.UserName),
            // Most access first: admin, editor, viewer, guest, then no access.
            _ => By(u => u.Role == UserRole.Admin ? 0 : u.Role == UserRole.Editor ? 1 : u.Role == UserRole.Viewer ? 2 : u.Role == UserRole.Guest ? 3 : 4),
        };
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
