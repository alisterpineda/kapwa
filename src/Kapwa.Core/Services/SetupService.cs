using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Core.Services;

public sealed record SetupResult(User User, AccessToken Token, string PlainToken);

public class SetupService(KapwaDbContext db, UserService users, TokenService tokens)
{
    public async Task<SetupResult?> CreateFirstUserAsync(
        string userName,
        string clientName,
        TimeSpan lifetime,
        CancellationToken ct = default)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        await RecordLocks.LockUserCreationAsync(db, ct);
        if (await db.Users.AnyAsync(ct))
        {
            return null;
        }

        User user = await users.CreateAsync(userName, ct);
        (string plainToken, AccessToken row) = await tokens.MintAsync(userName, clientName, TokenScope.ReadWrite, lifetime, ct);
        await transaction.CommitAsync(ct);
        return new SetupResult(user, row, plainToken);
    }
}