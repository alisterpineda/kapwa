using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class RestTreeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Trees_lists_the_callers_live_trees_and_no_one_elses()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        string id = Guid.NewGuid().ToString("N");
        (_, User first, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (_, User second, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);

        Guid deleted;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            TreeService trees = scope.ServiceProvider.GetRequiredService<TreeService>();
            Actor firstActor = new(first.Id, first.UserName!, Guid.NewGuid(), "test", TokenScope.ReadWrite);
            Actor secondActor = new(second.Id, second.UserName!, Guid.NewGuid(), "test", TokenScope.ReadWrite);
            await trees.CreateAsync(firstActor, $"{id}-b", null, ct);
            await trees.CreateAsync(firstActor, $"{id}-a", null, ct);
            deleted = (await trees.CreateAsync(firstActor, $"{id}-gone", null, ct)).TreeId;
            await trees.CreateAsync(secondActor, $"{id}-other", null, ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = deleted;
            Tree tree = await db.Trees.SingleAsync(ct);
            tree.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        using HttpClient firstClient = await WebTestClient.SignedInAsync(factory, first.Id);
        Assert.Equal([$"{id}-a", $"{id}-b"], await NamesAsync(firstClient, ct));

        using HttpClient secondClient = await WebTestClient.SignedInAsync(factory, second.Id);
        Assert.Equal([$"{id}-other"], await NamesAsync(secondClient, ct));

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/trees", ct)).StatusCode);
    }

    private static async Task<string[]> NamesAsync(HttpClient client, CancellationToken ct)
    {
        HttpResponseMessage response = await client.GetAsync("/api/trees", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return [.. body.EnumerateArray().Select(t => t.GetProperty("name").GetString()!)];
    }
}