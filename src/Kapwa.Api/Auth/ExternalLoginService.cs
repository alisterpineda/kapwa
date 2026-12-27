using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Kapwa.Api.Auth;

// Maps the identity provider's subject to a Kapwa user, and sets the user's role from their groups when groups are configured.
public sealed class ExternalLoginService(
    KapwaDbContext db,
    UserManager<User> users,
    TimeProvider clock,
    IOptions<GroupOptions> groupOptions,
    ILogger<ExternalLoginService> logger)
{
    public const string LoginProvider = "oidc";

    private const string ProviderDisplayName = "OpenID Connect";

    public Task<User> ResolveAsync(
        string subject, string? preferredUserName, IReadOnlyCollection<string> groups, CancellationToken ct) =>
        InTransactionAsync(() => ResolveLockedAsync(subject, preferredUserName, groups), ct);

    // A web sign-in, which also keeps the provider's full name for the user. An MCP token never changes it.
    public Task<User> SignInAsync(
        string subject, string? preferredUserName, string? fullName, IReadOnlyCollection<string> groups, CancellationToken ct) =>
        InTransactionAsync(
            async () =>
            {
                User user = await ResolveLockedAsync(subject, preferredUserName, groups);
                await SaveFullNameAsync(user, fullName);
                return user;
            },
            ct);

    private async Task<User> InTransactionAsync(Func<Task<User>> resolve, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        await RecordLocks.LockUserCreationAsync(db, ct);
        User user = await resolve();
        await transaction.CommitAsync(ct);
        return user;
    }

    // A name the provider no longer sends, or one that cannot be kept, clears the saved one.
    private async Task SaveFullNameAsync(User user, string? fullName)
    {
        string? trimmed = fullName?.Trim();
        string? kept = User.IsValidUserName(trimmed) ? trimmed : null;
        if (kept != user.FullName)
        {
            user.FullName = kept;
            Check(await users.UpdateAsync(user));
        }
    }

    private async Task<User> ResolveLockedAsync(string subject, string? preferredUserName, IReadOnlyCollection<string> groups)
    {
        User? user = await users.FindByLoginAsync(LoginProvider, subject);
        if (user is null)
        {
            user = new()
            {
                UserName = await IsFreeNameAsync(preferredUserName) ? preferredUserName : $"oidc-{Guid.CreateVersion7()}",
                CreatedAt = clock.GetUtcNow(),
            };
            Check(await users.CreateAsync(user));
            await AddLoginAsync(user, subject);
        }

        GroupOptions options = groupOptions.Value;
        if (options.Configured)
        {
            await SyncRoleAsync(user, RoleFromGroups(options, groups));
        }
        else if (user.Role != UserRole.Admin && !await db.Users.AnyAsync(u => u.Role == UserRole.Admin))
        {
            // Without groups, the first sign-in on an instance with no admin makes its user the admin.
            user.Role = UserRole.Admin;
            Check(await users.UpdateAsync(user));
        }

        return user;
    }

    // A sync never takes the role admin from the only admin, so the instance is never left without one.
    private async Task SyncRoleAsync(User user, UserRole role)
    {
        if (role == user.Role)
        {
            return;
        }

        if (await Admins.IsOnlyAdminAsync(db, user))
        {
            logger.LogWarning(
                "{UserName} stays admin although their groups give the role {Role}, because they are the only admin.",
                user.UserName,
                role);
            return;
        }

        user.Role = role;
        Check(await users.UpdateAsync(user));
    }

    // The highest role any of the user's groups gives, or none.
    private static UserRole RoleFromGroups(GroupOptions options, IReadOnlyCollection<string> groups)
    {
        bool InGroup(string? group) => !string.IsNullOrWhiteSpace(group) && groups.Contains(group, StringComparer.Ordinal);

        return InGroup(options.AdminGroup) ? UserRole.Admin
            : InGroup(options.EditorGroup) ? UserRole.Editor
            : InGroup(options.ViewerGroup) ? UserRole.Viewer
            : InGroup(options.GuestGroup) ? UserRole.Guest
            : UserRole.None;
    }

    private async Task<bool> IsFreeNameAsync(string? name) =>
        User.IsValidUserName(name) && await users.FindByNameAsync(name) is null;

    private async Task AddLoginAsync(User user, string subject) =>
        Check(await users.AddLoginAsync(user, new UserLoginInfo(LoginProvider, subject, ProviderDisplayName)));

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                "The sign-in could not be saved: " + string.Join("; ", result.Errors.Select(e => $"{e.Code} {e.Description}")));
        }
    }
}