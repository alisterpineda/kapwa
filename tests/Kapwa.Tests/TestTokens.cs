using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public static class TestTokens
{
    public static async Task<(string Token, User User, AccessToken Row)> MintAsync(
        KapwaApiFactory factory,
        TokenScope scope,
        string clientName = "test-client",
        TimeSpan? lifetime = null,
        string? userName = null)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using IServiceScope serviceScope = factory.Services.CreateScope();
        UserService users = serviceScope.ServiceProvider.GetRequiredService<UserService>();
        TokenService tokens = serviceScope.ServiceProvider.GetRequiredService<TokenService>();

        User user = userName is null
            ? await users.CreateAsync($"user-{Guid.NewGuid()}", ct)
            : await serviceScope.ServiceProvider.GetRequiredService<KapwaDbContext>().Users.SingleAsync(u => u.UserName == userName, ct);
        (string token, AccessToken row) = await tokens.MintAsync(user.UserName!, clientName, scope, lifetime ?? TimeSpan.FromDays(1), ct);
        return (token, user, row);
    }
}