using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class TokenService(KapwaDbContext db, TimeProvider clock)
{
    private const string Prefix = "kapwa_pat_";

    public async Task<(string Token, AccessToken Row)> MintAsync(
        string userName,
        string clientName,
        TokenScope scope,
        TimeSpan lifetime,
        CancellationToken ct = default)
    {
        Guid userId = await db.Users.Where(u => u.UserName == userName).Select(u => u.Id).SingleAsync(ct);
        string token = Prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        DateTimeOffset now = clock.GetUtcNow();
        AccessToken row = new()
        {
            UserId = userId,
            ClientName = clientName,
            TokenHash = Hash(token),
            Scope = scope,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        };
        db.AccessTokens.Add(row);
        await db.SaveChangesAsync(ct);
        return (token, row);
    }

    public async Task<Actor?> ValidateAsync(string token, CancellationToken ct = default)
    {
        if (!token.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        string hash = Hash(token);
        DateTimeOffset now = clock.GetUtcNow();
        return await db.AccessTokens
            .Where(t => t.TokenHash == hash && t.ExpiresAt > now && t.RevokedAt == null)
            .Join(db.Users, t => t.UserId, u => u.Id, (t, u) => new Actor(u.Id, u.UserName, t.Id, t.ClientName, t.Scope))
            .SingleOrDefaultAsync(ct);
    }

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}