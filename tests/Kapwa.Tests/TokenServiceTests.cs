using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class TokenServiceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Minted_token_validates_until_it_expires_and_is_stored_only_as_a_hash()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestClock clock = new();
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString, s => s.AddSingleton<TimeProvider>(clock));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();
        TokenService tokens = scope.ServiceProvider.GetRequiredService<TokenService>();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();

        User user = await users.CreateAsync($"user-{Guid.NewGuid()}", ct);
        (string token, AccessToken row) = await tokens.MintAsync(user.UserName!, "laptop", TokenScope.ReadOnly, TimeSpan.FromDays(1), ct);

        Assert.StartsWith("kapwa_pat_", token);
        Actor? actor = await tokens.ValidateAsync(token, ct);
        Assert.NotNull(actor);
        Assert.Equal(user.Id, actor.UserId);
        Assert.Equal(user.UserName, actor.UserName);
        Assert.Equal(row.Id, actor.ClientId);
        Assert.Equal("laptop", actor.ClientName);
        Assert.Equal(TokenScope.ReadOnly, actor.Scope);

        string stored = await db.AccessTokens.Where(t => t.Id == row.Id).Select(t => t.TokenHash).SingleAsync(ct);
        Assert.NotEqual(token, stored);
        Assert.DoesNotContain(token, stored);

        string tampered = token[..^1] + (token[^1] == (char)65 ? (char)66 : (char)65);
        Assert.Null(await tokens.ValidateAsync(tampered, ct));

        row.RevokedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        Assert.Null(await tokens.ValidateAsync(token, ct));

        (string expiring, _) = await tokens.MintAsync(user.UserName!, "laptop", TokenScope.ReadOnly, TimeSpan.FromDays(1), ct);
        Assert.NotNull(await tokens.ValidateAsync(expiring, ct));
        clock.UtcNow = clock.UtcNow.AddDays(2);
        Assert.Null(await tokens.ValidateAsync(expiring, ct));
    }
}