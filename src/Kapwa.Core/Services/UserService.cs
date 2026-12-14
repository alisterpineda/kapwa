using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class UserService(KapwaDbContext db, TimeProvider clock)
{
    public async Task<User> CreateAsync(string userName, CancellationToken ct = default, UserRole role = UserRole.None)
    {
        if (await db.Users.AnyAsync(u => u.UserName == userName, ct))
        {
            throw new InvalidOperationException($"The user name {userName} is taken.");
        }

        User user = new()
        {
            UserName = userName,
            NormalizedUserName = userName.ToUpperInvariant(),
            SecurityStamp = Guid.NewGuid().ToString(),
            CreatedAt = clock.GetUtcNow(),
            Role = role,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return user;
    }
}