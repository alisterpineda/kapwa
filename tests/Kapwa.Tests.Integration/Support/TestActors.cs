using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

public static class TestActors
{
    public static async Task<Actor> ForUserAsync(IServiceProvider services, string userName, CancellationToken ct, string clientId = "test")
    {
        User user = await services.GetRequiredService<KapwaDbContext>().Users
            .AsNoTracking()
            .SingleAsync(u => u.UserName == userName, ct);
        return new Actor(user.Id, user.UserName!, clientId);
    }

    /// <summary>Creates the user and returns an actor for it with the given client ID.</summary>
    public static async Task<Actor> CreateAsync(IServiceProvider services, string userName, CancellationToken ct, string clientId = "test", UserRole role = UserRole.Editor)
    {
        User user = await services.GetRequiredService<UserService>().CreateAsync(userName, ct, role);
        return new Actor(user.Id, user.UserName!, clientId);
    }
}