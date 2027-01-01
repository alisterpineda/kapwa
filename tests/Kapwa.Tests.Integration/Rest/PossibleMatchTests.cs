using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using static Kapwa.Tests.Integration.Support.LivingSettings;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class PossibleMatchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_possible_match_is_recorded_changed_and_deleted_and_reads_from_both_people()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Cruz", ct);

        Guid id = await MatchAsync(web, b, a, ct, notes: "Same age and village");

        Assert.Equal(new Match(id, b, "Maria Cruz", null, true, "Same age and village"), Assert.Single(await MatchesAsync(web, a, ct)));
        Assert.Equal(new Match(id, a, "Maria Santos", null, true, "Same age and village"), Assert.Single(await MatchesAsync(web, b, ct)));

        await RefusedAsync(HttpMethod.Post, $"/api/persons/{a}/possible-matches", new { otherPersonId = b }, "possible_match_exists");
        await RefusedAsync(HttpMethod.Post, $"/api/persons/{b}/possible-matches", new { otherPersonId = a }, "possible_match_exists");
        await RefusedAsync(HttpMethod.Post, $"/api/persons/{a}/possible-matches", new { otherPersonId = a }, "invalid_possible_match");
        await RefusedAsync(HttpMethod.Put, $"/api/possible-matches/{id}", new { status = "proven" }, "invalid_value");

        await EditAsync(web, id, new { status = "disproven", notes = "Buried a year apart" }, ct);
        Assert.Equal(new Match(id, b, "Maria Cruz", "disproven", false, "Buried a year apart"), Assert.Single(await MatchesAsync(web, a, ct)));
        Assert.Equal(new Match(id, a, "Maria Santos", "disproven", false, "Buried a year apart"), Assert.Single(await MatchesAsync(web, b, ct)));

        // A disproven one still stands for its two people.
        await RefusedAsync(HttpMethod.Post, $"/api/persons/{b}/possible-matches", new { otherPersonId = a }, "possible_match_exists");

        await EditAsync(web, id, new { }, ct);
        Assert.Equal(new Match(id, b, "Maria Cruz", null, true, null), Assert.Single(await MatchesAsync(web, a, ct)));

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync()).StatusCode);
        Assert.Empty(await MatchesAsync(web, a, ct));
        Assert.Empty(await MatchesAsync(web, b, ct));
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync()).StatusCode);

        // The pair is free again once its match is deleted.
        await MatchAsync(web, a, b, ct);

        Task<HttpResponseMessage> DeleteAsync() => WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/possible-matches/{id}", null, ct);

        async Task RefusedAsync(HttpMethod method, string url, object body, string code)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, method, url, body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task A_person_with_two_open_possible_matches_has_none_followed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Cruz", ct);
        Guid c = await PersonAsync(web, "Maria Reyes", ct);

        Guid first = await MatchAsync(web, a, b, ct);
        Guid second = await MatchAsync(web, a, c, ct);

        Assert.Equal([(first, false), (second, false)], await FollowedAsync(a));
        Assert.Equal([(first, false)], await FollowedAsync(b));
        Assert.Equal([(second, false)], await FollowedAsync(c));

        // The open one comes first, whichever was recorded first.
        await EditAsync(web, second, new { status = "disproven" }, ct);
        Assert.Equal([(first, true), (second, false)], await FollowedAsync(a));
        Assert.Equal([(first, true)], await FollowedAsync(b));
        Assert.Equal([(second, false)], await FollowedAsync(c));

        await EditAsync(web, second, new { }, ct);
        await EditAsync(web, first, new { status = "disproven" }, ct);
        Assert.Equal([(second, true), (first, false)], await FollowedAsync(a));

        async Task<(Guid, bool)[]> FollowedAsync(Guid personId) => [.. (await MatchesAsync(web, personId, ct)).Select(m => (m.Id, m.Followed))];
    }

    [Fact]
    public async Task A_reader_who_sees_either_person_masked_is_not_told_of_the_match()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        Guid living = await PersonAsync(web, "Ana Santos", ct);
        await FactAsync(living, new { type = "birth", date = "1975" });
        Guid berto = await DeadPersonAsync("Berto Cruz");
        Guid carlo = await DeadPersonAsync("Carlo Cruz");
        Guid dino = await DeadPersonAsync("Dino Cruz");
        Guid withLiving = await MatchAsync(web, berto, living, ct, notes: "Ana may be Berto's sister");
        Guid ofTheDead = await MatchAsync(web, carlo, dino, ct, notes: "Same trade");
        await SetGuestsAsync(web, Audience("masked"), ct);

        Assert.Empty(await MatchesAsync(guestWeb, living, ct));
        Assert.Empty(await MatchesAsync(guestWeb, berto, ct));
        Assert.Equal(withLiving, Assert.Single(await MatchesAsync(web, living, ct)).Id);
        Assert.Equal(withLiving, Assert.Single(await MatchesAsync(web, berto, ct)).Id);
        Assert.Equal(new Match(ofTheDead, dino, "Dino Cruz", null, true, "Same trade"), Assert.Single(await MatchesAsync(guestWeb, carlo, ct)));
        Assert.Equal(new Match(ofTheDead, carlo, "Carlo Cruz", null, true, "Same trade"), Assert.Single(await MatchesAsync(guestWeb, dino, ct)));

        // One they are not told of still keeps another of the same person from being followed.
        await MatchAsync(web, carlo, living, ct);
        Assert.Equal(new Match(ofTheDead, dino, "Dino Cruz", null, false, "Same trade"), Assert.Single(await MatchesAsync(guestWeb, carlo, ct)));

        async Task<Guid> DeadPersonAsync(string name)
        {
            Guid id = await PersonAsync(web, name, ct);
            await FactAsync(id, new { type = "birth", date = "1880" });
            await FactAsync(id, new { type = "death", date = "1950" });
            return id;
        }

        Task FactAsync(Guid personId, object fact) => WebTestClient.SendOkAsync(web, HttpMethod.Post, $"/api/persons/{personId}/facts", fact, ct);
    }

    [Fact]
    public async Task A_merge_settles_the_match_between_the_two_and_keeps_their_others()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        // D has an ID between those of A and B, so the pair of D's match turns round as it moves from A to B.
        Guid c = await PersonAsync(web, "Maria Reyes", ct);
        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid d = await PersonAsync(web, "Maria Lim", ct);
        Guid b = await PersonAsync(web, "Maria Cruz", ct);
        Guid between = await MatchAsync(web, a, b, ct);
        Guid repeated = await MatchAsync(web, a, c, ct, notes: "Same age");
        Guid moving = await MatchAsync(web, a, d, ct, notes: "Same village");
        Guid kept = await MatchAsync(web, b, c, ct, status: "disproven", notes: "Buried a year apart");

        string stale = (await PreviewAsync()).GetProperty("fingerprint").GetString()!;
        await EditAsync(web, moving, new { notes = "Same village and trade" }, ct);
        HttpResponseMessage refused = await MergeAsync(stale);
        Assert.Equal("merge_changed", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        JsonElement preview = await PreviewAsync();
        Assert.Equal([between], preview.GetProperty("removed").GetProperty("possibleMatchIds").EnumerateArray().Select(i => i.GetGuid()));
        Assert.Equal(1, preview.GetProperty("moved").GetProperty("possibleMatches").GetInt32());
        Assert.Equal(1, preview.GetProperty("combined").GetProperty("possibleMatches").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await MergeAsync(preview.GetProperty("fingerprint").GetString()!)).StatusCode);

        string joined = "Buried a year apart\n\nSame age";
        Assert.Equal(
            [new Match(moving, d, "Maria Lim", null, true, "Same village and trade"), new Match(kept, c, "Maria Reyes", "disproven", false, joined)],
            await MatchesAsync(web, b, ct));
        Assert.Equal(new Match(kept, b, "Maria Cruz", "disproven", false, joined), Assert.Single(await MatchesAsync(web, c, ct)));
        Assert.Equal(new Match(moving, b, "Maria Cruz", null, true, "Same village and trade"), Assert.Single(await MatchesAsync(web, d, ct)));
        Assert.Equal(HttpStatusCode.NotFound, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/possible-matches/{repeated}", null, ct)).StatusCode);

        Task<JsonElement> PreviewAsync() => WebTestClient.GetOkAsync(web, $"/api/persons/{a}/merge-preview?into={b}", ct);

        Task<HttpResponseMessage> MergeAsync(string fingerprint) =>
            WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{a}/merge", new { intoPersonId = b, fingerprint }, ct);
    }

    [Fact]
    public async Task A_merge_is_refused_when_the_notes_of_two_matches_it_combines_are_too_long_together()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Cruz", ct);
        Guid c = await PersonAsync(web, "Maria Reyes", ct);
        await MatchAsync(web, a, b, ct);
        await MatchAsync(web, a, c, ct, notes: new string('a', 65536));
        await MatchAsync(web, b, c, ct, notes: "Same age");

        JsonElement preview = await WebTestClient.GetOkAsync(web, $"/api/persons/{a}/merge-preview?into={b}", ct);
        HttpResponseMessage response = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/persons/{a}/merge", new { intoPersonId = b, fingerprint = preview.GetProperty("fingerprint").GetString() }, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_text", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(2, (await MatchesAsync(web, a, ct)).Length);
        Assert.Equal(2, (await MatchesAsync(web, b, ct)).Length);
    }

    [Fact]
    public async Task Deleting_a_person_deletes_their_possible_matches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        Guid a = await PersonAsync(web, "Maria Santos", ct);
        Guid b = await PersonAsync(web, "Maria Cruz", ct);
        await MatchAsync(web, a, b, ct);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/persons/{a}", null, ct)).StatusCode);

        Assert.Empty(await MatchesAsync(web, b, ct));
    }

    private sealed record Match(Guid Id, Guid OtherPersonId, string? OtherName, string? Status, bool Followed, string? Notes);

    // What the person's page lists of whom they may be.
    private static async Task<Match[]> MatchesAsync(HttpClient web, Guid personId, CancellationToken ct) =>
    [
        .. (await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct)).GetProperty("possibleMatches").EnumerateArray()
            .Select(m => new Match(
                m.GetProperty("id").GetGuid(),
                m.GetProperty("otherPerson").GetProperty("personId").GetGuid(),
                m.GetProperty("otherPerson").GetProperty("untrusted").GetProperty("nameAsWritten").GetString(),
                m.GetProperty("status").GetString(),
                m.GetProperty("followed").GetBoolean(),
                m.GetProperty("untrusted").GetProperty("notes").GetString())),
    ];

    private static Task<Guid> PersonAsync(HttpClient web, string name, CancellationToken ct) =>
        WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = name }, ct);

    private static Task<Guid> MatchAsync(
        HttpClient web, Guid personId, Guid otherPersonId, CancellationToken ct, string? status = null, string? notes = null) =>
        WebTestClient.CreateAsync(web, $"/api/persons/{personId}/possible-matches", new { otherPersonId, status, notes }, ct);

    private static Task EditAsync(HttpClient web, Guid possibleMatchId, object edit, CancellationToken ct) =>
        WebTestClient.SendOkAsync(web, HttpMethod.Put, $"/api/possible-matches/{possibleMatchId}", edit, ct);
}
