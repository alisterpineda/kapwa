using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class SetupTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Setup_creates_one_user_with_a_working_token_and_refuses_every_later_call()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        using HttpClient client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await PostSetupAsync(new { userName = " ", clientName = "c" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostSetupAsync(new { userName = new string('a', 257), clientName = "c" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostSetupAsync(new { userName = "u", clientName = "c", expiresDays = 3651 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostSetupAsync(new { userName = "u\0", clientName = "c" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostSetupAsync(new { userName = "u", clientName = "c\u0007" })).StatusCode);
        Assert.Equal(0, await testDb.CountUsersAsync(ct));

        string[] names = Enumerable.Range(0, 8).Select(i => $"user-{i}-{Guid.NewGuid()}").ToArray();
        HttpResponseMessage[] responses = await Task.WhenAll(
            names.Select(n => PostSetupAsync(new { userName = n, clientName = "first-client", expiresDays = 30 })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(1, await testDb.CountUsersAsync(ct));

        int winner = Array.FindIndex(responses, r => r.StatusCode == HttpStatusCode.OK);
        JsonElement body = await responses[winner].Content.ReadFromJsonAsync<JsonElement>(ct);
        string token = body.GetProperty("token").GetString()!;
        Assert.StartsWith("kapwa_pat_", token);
        Assert.Equal(names[winner], body.GetProperty("userName").GetString());
        TimeSpan untilExpiry = body.GetProperty("expiresAt").GetDateTimeOffset() - DateTimeOffset.UtcNow;
        Assert.InRange(untilExpiry, TimeSpan.FromDays(29), TimeSpan.FromDays(31));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor? actor = await scope.ServiceProvider.GetRequiredService<TokenService>().ValidateAsync(token, ct);
            Assert.NotNull(actor);
            Assert.Equal(body.GetProperty("userId").GetGuid(), actor.UserId);
            Assert.Equal(names[winner], actor.UserName);
            Assert.Equal("first-client", actor.ClientName);
            Assert.Equal(TokenScope.ReadWrite, actor.Scope);
        }

        Assert.Equal(HttpStatusCode.Conflict, (await PostSetupAsync(new { userName = "ninth", clientName = "c" })).StatusCode);
        Assert.Equal(1, await testDb.CountUsersAsync(ct));

        Task<HttpResponseMessage> PostSetupAsync(object payload) => client.PostAsJsonAsync("/api/setup", payload, ct);
    }
}