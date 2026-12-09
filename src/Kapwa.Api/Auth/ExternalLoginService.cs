using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Api.Auth;

// Maps the identity provider's subject to a Kapwa user.
public sealed class ExternalLoginService(
    KapwaDbContext db, UserManager<User> users, TimeProvider clock)
{
    public const string LoginProvider = "oidc";

    private const string ProviderDisplayName = "OpenID Connect";

    public async Task<User> ResolveAsync(string subject, string? preferredUserName, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        await RecordLocks.LockUserCreationAsync(db, ct);
        User user = await ResolveLockedAsync(subject, preferredUserName);
        await transaction.CommitAsync(ct);
        return user;
    }

    private async Task<User> ResolveLockedAsync(string subject, string? preferredUserName)
    {
        User? existing = await users.FindByLoginAsync(LoginProvider, subject);
        if (existing is not null)
        {
            return existing;
        }

        User user = new()
        {
            UserName = await IsFreeNameAsync(preferredUserName) ? preferredUserName : $"oidc-{Guid.CreateVersion7()}",
            CreatedAt = clock.GetUtcNow(),
        };
        Check(await users.CreateAsync(user));
        await AddLoginAsync(user, subject);
        return user;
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