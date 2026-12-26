using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Tests.Integration.Support;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class PreferencesTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_user_says_who_they_are_and_only_they_are_told()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        TestDb testDb = new(instance.ConnectionString);
        Guid person = await instance.PersonAsync("Ana Cruz", "female", ct);
        await SetPublicAsync(instance.Admin, Audience("masked"), ct);

        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Guest, person, ct)).StatusCode);

        JsonElement chosen = await ChosenAsync(instance.Guest, ct);
        Assert.Equal(person, chosen.GetProperty("personId").GetGuid());
        Assert.Equal("Ana Cruz", chosen.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(person, await SessionPersonIdAsync(instance.Guest, ct));
        Assert.Equal(JsonValueKind.Null, (await ChosenAsync(instance.Editor, ct)).ValueKind);
        Assert.Null(await SessionPersonIdAsync(instance.Editor, ct));

        HttpResponseMessage unknown = await ChooseAsync(instance.Editor, Guid.NewGuid(), ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("record_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "UserPreferences" """, ct));

        HttpResponseMessage forged = await WebTestClient.SendAsync(
            instance.Guest, HttpMethod.Put, "/api/preferences/self", JsonContent.Create(new { personId = (Guid?)null }), withToken: false, ct);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Equal(person, await SessionPersonIdAsync(instance.Guest, ct));

        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Guest, null, ct)).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ChosenAsync(instance.Guest, ct)).ValueKind);
        Assert.Null(await SessionPersonIdAsync(instance.Guest, ct));

        using HttpClient anonymous = WebTestClient.Anonymous(instance.Factory);
        foreach (bool publicAccess in new[] { false, true })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(instance.Admin, HttpMethod.Put, "/api/admin/access", new { publicAccess }, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/preferences", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync("/api/preferences/self", new { personId = person }, ct)).StatusCode);
        }
    }

    [Fact]
    public async Task The_choice_follows_a_merge_and_ends_with_a_deletion()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid duplicate = await instance.PersonAsync("Ana Cruz", "female", ct);
        Guid kept = await instance.PersonAsync("Ana Santos Cruz", "female", ct);
        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Guest, duplicate, ct)).StatusCode);

        JsonElement preview = await WebTestClient.GetOkAsync(instance.Editor, $"/api/persons/{duplicate}/merge-preview?into={kept}", ct);
        HttpResponseMessage merged = await WebTestClient.SendJsonAsync(
            instance.Editor,
            HttpMethod.Post,
            $"/api/persons/{duplicate}/merge",
            new { intoPersonId = kept, fingerprint = preview.GetProperty("fingerprint").GetString() },
            ct);
        Assert.Equal(HttpStatusCode.NoContent, merged.StatusCode);

        Assert.Equal(kept, (await ChosenAsync(instance.Guest, ct)).GetProperty("personId").GetGuid());
        Assert.Equal(kept, await SessionPersonIdAsync(instance.Guest, ct));

        // A merged person's ID chooses the person kept.
        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Editor, duplicate, ct)).StatusCode);
        Assert.Equal(kept, await SessionPersonIdAsync(instance.Editor, ct));

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(instance.Editor, HttpMethod.Delete, $"/api/persons/{kept}", null, ct)).StatusCode);

        Assert.Equal(JsonValueKind.Null, (await ChosenAsync(instance.Guest, ct)).ValueKind);
        Assert.Null(await SessionPersonIdAsync(instance.Guest, ct));
    }

    [Fact]
    public async Task A_guest_reads_their_own_living_person_by_the_masked_name()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid person = await instance.PersonAsync("Ana Cruz", "female", ct);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(instance.Admin, Audience("visible"), Audience("masked"), ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Guest, person, ct)).StatusCode);

        JsonElement chosen = await ChosenAsync(instance.Guest, ct);
        Assert.Equal(person, chosen.GetProperty("personId").GetGuid());
        Assert.StartsWith("Living", chosen.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(JsonValueKind.Null, chosen.GetProperty("life").ValueKind);
    }

    [Fact]
    public async Task A_shared_password_session_is_answered_for_the_person_its_browser_sends()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        TestDb testDb = new(instance.ConnectionString);
        Guid first = await instance.PersonAsync("Ana Cruz", "female", ct);
        Guid second = await instance.PersonAsync("Ana Santos Cruz", "female", ct);
        await SharedPasswords.AddAsync(instance.Admin, "Archive friends", "quiet harbor stone", "viewer", ct);
        await SharedPasswords.AddAsync(instance.Admin, "Cousins", "mango river lantern", "guest", ct);
        using HttpClient relative = WebTestClient.Anonymous(instance.Factory);
        using HttpClient cousin = WebTestClient.Anonymous(instance.Factory);
        Assert.Equal(HttpStatusCode.NoContent, (await SharedPasswords.SignInAsync(relative, "quiet harbor stone", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SharedPasswords.SignInAsync(cousin, "mango river lantern", ct)).StatusCode);

        Assert.Equal(first, await SessionPersonIdAsync(relative, ct, first.ToString()));
        JsonElement sent = await ChosenAsync(relative, ct, first.ToString());
        Assert.Equal(first, sent.GetProperty("personId").GetGuid());
        Assert.Equal("Ana Cruz", sent.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        foreach (string? damaged in new[] { null, "nonsense" })
        {
            Assert.Null(await SessionPersonIdAsync(relative, ct, damaged));
            Assert.Equal(JsonValueKind.Null, (await ChosenAsync(relative, ct, damaged)).ValueKind);
        }

        JsonElement preview = await WebTestClient.GetOkAsync(instance.Editor, $"/api/persons/{first}/merge-preview?into={second}", ct);
        HttpResponseMessage merged = await WebTestClient.SendJsonAsync(
            instance.Editor,
            HttpMethod.Post,
            $"/api/persons/{first}/merge",
            new { intoPersonId = second, fingerprint = preview.GetProperty("fingerprint").GetString() },
            ct);
        Assert.Equal(HttpStatusCode.NoContent, merged.StatusCode);
        Assert.Equal(second, await SessionPersonIdAsync(relative, ct, first.ToString()));
        Assert.Equal(second, (await ChosenAsync(relative, ct, first.ToString())).GetProperty("personId").GetGuid());

        Assert.Equal(HttpStatusCode.Forbidden, (await ChooseAsync(relative, second, ct)).StatusCode);
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "UserPreferences" """, ct));

        // An account is answered for its stored choice, whatever it sends.
        Assert.Null(await SessionPersonIdAsync(instance.Editor, ct, second.ToString()));
        Assert.Equal(JsonValueKind.Null, (await ChosenAsync(instance.Editor, ct, second.ToString())).ValueKind);

        // A guest's shared password session is told no more of the person than a guest's account is.
        JsonElement masked = await ChosenAsync(cousin, ct, second.ToString());
        Assert.StartsWith("Living", masked.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Guest, second, ct)).StatusCode);
        Assert.Equal((await ChosenAsync(instance.Guest, ct)).GetRawText(), masked.GetRawText());
    }

    private static Task<HttpResponseMessage> ChooseAsync(HttpClient web, Guid? personId, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, "/api/preferences/self", new { personId }, ct);

    private static async Task<JsonElement> ChosenAsync(HttpClient web, CancellationToken ct, string? sent = null) =>
        (await WebTestClient.GetOkAsync(web, "/api/preferences" + Sent(sent), ct)).GetProperty("self").GetProperty("person");

    private static async Task<Guid?> SessionPersonIdAsync(HttpClient web, CancellationToken ct, string? sent = null)
    {
        JsonElement personId = (await WebTestClient.GetOkAsync(web, "/api/auth/me" + Sent(sent), ct)).GetProperty("personId");
        return personId.ValueKind == JsonValueKind.Null ? null : personId.GetGuid();
    }

    // What a browser sends of the choice it keeps.
    private static string Sent(string? personId) => personId is null ? "" : $"?personId={personId}";
}
