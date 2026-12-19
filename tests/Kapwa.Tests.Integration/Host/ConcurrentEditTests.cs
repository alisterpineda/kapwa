using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class ConcurrentEditTests(PostgresFixture postgres)
{
    // Sends two writes that are certain to overlap: the test holds the lock both need, waits until both wait for it
    // with their transactions open, then lets them go. The client first asks /api/auth/me once, as the page does when it
    // loads, so both writes carry one antiforgery cookie: two first asks at once would each set their own, and the write
    // whose cookie the other replaced would be refused before it reached the lock.
    private static async Task<HttpResponseMessage[]> SendTogetherAsync(
        KapwaApiFactory factory,
        TestDb db,
        HttpClient web,
        Func<KapwaDbContext, Task> takeLock,
        Func<Task<HttpResponseMessage>> first,
        Func<Task<HttpResponseMessage>> second,
        CancellationToken ct)
    {
        (await web.GetAsync("/api/auth/me", ct)).EnsureSuccessStatusCode();
        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext holder = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Task<HttpResponseMessage>[] sent;
        await using (IDbContextTransaction transaction = await holder.Database.BeginTransactionAsync(ct))
        {
            await takeLock(holder);
            sent = [first(), second()];
            DateTime giveUp = DateTime.UtcNow.AddSeconds(15);
            while (await db.CountAsync("SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())", ct) < 2)
            {
                if (sent.FirstOrDefault(t => t.IsCompleted) is { } answered)
                {
                    HttpResponseMessage early = await answered;
                    Assert.Fail($"A write was answered before both waited for the lock: {(int)early.StatusCode} {await early.Content.ReadAsStringAsync(ct)}");
                }

                Assert.True(DateTime.UtcNow < giveUp, "The two writes did not both wait for the lock.");
                await Task.Delay(50, ct);
            }

            await transaction.CommitAsync(ct);
        }

        return await Task.WhenAll(sent);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response, CancellationToken ct) =>
        response.StatusCode == HttpStatusCode.NoContent ? null : (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString();

    [Fact]
    public async Task Two_removals_at_once_leave_a_person_with_one_of_their_two_names()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) => WebTestClient.SendJsonAsync(web, method, url, body, ct);

        Guid id = (await (await SendAsync(HttpMethod.Post, "/api/persons", new { nameAsWritten = "Ana Reyes" })).Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        Guid second = (await (await SendAsync(HttpMethod.Post, $"/api/persons/{id}/names", new { nameAsWritten = "Anita Cruz" })).Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        Guid first = (await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct)).GetProperty("names").EnumerateArray()
            .Select(n => n.GetProperty("id").GetGuid()).Single(n => n != second);

        HttpResponseMessage[] answers = await SendTogetherAsync(
            factory,
            new TestDb(connectionString),
            web,
            db => RecordLocks.LockTreeWritesAsync(db, ct),
            () => SendAsync(HttpMethod.Delete, $"/api/person-names/{first}"),
            () => SendAsync(HttpMethod.Delete, $"/api/person-names/{second}"),
            ct);

        string?[] codes = [await CodeAsync(answers[0], ct), await CodeAsync(answers[1], ct)];
        Assert.Equal([null, "name_required"], codes.OrderBy(c => c is not null));
        Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct)).GetProperty("names").EnumerateArray());
    }

    [Fact]
    public async Task Turning_public_access_on_while_saving_living_people_keeps_both_changes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, admin.Id);
        object Audience(string level) => new
        {
            level,
            givenName = "hidden",
            surname = "full",
            facts = false,
            relationships = true,
            photo = false,
            notes = false,
            externalIds = false,
            citationsInFull = false,
            sourceFiles = false,
        };

        HttpResponseMessage[] answers = await SendTogetherAsync(
            factory,
            new TestDb(connectionString),
            web,
            db => RecordLocks.LockTreeWritesAsync(db, ct),
            () => WebTestClient.SendJsonAsync(web, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct),
            () => WebTestClient.SendJsonAsync(web, HttpMethod.Put, "/api/admin/access/living", new { visitors = Audience("hidden"), viewers = Audience("visible") }, ct),
            ct);

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.NoContent, a.StatusCode));
        JsonElement access = await WebTestClient.GetOkAsync(web, "/api/admin/access", ct);
        Assert.True(access.GetProperty("publicAccess").GetBoolean());
        Assert.Equal("hidden", access.GetProperty("visitors").GetProperty("level").GetString());
    }

    [Fact]
    public async Task Two_moves_at_once_cannot_put_two_places_under_each_other()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task<Guid> CreateAsync(string name) =>
            (await (await SendAsync(HttpMethod.Post, "/api/places", new { name })).Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        Guid loon = await CreateAsync("Loon");
        Guid maribojoc = await CreateAsync("Maribojoc");

        HttpResponseMessage[] answers = await SendTogetherAsync(
            factory,
            new TestDb(connectionString),
            web,
            db => RecordLocks.LockTreeWritesAsync(db, ct),
            () => SendAsync(HttpMethod.Put, $"/api/places/{loon}", new { name = "Loon", parentPlaceId = maribojoc }),
            () => SendAsync(HttpMethod.Put, $"/api/places/{maribojoc}", new { name = "Maribojoc", parentPlaceId = loon }),
            ct);

        string?[] codes = [await CodeAsync(answers[0], ct), await CodeAsync(answers[1], ct)];
        Assert.Equal([null, "invalid_parent"], codes.OrderBy(c => c is not null));
        int withParent = 0;
        foreach (Guid place in new[] { loon, maribojoc })
        {
            withParent += (await WebTestClient.GetOkAsync(web, $"/api/places/{place}", ct)).GetProperty("ancestors").GetArrayLength();
        }

        Assert.Equal(1, withParent);
    }
}