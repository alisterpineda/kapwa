using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class PersonWriteTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_signed_in_user_creates_a_person_and_a_request_without_the_token_or_a_session_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        var ana = new
        {
            nameAsWritten = "Ana Reyes",
            sex = "female",
            nameParts = new[] { new { type = "given", value = "Ana" }, new { type = "paternal_surname", value = "Reyes" } },
        };
        HttpResponseMessage created = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/persons", ana, ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Guid id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Assert.Equal("female", person.GetProperty("sex").GetString());
        JsonElement name = Assert.Single(person.GetProperty("names").EnumerateArray());
        Assert.Equal("Ana Reyes", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        JsonElement[] parts = name.GetProperty("parts").EnumerateArray().ToArray();
        Assert.Equal(["given", "paternal_surname"], parts.Select(p => p.GetProperty("type").GetString()));
        Assert.Equal(["Ana", "Reyes"], parts.Select(p => p.GetProperty("untrusted").GetProperty("value").GetString()));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            List<AuditEntry> rows = await db.AuditEntries.ToListAsync(ct);
            Assert.NotEmpty(rows);
            Assert.Single(rows.Select(r => r.BatchId).Distinct());
            Assert.All(rows, r => Assert.Equal("web", r.ClientId));
        }

        using HttpRequestMessage noToken = new(HttpMethod.Post, "/api/persons") { Content = JsonContent.Create(ana) };
        HttpResponseMessage withoutToken = await web.SendAsync(noToken, ct);
        Assert.Equal(HttpStatusCode.BadRequest, withoutToken.StatusCode);
        Assert.Equal("antiforgery_failed", (await withoutToken.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/persons", ana, ct)).StatusCode);

        HttpResponseMessage robot = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/persons", new { nameAsWritten = "Robot", sex = "robot" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, robot.StatusCode);
        Assert.False(string.IsNullOrEmpty((await robot.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString()));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Persons.CountAsync(ct));
        }
    }

    [Fact]
    public async Task A_person_s_details_take_no_photo_and_the_photo_choices_route_is_gone()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid person = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Ana Reyes", sex = "female" }, ct);
        Guid naming = await TestMedia.LoadCitationAsync(client, ct);
        Assert.Equal(HttpStatusCode.OK, (await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/citations/{naming}/names", new { nameAsWritten = "Ana", personId = person }, ct)).StatusCode);
        Guid image = await TestMedia.UploadToCitationAsync(web, naming, TestImages.Png(16), ct);

        HttpResponseMessage put = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/persons/{person}", new { sex = "male", portraitMediaId = image }, ct);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/persons/{person}", ct);
        Assert.Equal("male", read.GetProperty("sex").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"/api/persons/{person}/images", ct)).StatusCode);
    }

    [Fact]
    public async Task A_persons_facts_of_one_type_are_reordered_and_any_other_list_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<HttpResponseMessage> OrderAsync(Guid personId, params Guid[] factIds) =>
            await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/persons/{personId}/fact-order", new { factIds }, ct);
        async Task<long> AuditCountAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.LongCountAsync(ct);
        }

        async Task<Guid> AddFactAsync(string type, string date, Guid personId, string role, int order)
        {
            JsonElement made = await McpTestClient.CallOkAsync(client, "create_fact", $$$"""
                {"type": "{{{type}}}", "date": "{{{date}}}", "order": {{{order}}}, "participants": [{"personId": "{{{personId}}}", "role": "{{{role}}}"}]}
                """, ct);
            return made.GetProperty("factId").GetGuid();
        }

        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);
        Guid child = await McpTestClient.CreatePersonAsync(client, "Vicente Reyes", ct);
        Guid first = await AddFactAsync("birth", "abt 1891", ana, "child", 0);
        Guid second = await AddFactAsync("birth", "abt 1889", ana, "child", 1);
        Guid baptism = await AddFactAsync("baptism", "1891", ana, "child", 0);

        // Ana is a parent in her child's birth: it is the child's fact, not hers, even where she is also on it in another role.
        Guid childBirth = await AddFactAsync("birth", "1920", child, "child", 0);
        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            db.FactParticipants.Add(new FactParticipant { FactId = childBirth, PersonId = ana, Role = Vocabulary.Parent });
            db.FactParticipants.Add(new FactParticipant { FactId = childBirth, PersonId = ana, Role = Vocabulary.Child });
            await db.SaveChangesAsync(ct);
        }

        async Task<(Guid Id, int Order)[]> BirthsAsync(Guid personId) =>
            (await WebTestClient.GetOkAsync(web, $"/api/persons/{personId}", ct)).GetProperty("facts").EnumerateArray()
                .Where(f => f.GetProperty("type").GetString() == "birth")
                .Select(f => (f.GetProperty("id").GetGuid(), f.GetProperty("order").GetInt32()))
                .ToArray();

        Assert.Equal(HttpStatusCode.NoContent, (await OrderAsync(ana, second, first)).StatusCode);
        (Guid Id, int Order)[] births = await BirthsAsync(ana);
        Assert.Equal([(second, 0), (first, 1)], births.Where(b => b.Id != childBirth));
        Assert.Equal([(childBirth, 0)], await BirthsAsync(child));

        long audits = await AuditCountAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await OrderAsync(ana, second, first)).StatusCode);
        Assert.Equal(audits, await AuditCountAsync());

        foreach (Guid[] refused in new Guid[][] { [second], [second, first, baptism], [second, second], [second, first, childBirth], [] })
        {
            HttpResponseMessage response = await OrderAsync(ana, refused);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_value", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        Assert.Equal(HttpStatusCode.NotFound, (await OrderAsync(Guid.NewGuid(), second, first)).StatusCode);
    }

    [Fact]
    public async Task A_persons_details_and_names_are_edited_and_the_only_name_cannot_be_removed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body) => await WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task<long> AuditCountAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.LongCountAsync(ct);
        }

        HttpResponseMessage created = await SendAsync(HttpMethod.Post, "/api/persons", new { nameAsWritten = "Ana Reyes", sex = "male" });
        Guid id = (await BodyAsync(created)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/persons/{id}", new { sex = "female" })).StatusCode);
        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Assert.Equal("female", person.GetProperty("sex").GetString());
        Assert.Equal(JsonValueKind.Null, person.GetProperty("untrusted").GetProperty("notes").ValueKind);
        Guid first = person.GetProperty("names")[0].GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/persons/{id}", new { sex = "female", notes = "Two Ana Reyes in the parish" })).StatusCode);
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Assert.Equal("Two Ana Reyes in the parish", person.GetProperty("untrusted").GetProperty("notes").GetString());
        HttpResponseMessage tooLong = await SendAsync(HttpMethod.Put, $"/api/persons/{id}", new { sex = "female", notes = new string('x', 65537) });
        Assert.Equal("invalid_text", (await BodyAsync(tooLong)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/persons/{id}", new { sex = "female" })).StatusCode);
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Assert.Equal(JsonValueKind.Null, person.GetProperty("untrusted").GetProperty("notes").ValueKind);

        HttpResponseMessage added = await SendAsync(HttpMethod.Post, $"/api/persons/{id}/names",
            new { nameAsWritten = "Anita Cruz", nameParts = new[] { new { type = "nickname", value = "Anita" } } });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Guid second = (await BodyAsync(added)).GetProperty("id").GetGuid();
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        JsonElement[] names = person.GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal([first, second], names.Select(n => n.GetProperty("id").GetGuid()));
        Assert.Equal(1, names[1].GetProperty("order").GetInt32());
        string[] sortKeys = names.Select(n => n.GetProperty("sortKey").GetString()!).ToArray();

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/persons/{id}/name-order", new { nameIds = new[] { second, first } })).StatusCode);
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        names = person.GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal([second, first], names.Select(n => n.GetProperty("id").GetGuid()));
        Assert.Equal([sortKeys[1], sortKeys[0]], names.Select(n => n.GetProperty("sortKey").GetString()));

        long audits = await AuditCountAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/persons/{id}/name-order", new { nameIds = new[] { second, first } })).StatusCode);
        Assert.Equal(audits, await AuditCountAsync());

        HttpResponseMessage foreign = await SendAsync(HttpMethod.Post, "/api/persons", new { nameAsWritten = "Other Person" });
        Guid otherId = (await BodyAsync(foreign)).GetProperty("id").GetGuid();
        Guid otherName = (await WebTestClient.GetOkAsync(web, $"/api/persons/{otherId}", ct)).GetProperty("names")[0].GetProperty("id").GetGuid();
        HttpResponseMessage crossed = await SendAsync(HttpMethod.Put, $"/api/persons/{id}/name-order", new { nameIds = new[] { second, otherName } });
        Assert.Equal(HttpStatusCode.BadRequest, crossed.StatusCode);
        Assert.Equal("invalid_value", (await BodyAsync(crossed)).GetProperty("code").GetString());

        var parts = new[]
        {
            new { type = "given", value = "Ana" },
            new { type = "paternal_surname", value = "Reyes" },
            new { type = "maternal_surname", value = "Cruz" },
        };
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/person-names/{first}", new { nameAsWritten = "Ana Reyes Cruz", nameParts = parts })).StatusCode);
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        JsonElement edited = person.GetProperty("names").EnumerateArray().Single(n => n.GetProperty("id").GetGuid() == first);
        Assert.Equal(["given", "paternal_surname", "maternal_surname"], edited.GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("type").GetString()));
        Assert.StartsWith("reyes cruz", edited.GetProperty("sortKey").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/person-names/{second}", null)).StatusCode);
        person = await WebTestClient.GetOkAsync(web, $"/api/persons/{id}", ct);
        Assert.Single(person.GetProperty("names").EnumerateArray());

        HttpResponseMessage last = await SendAsync(HttpMethod.Delete, $"/api/person-names/{first}", null);
        Assert.Equal(HttpStatusCode.BadRequest, last.StatusCode);
        Assert.Equal("name_required", (await BodyAsync(last)).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Put, $"/api/persons/{Guid.NewGuid()}", new { sex = "male" })).StatusCode);
    }

    [Fact]
    public async Task A_persons_external_IDs_are_added_changed_and_removed_and_search_finds_who_carries_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body) => await WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task<Guid> CreateAsync(string name) =>
            (await BodyAsync(await SendAsync(HttpMethod.Post, "/api/persons", new { nameAsWritten = name }))).GetProperty("id").GetGuid();
        async Task<string[]> HoldersAsync(string value) =>
            [.. (await WebTestClient.GetOkAsync(web, $"/api/search?kind=person&externalIdSystem=familysearch&externalId={value}", ct))
                .GetProperty("results").EnumerateArray().Select(h => h.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()!)];

        Guid ana = await CreateAsync("Ana Reyes");
        Guid juan = await CreateAsync("Juan Cruz");

        HttpResponseMessage added = await SendAsync(HttpMethod.Post, $"/api/persons/{ana}/external-ids", new { system = "familysearch", value = "LZ6M-QX4" });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Guid externalIdId = (await BodyAsync(added)).GetProperty("id").GetGuid();
        JsonElement listed = Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/persons/{ana}", ct)).GetProperty("externalIds").EnumerateArray());
        Assert.Equal(externalIdId, listed.GetProperty("id").GetGuid());
        Assert.Equal("LZ6M-QX4", listed.GetProperty("untrusted").GetProperty("value").GetString());
        Assert.Equal(["Ana Reyes"], await HoldersAsync("LZ6M-QX4"));
        Assert.Empty(await HoldersAsync("NONE-000"));

        HttpResponseMessage link = await SendAsync(HttpMethod.Post, $"/api/persons/{juan}/external-ids", new { system = "familysearch", value = "https://www.familysearch.org/tree/person/details/G4K2-8PN" });
        Assert.Equal(HttpStatusCode.BadRequest, link.StatusCode);
        Assert.Equal("invalid_value", (await BodyAsync(link)).GetProperty("code").GetString());

        HttpResponseMessage twice = await SendAsync(HttpMethod.Post, $"/api/persons/{ana}/external-ids", new { system = "familysearch", value = "LZ6M-QX4" });
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal("external_id_exists", (await BodyAsync(twice)).GetProperty("code").GetString());

        HttpResponseMessage shared = await SendAsync(HttpMethod.Post, $"/api/persons/{juan}/external-ids", new { system = "familysearch", value = "LZ6M-QX4" });
        Assert.Equal(HttpStatusCode.OK, shared.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/external-ids/{externalIdId}", new { system = "familysearch", value = "G4K2-8PN" })).StatusCode);
        Assert.Equal(["Ana Reyes"], await HoldersAsync("G4K2-8PN"));
        Assert.Equal(["Juan Cruz"], await HoldersAsync("LZ6M-QX4"));

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/external-ids/{externalIdId}", null)).StatusCode);
        Assert.Empty((await WebTestClient.GetOkAsync(web, $"/api/persons/{ana}", ct)).GetProperty("externalIds").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/external-ids/{externalIdId}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"/api/persons/{Guid.NewGuid()}/external-ids", new { system = "familysearch", value = "NEW1-234" })).StatusCode);
    }
}