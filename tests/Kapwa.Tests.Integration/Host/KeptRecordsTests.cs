using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Services;
using Kapwa.Tests.Integration.Support;

using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;
using static Kapwa.Tests.Integration.Support.NamedRecords;

namespace Kapwa.Tests.Integration.Host;

public class KeptRecordsTests(PostgresFixture postgres)
{
    private const string RecentUrl = "/api/preferences/recent";
    private const string PinsUrl = "/api/preferences/pins";

    [Fact]
    public async Task Opened_records_come_back_newest_first_as_the_reader_may_see_them()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        await SetGuestsAsync(instance.Admin, Audience("visible"), ct);
        Guid maria = await LivingAsync(instance, "Maria", "Santos", "1975", ct);
        (Guid citation, Guid source) = await WebTestClient.SaveCitationAsync(
            instance.Editor, new { title = "Harbour register" }, new { locator = "folio 2" }, ct);
        Guid memo = await WebTestClient.CreateAsync(instance.Editor, "/api/memos", new { title = "Where did they live?", state = "open" }, ct);

        foreach ((string type, Guid id) in new[] { ("person", maria), ("source", source), ("person", maria) })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await OpenAsync(instance.Guest, type, id, ct)).StatusCode);
        }

        JsonElement[] opened = await RecordsAsync(instance.Guest, RecentUrl, ct);
        Assert.Equal([maria, source], opened.Select(IdOf));
        Assert.Equal(["person", "source"], opened.Select(r => r.GetProperty("type").GetString()));
        Assert.Equal(["Maria Santos", "Harbour register"], opened.Select(TitleOf));
        Assert.Equal("1975", opened[0].GetProperty("life").GetProperty("birth").GetProperty("normalized").GetString());
        Assert.True(opened[0].GetProperty("openedAt").GetDateTimeOffset() > opened[1].GetProperty("openedAt").GetDateTimeOffset());
        Assert.Empty(await RecordsAsync(instance.Editor, RecentUrl, ct));

        foreach ((string type, Guid id) in new[] { ("citation", citation), ("memo", memo) })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await OpenAsync(instance.Guest, type, id, ct)).StatusCode);
        }

        opened = await RecordsAsync(instance.Guest, RecentUrl, ct);
        Assert.Equal([memo, citation, maria, source], opened.Select(IdOf));
        Assert.Equal("open", opened[0].GetProperty("state").GetString());
        Assert.Equal("Harbour register", TitleOf(opened[1]));
        Assert.Equal("folio 2", opened[1].GetProperty("untrusted").GetProperty("locator").GetString());

        // A private source hides its citations too.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(
                instance.Editor, HttpMethod.Put, $"/api/sources/{source}", new { title = "Harbour register", isPrivate = true }, ct)).StatusCode);
        Assert.Equal([memo, maria], (await RecordsAsync(instance.Guest, RecentUrl, ct)).Select(IdOf));
        await WebTestClient.AssertRefusedAsync(await OpenAsync(instance.Guest, "source", source, ct), HttpStatusCode.NotFound, "record_not_found", ct);
        await WebTestClient.AssertRefusedAsync(await OpenAsync(instance.Guest, "citation", citation, ct), HttpStatusCode.NotFound, "record_not_found", ct);
        await WebTestClient.AssertRefusedAsync(await OpenAsync(instance.Guest, "source", maria, ct), HttpStatusCode.NotFound, "record_not_found", ct);
        await WebTestClient.AssertRefusedAsync(await OpenAsync(instance.Guest, "fact", maria, ct), HttpStatusCode.BadRequest, "invalid_value", ct);

        await SetGuestsAsync(instance.Admin, Audience("masked", memos: false), ct);
        JsonElement masked = Assert.Single(await RecordsAsync(instance.Guest, RecentUrl, ct));
        Assert.Equal("Living Santos", TitleOf(masked));
        Assert.Equal(JsonValueKind.Null, masked.GetProperty("life").ValueKind);

        // The one kept is listed in place of the one merged, and opening them again leaves one row.
        Guid kept = await LivingAsync(instance, "Maria", "Santos Reyes", "1975", ct);
        await WebTestClient.MergePersonAsync(instance.Editor, maria, kept, ct);
        Assert.Equal([kept], (await RecordsAsync(instance.Guest, RecentUrl, ct)).Select(IdOf));
        Assert.Equal(HttpStatusCode.NoContent, (await OpenAsync(instance.Guest, "person", maria, ct)).StatusCode);
        Assert.Equal([kept], (await RecordsAsync(instance.Guest, RecentUrl, ct)).Select(IdOf));

        List<Guid> places = [];
        foreach (int number in Enumerable.Range(1, 21))
        {
            Guid place = await PlaceAsync(instance, $"Ashmere {number}", ct);
            places.Insert(0, place);
            Assert.Equal(HttpStatusCode.NoContent, (await OpenAsync(instance.Guest, "place", place, ct)).StatusCode);
        }

        Assert.Equal(places.Take(20), (await RecordsAsync(instance.Guest, RecentUrl, ct)).Select(IdOf));
    }

    [Fact]
    public async Task Someone_merged_while_they_are_being_opened_is_listed_once()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid duplicate = await instance.PersonAsync("Henry Venthorpe", "male", ct);
        Guid kept = await instance.PersonAsync("Henry James Venthorpe", "male", ct);
        Assert.Equal(HttpStatusCode.NoContent, (await OpenAsync(instance.Editor, "person", duplicate, ct)).StatusCode);
        TestDb testDb = new(instance.ConnectionString);

        Task<HttpResponseMessage> opening;
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            KapwaDbContext holder = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            await using IDbContextTransaction transaction = await holder.Database.BeginTransactionAsync(ct);
            await RecordLocks.LockPreferencesAsync(holder, ct);
            opening = OpenAsync(instance.Editor, "person", duplicate, ct);
            await Eventually.TrueAsync(
                async () => await testDb.CountWaitingLocksAsync("advisory", ct) > 0, "Opening did not come to wait for the lock.", ct);
            await WebTestClient.MergePersonAsync(instance.Editor, duplicate, kept, ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await opening).StatusCode);
        Assert.Equal([kept], (await RecordsAsync(instance.Editor, RecentUrl, ct)).Select(IdOf));
        Assert.Equal(1, await testDb.CountAsync(
            """SELECT jsonb_array_length("Value" -> 'records')::bigint FROM "UserPreferences" WHERE "Key" = 'recent'""", ct));

        // One stored twice before is one row too, at the time it was last opened.
        await testDb.ExecuteAsync(
            """
            UPDATE "UserPreferences" SET "Value" = jsonb_build_object('records', jsonb_build_array(
                jsonb_build_object('type', 'person', 'id', @id, 'openedAt', '2026-05-02T10:00:00+00:00'),
                jsonb_build_object('type', 'person', 'id', @id, 'openedAt', '2026-05-01T10:00:00+00:00')))
            WHERE "Key" = 'recent'
            """,
            ct,
            ("id", kept.ToString()));
        JsonElement row = Assert.Single(await RecordsAsync(instance.Editor, RecentUrl, ct));
        Assert.Equal(new DateTimeOffset(2026, 5, 2, 10, 0, 0, TimeSpan.Zero), row.GetProperty("openedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Pins_are_the_readers_own()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid duplicate = await instance.PersonAsync("Henry Venthorpe", "male", ct);
        Guid kept = await instance.PersonAsync("Henry James Venthorpe", "male", ct);
        Guid memo = await WebTestClient.CreateAsync(instance.Editor, "/api/memos", new { title = "Who was Ed?" }, ct);
        Guid place = await PlaceAsync(instance, "Ashmere", ct);

        foreach ((string type, Guid id) in new[] { ("person", duplicate), ("memo", memo), ("place", place), ("person", duplicate) })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await PinAsync(instance.Editor, type, id, ct)).StatusCode);
        }

        Assert.Equal([place, memo, duplicate], await PinnedAsync(instance.Editor, ct));
        Assert.Empty(await PinnedAsync(instance.Admin, ct));

        await WebTestClient.AssertRefusedAsync(await PinAsync(instance.Editor, "person", Guid.NewGuid(), ct), HttpStatusCode.NotFound, "record_not_found", ct);
        await WebTestClient.AssertRefusedAsync(await PinAsync(instance.Editor, "place", memo, ct), HttpStatusCode.NotFound, "record_not_found", ct);
        await WebTestClient.AssertRefusedAsync(await PinAsync(instance.Editor, "holding", memo, ct), HttpStatusCode.BadRequest, "invalid_value", ct);
        await WebTestClient.AssertRefusedAsync(await UnpinAsync(instance.Editor, "holding", memo, ct), HttpStatusCode.BadRequest, "invalid_value", ct);
        HttpResponseMessage forged = await WebTestClient.SendAsync(
            instance.Editor, HttpMethod.Delete, $"{PinsUrl}/memo/{memo}", null, withToken: false, ct);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Equal([place, memo, duplicate], await PinnedAsync(instance.Editor, ct));

        // Someone merged is pinned as the one kept: pinning either changes nothing, and unpinning the one kept is enough.
        await WebTestClient.MergePersonAsync(instance.Editor, duplicate, kept, ct);
        Assert.Equal([place, memo, kept], await PinnedAsync(instance.Editor, ct));
        Assert.Equal(HttpStatusCode.NoContent, (await PinAsync(instance.Editor, "person", kept, ct)).StatusCode);
        Assert.Equal([place, memo, kept], await PinnedAsync(instance.Editor, ct));
        Assert.Equal(HttpStatusCode.NoContent, (await UnpinAsync(instance.Editor, "person", kept, ct)).StatusCode);
        Assert.Equal([place, memo], await PinnedAsync(instance.Editor, ct));

        // A deleted record is no pin, so it leaves room for another.
        List<Guid> places = [];
        foreach (int number in Enumerable.Range(1, 48))
        {
            Guid more = await PlaceAsync(instance, $"Ashmere {number}", ct);
            places.Insert(0, more);
            Assert.Equal(HttpStatusCode.NoContent, (await PinAsync(instance.Editor, "place", more, ct)).StatusCode);
        }

        await WebTestClient.AssertRefusedAsync(await PinAsync(instance.Editor, "person", kept, ct), HttpStatusCode.BadRequest, "too_many_pins", ct);
        Assert.Equal(HttpStatusCode.NoContent, (await PinAsync(instance.Editor, "memo", memo, ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(instance.Editor, HttpMethod.Delete, $"/api/memos/{memo}", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PinAsync(instance.Editor, "person", kept, ct)).StatusCode);
        Assert.Equal(places.Prepend(kept).Append(place), await PinnedAsync(instance.Editor, ct));

        using HttpClient relative = await SharedPasswords.SignedInAsync(instance, "viewer", ct);
        Assert.Empty(await PinnedAsync(relative, ct));
        Assert.Empty(await RecordsAsync(relative, RecentUrl, ct));
        Assert.Equal(HttpStatusCode.Forbidden, (await PinAsync(relative, "place", place, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await UnpinAsync(relative, "place", place, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await OpenAsync(relative, "place", place, ct)).StatusCode);
    }

    [Fact]
    public async Task A_pin_the_reader_cannot_read_stays_and_takes_no_room()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        await SetGuestsAsync(instance.Admin, Audience("visible"), ct);
        Guid memo = await WebTestClient.CreateAsync(instance.Editor, "/api/memos", new { title = "Who was Ed?" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, (await PinAsync(instance.Guest, "memo", memo, ct)).StatusCode);
        await SetMemoPrivateAsync(true);

        foreach (int number in Enumerable.Range(1, 50))
        {
            Guid place = await PlaceAsync(instance, $"Ashmere {number}", ct);
            Assert.Equal(HttpStatusCode.NoContent, (await PinAsync(instance.Guest, "place", place, ct)).StatusCode);
        }

        Assert.DoesNotContain(memo, await PinnedAsync(instance.Guest, ct));
        await SetMemoPrivateAsync(false);
        Assert.Equal(memo, (await PinnedAsync(instance.Guest, ct))[^1]);

        async Task SetMemoPrivateAsync(bool isPrivate) =>
            Assert.Equal(
                HttpStatusCode.NoContent,
                (await WebTestClient.SendJsonAsync(
                    instance.Editor, HttpMethod.Put, $"/api/memos/{memo}", new { title = "Who was Ed?", isPrivate }, ct)).StatusCode);
    }

    [Fact]
    public async Task A_shared_password_names_what_its_browser_holds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        (_, Guid source) = await WebTestClient.SaveCitationAsync(
            instance.Editor, new { title = "Harbour register" }, new { locator = "folio 2" }, ct);
        Guid deleted = await WebTestClient.CreateAsync(instance.Editor, "/api/memos", new { title = "Who was Ed?" }, ct);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(instance.Editor, HttpMethod.Delete, $"/api/memos/{deleted}", null, ct)).StatusCode);
        Guid duplicate = await instance.PersonAsync("Henry Venthorpe", "male", ct);
        Guid kept = await instance.PersonAsync("Henry James Venthorpe", "male", ct);
        using HttpClient relative = await SharedPasswords.SignedInAsync(instance, "viewer", ct);

        JsonElement[] named = await NamedAsync(relative, ct, $"source:{source}", $"memo:{deleted}", $"person:{duplicate}");
        Assert.Equal([source, duplicate], named.Select(IdOf));
        Assert.Equal(["Harbour register", "Henry Venthorpe"], named.Select(TitleOf));
        Assert.Equal([source], FromOf(named[0]));

        await WebTestClient.MergePersonAsync(instance.Editor, duplicate, kept, ct);
        named = await NamedAsync(relative, ct, $"person:{duplicate}", $"source:{source}", $"person:{kept}");
        Assert.Equal([kept, source], named.Select(IdOf));
        Assert.Equal("Henry James Venthorpe", TitleOf(named[0]));
        Assert.Equal([duplicate, kept], FromOf(named[0]));

        Assert.Empty(await NamedAsync(relative, ct));
        foreach (string[] refused in new[]
        {
            ["nonsense"], [$"source:{source}", "person:nonsense"], [$"fact:{source}"], [$"{source}"],
            Enumerable.Repeat($"source:{source}", 51).ToArray(),
        })
        {
            await WebTestClient.AssertRefusedAsync(await relative.GetAsync(NamesUrl(refused), ct), HttpStatusCode.BadRequest, "invalid_value", ct);
        }

        using HttpClient anonymous = WebTestClient.Anonymous(instance.Factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(NamesUrl([$"source:{source}"]), ct)).StatusCode);
    }

    private static async Task<Guid> LivingAsync(TestInstance instance, string given, string surname, string born, CancellationToken ct)
    {
        await using AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope();
        TestCreates creates = new(scope.ServiceProvider);
        Guid person = (await creates.PersonAsync(
            instance.Actor,
            new NewPerson($"{given} {surname}", "female", [new NewNamePart("given", given), new NewNamePart("surname", surname)]),
            ct)).PersonId;
        await creates.FactAsync(instance.Actor, new NewFact("birth", [new NewFactParticipant(person, "child")], Date: born), ct);
        return person;
    }

    private static async Task<Guid> PlaceAsync(TestInstance instance, string name, CancellationToken ct)
    {
        await using AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope();
        return (await new TestCreates(scope.ServiceProvider).PlaceAsync(instance.Actor, new NewPlace(name), ct)).PlaceId;
    }

    private static Task<HttpResponseMessage> OpenAsync(HttpClient web, string type, Guid id, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Post, RecentUrl, new { type, id }, ct);

    private static Task<HttpResponseMessage> PinAsync(HttpClient web, string type, Guid id, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"{PinsUrl}/{type}/{id}", null, ct);

    private static Task<HttpResponseMessage> UnpinAsync(HttpClient web, string type, Guid id, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"{PinsUrl}/{type}/{id}", null, ct);

    private static async Task<Guid[]> PinnedAsync(HttpClient web, CancellationToken ct) =>
        [.. (await RecordsAsync(web, PinsUrl, ct)).Select(IdOf)];

    private static Task<JsonElement[]> NamedAsync(HttpClient web, CancellationToken ct, params string[] records) =>
        RecordsAsync(web, NamesUrl(records), ct);

    private static string NamesUrl(string[] records) =>
        "/api/home/records?" + string.Join('&', records.Select(r => $"record={Uri.EscapeDataString(r)}"));

    private static async Task<JsonElement[]> RecordsAsync(HttpClient web, string url, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("records").EnumerateArray()];

    private static Guid[] FromOf(JsonElement record) => [.. record.GetProperty("from").EnumerateArray().Select(id => id.GetGuid())];
}
