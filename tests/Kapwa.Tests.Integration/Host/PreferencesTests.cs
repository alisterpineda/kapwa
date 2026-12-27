using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;
using Kapwa.Tests.Integration.Support;

using Microsoft.Extensions.DependencyInjection;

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

    [Fact]
    public async Task A_user_is_suggested_the_living_people_who_have_every_word_of_their_name()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid moss = await instance.PersonAsync("Clara Moss", "female", ct);
        Guid clara = await instance.PersonAsync("Clara Whitfield", "female", ct);
        Guid anne = await instance.PersonAsync("Clara Anne Whitfield", "female", ct);
        Guid mother = await instance.PersonAsync("Amina Diallo", "female", ct);
        Guid dead = await instance.PersonAsync("Clara Whitfield", "female", ct);
        await instance.PersonAsync("Clarabel Whitfield", "female", ct);
        Guid reed = await instance.PersonAsync("Clara Reed", "female", ct);
        Guid cora = await instance.PersonAsync("Cora Field", "female", ct);
        await instance.PersonAsync("Anne-Marie Whitfield", "female", ct);
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            PersonEditService people = services.GetRequiredService<PersonEditService>();
            await people.AddNameAsync(instance.Actor, moss, new NewPersonName("Whitfield, Clara"), ct);
            await people.AddNameAsync(instance.Actor, reed, new NewPersonName("Rosa Whitfield"), ct);
            TestCreates creates = new(services);
            await creates.FactAsync(instance.Actor, new NewFact("birth", [new NewFactParticipant(clara, "child")], Date: "1990"), ct);
            await creates.FactAsync(instance.Actor, new NewFact("death", [new NewFactParticipant(dead, "subject")], Date: "1931"), ct);
            await creates.RelationshipAsync(instance.Actor, new NewRelationship(mother, clara), ct);
            await TestWrites.RunAsync(
                services,
                instance.Actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync(new("Baptism register"), token);
                    Guid citation = await writes.CreateCitationAsync(source, new CitationValues("p. 4", null, null, null, false), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Clara Whitfield", null, null, cora, token);
                },
                ct);
        }

        await NameAccountAsync(instance, instance.Editor, "Clara Whitfield", ct);

        JsonElement suggestion = await SuggestionAsync(instance.Editor, ct);
        Assert.Equal(3, suggestion.GetProperty("total").GetInt32());
        Assert.Equal([moss, clara, anne], SuggestedIds(suggestion));
        JsonElement second = suggestion.GetProperty("people")[1];
        Assert.Equal("Clara Whitfield", second.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("female", second.GetProperty("sex").GetString());
        Assert.Equal("living", second.GetProperty("lifeStatus").GetProperty("status").GetString());
        Assert.Equal("1990", second.GetProperty("life").GetProperty("birth").GetProperty("normalized").GetString());
        Assert.Equal(mother, Assert.Single(second.GetProperty("parents").EnumerateArray()).GetProperty("personId").GetGuid());

        // Whom anyone has chosen changes nothing.
        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Admin, clara, ct)).StatusCode);
        Assert.Equal(suggestion.GetRawText(), (await SuggestionAsync(instance.Editor, ct)).GetRawText());
        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Editor, anne, ct)).StatusCode);
        Assert.Equal(suggestion.GetRawText(), (await SuggestionAsync(instance.Editor, ct)).GetRawText());

        foreach (string name in new[] { "Clara", "Clara .", "- -", "Clara Clara", "Anne-Marie", "Anne-Marie ." })
        {
            await NameAccountAsync(instance, instance.Editor, name, ct);
            Assert.Equal(JsonValueKind.Null, (await SuggestionAsync(instance.Editor, ct)).ValueKind);
        }
    }

    [Fact]
    public async Task At_most_twenty_people_are_suggested_and_all_are_counted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        for (int i = 0; i < 21; i++)
        {
            await instance.PersonAsync("Clara Whitfield", "female", ct);
        }

        await NameAccountAsync(instance, instance.Editor, "Clara Whitfield", ct);

        JsonElement suggestion = await SuggestionAsync(instance.Editor, ct);
        Assert.Equal(21, suggestion.GetProperty("total").GetInt32());
        Assert.Equal(20, suggestion.GetProperty("people").GetArrayLength());
    }

    [Fact]
    public async Task A_reader_from_whom_living_people_are_hidden_is_suggested_nobody()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid person = await instance.PersonAsync("Clara Whitfield", "female", ct);
        await NameAccountAsync(instance, instance.Guest, "Clara Whitfield", ct);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(instance.Admin, Audience("visible"), Audience("masked"), ct)).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await SuggestionAsync(instance.Guest, ct)).ValueKind);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(instance.Admin, Audience("visible"), Audience("visible"), ct)).StatusCode);
        JsonElement suggestion = await SuggestionAsync(instance.Guest, ct);
        Assert.Equal([person], SuggestedIds(suggestion));
        Assert.Equal(JsonValueKind.Null, suggestion.GetProperty("people")[0].GetProperty("lifeStatus").ValueKind);

        await SharedPasswords.AddAsync(instance.Admin, "Archive friends", "quiet harbor stone", "viewer", ct);
        using HttpClient relative = WebTestClient.Anonymous(instance.Factory);
        Assert.Equal(HttpStatusCode.NoContent, (await SharedPasswords.SignInAsync(relative, "quiet harbor stone", ct)).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await SuggestionAsync(relative, ct)).ValueKind);
    }

    [Fact]
    public async Task The_home_page_asks_who_the_user_is_until_they_choose_or_close_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        TestDb testDb = new(instance.ConnectionString);
        Guid clara = await instance.PersonAsync("Clara Whitfield", "female", ct);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(instance.Admin, Audience("visible"), Audience("visible"), ct)).StatusCode);
        foreach (HttpClient web in new[] { instance.Editor, instance.Admin, instance.Guest })
        {
            await NameAccountAsync(instance, web, "Clara Whitfield", ct);
            Assert.True(await AsksOnHomeAsync(web, ct));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await CloseHomeCardAsync(instance.Editor, ct)).StatusCode);

        using HttpClient elsewhere = await WebTestClient.SignedInAsync(instance.Factory, await UserIdAsync(instance.Editor, ct));
        foreach (HttpClient web in new[] { instance.Editor, elsewhere })
        {
            Assert.False(await AsksOnHomeAsync(web, ct));
            Assert.Equal([clara], SuggestedIds(await SuggestionAsync(web, ct)));
            Assert.Equal(JsonValueKind.Null, (await ChosenAsync(web, ct)).ValueKind);
        }

        Assert.True(await AsksOnHomeAsync(instance.Admin, ct));

        foreach (Guid? choice in new Guid?[] { clara, null })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(instance.Admin, choice, ct)).StatusCode);
            Assert.False(await AsksOnHomeAsync(instance.Admin, ct));
            Assert.Equal([clara], SuggestedIds(await SuggestionAsync(instance.Admin, ct)));
        }

        // A choice stored without saying whether the card is over, of a person since deleted.
        Guid deleted = await instance.PersonAsync("Ana Cruz", "female", ct);
        (_, User user) = await TestTokens.MintAsync(instance.Factory, role: UserRole.Editor);
        using HttpClient earlier = await WebTestClient.SignedInAsync(instance.Factory, user.Id);
        await NameAccountAsync(instance, earlier, "Clara Whitfield", ct);
        await testDb.ExecuteAsync(
            """INSERT INTO "UserPreferences" ("UserId", "Key", "Value") VALUES (@id, 'self', @value::jsonb)""",
            ct,
            ("id", user.Id),
            ("value", JsonSerializer.Serialize(new { personId = deleted })));
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(instance.Editor, HttpMethod.Delete, $"/api/persons/{deleted}", null, ct)).StatusCode);

        Assert.Equal(JsonValueKind.Null, (await ChosenAsync(earlier, ct)).ValueKind);
        Assert.False(await AsksOnHomeAsync(earlier, ct));
        Assert.Equal([clara], SuggestedIds(await SuggestionAsync(earlier, ct)));
        Assert.Equal(HttpStatusCode.NoContent, (await ChooseAsync(earlier, null, ct)).StatusCode);
        Assert.False(await AsksOnHomeAsync(earlier, ct));

        // A choice cleared before the card was there has been made all the same.
        (_, User cleared) = await TestTokens.MintAsync(instance.Factory, role: UserRole.Editor);
        using HttpClient clearedEarlier = await WebTestClient.SignedInAsync(instance.Factory, cleared.Id);
        await NameAccountAsync(instance, clearedEarlier, "Clara Whitfield", ct);
        Assert.True(await AsksOnHomeAsync(clearedEarlier, ct));
        await testDb.ExecuteAsync(
            """INSERT INTO "UserPreferences" ("UserId", "Key", "Value") VALUES (@id, 'self', '{"personId":null}'::jsonb)""", ct, ("id", cleared.Id));
        Assert.False(await AsksOnHomeAsync(clearedEarlier, ct));

        HttpResponseMessage forged = await WebTestClient.SendAsync(
            instance.Guest, HttpMethod.Post, "/api/preferences/self/close-home-card", null, withToken: false, ct);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.True(await AsksOnHomeAsync(instance.Guest, ct));

        await NameAccountAsync(instance, instance.Guest, "Rosa Molina", ct);
        Assert.False(await AsksOnHomeAsync(instance.Guest, ct));

        await SharedPasswords.AddAsync(instance.Admin, "Archive friends", "quiet harbor stone", "viewer", ct);
        using HttpClient relative = WebTestClient.Anonymous(instance.Factory);
        Assert.Equal(HttpStatusCode.NoContent, (await SharedPasswords.SignInAsync(relative, "quiet harbor stone", ct)).StatusCode);
        long rows = await testDb.CountAsync("""SELECT count(*) FROM "UserPreferences" """, ct);
        Assert.False(await AsksOnHomeAsync(relative, ct));
        Assert.Equal(HttpStatusCode.Forbidden, (await CloseHomeCardAsync(relative, ct)).StatusCode);
        Assert.Equal(rows, await testDb.CountAsync("""SELECT count(*) FROM "UserPreferences" """, ct));
    }

    // Gives the signed-in user the full name their identity provider would have sent.
    private static async Task NameAccountAsync(TestInstance instance, HttpClient web, string fullName, CancellationToken ct)
    {
        Guid userId = await UserIdAsync(web, ct);
        await new TestDb(instance.ConnectionString).ExecuteAsync(
            """UPDATE "Users" SET "FullName" = @name WHERE "Id" = @id""", ct, ("name", fullName), ("id", userId));
    }

    private static async Task<Guid> UserIdAsync(HttpClient web, CancellationToken ct) =>
        (await WebTestClient.GetOkAsync(web, "/api/auth/me", ct)).GetProperty("userId").GetGuid();

    private static async Task<bool> AsksOnHomeAsync(HttpClient web, CancellationToken ct) =>
        (await WebTestClient.GetOkAsync(web, "/api/preferences", ct)).GetProperty("self").GetProperty("asksOnHome").GetBoolean();

    private static Task<HttpResponseMessage> CloseHomeCardAsync(HttpClient web, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/preferences/self/close-home-card", null, ct);

    private static async Task<JsonElement> SuggestionAsync(HttpClient web, CancellationToken ct) =>
        (await WebTestClient.GetOkAsync(web, "/api/preferences", ct)).GetProperty("self").GetProperty("suggestion");

    private static Guid[] SuggestedIds(JsonElement suggestion) =>
        [.. suggestion.GetProperty("people").EnumerateArray().Select(h => h.GetProperty("id").GetGuid())];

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
