using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class SearchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Search_finds_a_source_file_by_its_name_with_its_source_and_repository()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement source = citation.GetProperty("source");
        Guid sourceId = source.GetProperty("id").GetGuid();
        Guid holdingId = Assert.Single(source.GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid();
        Guid mediaId = await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, "%PDF-1.7 burials"u8.ToArray(), "register.pdf", ct, name: "Burial index");

        JsonElement found = await McpTestClient.SearchAsync(client, """{"kind": "file", "query": "burial"}""", ct);

        JsonElement hit = Assert.Single(found.GetProperty("results").EnumerateArray());
        Assert.Equal(mediaId, hit.GetProperty("id").GetGuid());
        Assert.Equal(sourceId, hit.GetProperty("sourceId").GetGuid());
        Assert.Equal("application/pdf", hit.GetProperty("contentType").GetString());
        JsonElement untrusted = hit.GetProperty("untrusted");
        Assert.Equal("Burial index", untrusted.GetProperty("nameAsWritten").GetString());
        Assert.Equal("register.pdf", untrusted.GetProperty("originalFileName").GetString());
        Assert.Equal("Register", untrusted.GetProperty("sourceTitle").GetString());
        Assert.Equal(["Register Archive"], untrusted.GetProperty("repositoryNames").EnumerateArray().Select(r => r.GetString()).ToArray());
        Assert.Single(hit.GetProperty("repositoryIds").EnumerateArray());

        McpClientTool tool = Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == "search");
        foreach (string term in new[] { "source files", "contentType", "byteSize", "sourceId", "repositoryIds", "repositoryNames" })
        {
            Assert.Contains(term, tool.Description);
        }
    }

    [Fact]
    public async Task Search_finds_persons_places_and_sources_by_name_ignoring_case_and_accents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid jose = await McpTestClient.CreatePersonAsync(client, "José Cabanura", ct);
        Guid josefa = await McpTestClient.CreatePersonAsync(client, "Josefa Molmisa", ct);
        Guid anaLuz = await McpTestClient.CreatePersonAsync(client, "Ana_Luz 100%", ct);

        Task<Guid> CreatePlaceAsync(string name, Guid? parent = null) =>
            McpTestClient.CreatePlaceAsync(client, name, parent, ct);

        Guid philippines = await CreatePlaceAsync("Philippines");
        await CreatePlaceAsync("Maribojoc");
        Guid cebu = await CreatePlaceAsync("Cebú", philippines);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            $$$"""
            {
              "source": {"title": "Maribojoc Church. Religious Marriage Records"},
              "citation": {"locator": "no. 1"},
              "names": [{"ref": "a", "nameAsWritten": "Ana"}]
            }
            """,
            ct);
        Guid sourceId = bundle.GetProperty("sourceId").GetGuid();

        async Task<JsonElement> SearchAsync(McpClient who, string kind, string query, string extra = "") =>
            await McpTestClient.SearchAsync(who, $$$"""{"kind": "{{{kind}}}", "query": {{{JsonSerializer.Serialize(query)}}}{{{extra}}}}""",
                ct);

        static Guid[] Ids(JsonElement result) =>
            result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();

        JsonElement joses = await SearchAsync(client, "person", "JOSE");
        Assert.Equal("person", joses.GetProperty("kind").GetString());
        Assert.Equal([jose, josefa], Ids(joses));
        Assert.False(joses.GetProperty("truncated").GetBoolean());
        Assert.Equal("José Cabanura", joses.GetProperty("results")[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        Assert.Equal([jose], Ids(await SearchAsync(client, "person", "cabañura")));

        JsonElement places = await SearchAsync(client, "place", "cebu");
        Assert.Equal([cebu], Ids(places));
        Assert.Equal(philippines, places.GetProperty("results")[0].GetProperty("parentPlaceId").GetGuid());
        Assert.Equal("Cebú", places.GetProperty("results")[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        Assert.Equal([sourceId], Ids(await SearchAsync(client, "source", "marriage")));
        Assert.Empty(Ids(await SearchAsync(client, "person", "maribojoc")));
        Assert.Equal([anaLuz], Ids(await SearchAsync(client, "person", "%")));
        Assert.Equal([anaLuz], Ids(await SearchAsync(client, "person", "_")));

        JsonElement limited = await SearchAsync(client, "person", "jose", ", \"limit\": 1");
        Assert.Single(Ids(limited));
        Assert.True(limited.GetProperty("truncated").GetBoolean());

        async Task AssertRefusedAsync(string kind, string query, string code, string extra = "") =>
            await McpTestClient.AssertSearchRefusedAsync(client, $$$"""{"kind": "{{{kind}}}", "query": {{{JsonSerializer.Serialize(query)}}}{{{extra}}}}""",
                code,
                ct);

        await AssertRefusedAsync("person", "   ", "invalid_query");
        await AssertRefusedAsync("person", "jo\0se", "invalid_query");
        await AssertRefusedAsync("fact", "jose", "invalid_value");
        await AssertRefusedAsync("person", "jose", "invalid_value", ", \"limit\": 51");
        await AssertRefusedAsync("person", "jose", "invalid_value", ", \"limit\": 0");
    }

    [Fact]
    public async Task Search_finds_a_citation_by_its_source_title_or_names_and_by_a_copy_s_link()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        async Task<JsonElement> LoadAsync(string title, string locator, string url, string name) =>
            await McpTestClient.CallOkAsync(
                client,
                "add_citation",
                $$$"""
                {
                  "source": {"title": "{{{title}}}"},
                  "citation": {"locator": "{{{locator}}}", "repositories": [{"repositoryName": "Parish office", "url": "{{{url}}}"}]},
                  "names": [{"ref": "a", "nameAsWritten": "{{{name}}}"}]
                }
                """,
                ct);

        JsonElement first = await LoadAsync("Libro de bautismos", "p. 1", "https://example.org/a", "Ana Cabanura");
        JsonElement second = await LoadAsync("Libro de entierros", "p. 2", "https://example.org/b", "Pedro Molmisa");

        async Task<JsonElement> SearchAsync(string arguments) => await McpTestClient.SearchAsync(client, arguments, ct);

        JsonElement byTitle = await SearchAsync("""{"kind": "citation", "query": "entierros"}""");
        JsonElement titleHit = Assert.Single(byTitle.GetProperty("results").EnumerateArray());
        Assert.Equal(second.GetProperty("citationId").GetGuid(), titleHit.GetProperty("id").GetGuid());
        Assert.Equal(second.GetProperty("sourceId").GetGuid(), titleHit.GetProperty("sourceId").GetGuid());

        JsonElement byName = await SearchAsync("""{"kind": "citation", "query": "cabanura"}""");
        Assert.Equal(first.GetProperty("citationId").GetGuid(), Assert.Single(byName.GetProperty("results").EnumerateArray()).GetProperty("id").GetGuid());

        JsonElement byLink = await SearchAsync("""{"kind": "citation", "url": " https://example.org/a "}""");
        JsonElement linkHit = Assert.Single(byLink.GetProperty("results").EnumerateArray());
        Assert.Equal(first.GetProperty("citationId").GetGuid(), linkHit.GetProperty("id").GetGuid());
        Assert.Equal(first.GetProperty("sourceId").GetGuid(), linkHit.GetProperty("sourceId").GetGuid());
        JsonElement untrusted = linkHit.GetProperty("untrusted");
        Assert.Equal("p. 1", untrusted.GetProperty("locator").GetString());
        Assert.Equal("Libro de bautismos", untrusted.GetProperty("sourceTitle").GetString());
        Assert.Equal("Libro de bautismos", untrusted.GetProperty("nameAsWritten").GetString());

        Assert.Empty((await SearchAsync("""{"kind": "citation", "url": "https://example.org/c"}""")).GetProperty("results").EnumerateArray());

        await McpTestClient.AssertSearchRefusedAsync(client, """{"kind": "person", "url": "https://example.org/a"}""", "invalid_value", ct);
        await McpTestClient.AssertSearchRefusedAsync(client, """{"kind": "citation", "url": "https://example.org/a\u0000"}""", "invalid_value", ct);
        await McpTestClient.AssertSearchRefusedAsync(client, """{"kind": "citation"}""", "invalid_query", ct);
        await McpTestClient.AssertSearchRefusedAsync(client, """{"kind": "place"}""", "invalid_query", ct);
    }

    [Fact]
    public async Task Search_finds_a_citation_by_the_notes_on_its_names()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        async Task<Guid> LoadAsync(string locator, string notes) =>
            (await McpTestClient.CallOkAsync(
                client,
                "add_citation",
                $$$"""
                {
                  "source": {"title": "Confirmation register"},
                  "citation": {"locator": "{{{locator}}}"},
                  "names": [{"ref": "a", "nameAsWritten": "Juan Reyes", "notes": "{{{notes}}}"}]
                }
                """,
                ct)).GetProperty("citationId").GetGuid();

        Guid weaver = await LoadAsync("no. 1", "Padrino, tejedor de Ávila");
        await LoadAsync("no. 2", "Padrino, carpintero");

        JsonElement found = await McpTestClient.SearchAsync(client, """{"kind": "citation", "query": "TEJEDOR DE AVILA"}""", ct);
        Assert.Equal(weaver, Assert.Single(found.GetProperty("results").EnumerateArray()).GetProperty("id").GetGuid());

        // A note may mention anyone, so it finds its citation and never a person.
        JsonElement persons = await McpTestClient.SearchAsync(client, """{"kind": "person", "query": "tejedor"}""", ct);
        Assert.Empty(persons.GetProperty("results").EnumerateArray());
    }

    [Fact]
    public async Task Search_finds_a_person_by_a_spelling_on_a_linked_citation_name_and_says_which()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid tomasa = await McpTestClient.CreatePersonAsync(client, "Tomasa Molina", ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, "Pedro Molinsa", ct);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            $$$"""
            {
              "source": {"title": "Libro de casamientos"},
              "citation": {"locator": "no. 1"},
              "names": [
                {"ref": "a", "nameAsWritten": "Tomasa Molinsa", "personId": "{{{tomasa}}}"},
                {"ref": "b", "nameAsWritten": "Juana Molinsay"}
              ]
            }
            """,
            ct);
        Guid citationId = bundle.GetProperty("citationId").GetGuid();

        async Task<JsonElement> SearchAsync(string query) =>
            await McpTestClient.SearchAsync(client, $$$"""{"kind": "person", "query": {{{JsonSerializer.Serialize(query)}}}}""",
                ct);

        static Guid[] Ids(JsonElement result) =>
            result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();

        static string? Field(JsonElement hit, string name) =>
            hit.GetProperty("untrusted").TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        JsonElement spelling = await SearchAsync("molinsa");
        Assert.Equal([pedro, tomasa], Ids(spelling));
        JsonElement tomasaHit = spelling.GetProperty("results")[1];
        Assert.Equal("Tomasa Molinsa", Field(tomasaHit, "writtenAs"));
        Assert.Equal("Libro de casamientos", Field(tomasaHit, "writtenInSourceTitle"));
        JsonElement pedroHit = spelling.GetProperty("results")[0];
        Assert.Null(Field(pedroHit, "writtenAs"));
        Assert.Null(Field(pedroHit, "writtenInSourceTitle"));

        JsonElement byName = await SearchAsync("tomasa");
        Assert.Equal([tomasa], Ids(byName));
        Assert.Null(Field(byName.GetProperty("results")[0], "writtenAs"));
        Assert.Null(Field(byName.GetProperty("results")[0], "writtenInSourceTitle"));

        Assert.Empty(Ids(await SearchAsync("molinsay")));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            Citation citation = await db.Citations.SingleAsync(c => c.Id == citationId, ct);
            citation.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        Assert.Equal([pedro], Ids(await SearchAsync("molinsa")));
    }

    [Fact]
    public async Task Search_finds_a_place_by_an_alternative_name_and_says_which()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<Guid> CreateAsync(string name, params string[] alternativeNames) =>
            WebTestClient.CreateAsync(web, "/api/places", new { name, alternativeNames }, ct);

        Guid maribojoc = await CreateAsync("Maribojoc", "Malabojoc");
        Guid malabon = await CreateAsync("Malabon");
        Guid viejo = await CreateAsync("Malabojoc Viejo", "Malabojoc");

        JsonElement result = await McpTestClient.SearchAsync(client, """{"kind": "place", "query": "mala"}""", ct);
        JsonElement[] hits = result.GetProperty("results").EnumerateArray().ToArray();

        static string? WrittenAs(JsonElement hit) =>
            hit.GetProperty("untrusted").TryGetProperty("writtenAs", out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        Assert.Equal([viejo, malabon, maribojoc], hits.Select(h => h.GetProperty("id").GetGuid()).ToArray());
        Assert.Null(WrittenAs(hits[0]));
        Assert.Null(WrittenAs(hits[1]));
        Assert.Equal("Malabojoc", WrittenAs(hits[2]));
    }

    [Fact]
    public async Task Search_reads_a_place_query_with_commas_as_a_path()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<Guid> CreateAsync(string name, Guid? parentPlaceId = null) =>
            WebTestClient.CreateAsync(web, "/api/places", new { name, parentPlaceId }, ct);

        Guid bohol = await CreateAsync("Bohol");
        Guid maribojoc = await CreateAsync("Maribojoc", bohol);
        Guid jandig = await CreateAsync("Jandig", maribojoc);

        async Task<JsonElement[]> SearchAsync(string query)
        {
            JsonElement result = await McpTestClient.SearchAsync(client, JsonSerializer.Serialize(new { kind = "place", query }), ct);
            return result.GetProperty("results").EnumerateArray().ToArray();
        }

        static string[] Strings(JsonElement hit, string property) =>
            hit.GetProperty("untrusted").GetProperty(property).EnumerateArray().Select(e => e.GetString()!).ToArray();

        JsonElement[] deeper = await SearchAsync("Tinago, Jandig, Maribojoc");
        JsonElement only = Assert.Single(deeper);
        Assert.Equal(jandig, only.GetProperty("id").GetGuid());
        Assert.Equal("Jandig", only.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(["Maribojoc", "Bohol"], Strings(only, "parentNames"));
        Assert.Equal(["Tinago"], Strings(only, "newNames"));

        JsonElement[] exact = await SearchAsync("Jandig, Maribojoc");
        JsonElement named = Assert.Single(exact);
        Assert.Equal(jandig, named.GetProperty("id").GetGuid());
        Assert.Empty(Strings(named, "newNames"));

        Assert.Empty(await SearchAsync("Tinago, Nowhere"));
    }

    [Fact]
    public async Task Search_answers_several_searches_in_order()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid maribojoc = await McpTestClient.CreatePlaceAsync(client, "Maribojoc", null, ct);
        Guid carrier = (await McpTestClient.CallOkAsync(
            client, "create_person", """{"nameAsWritten": "Antonio Alagon", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}""", ct)).GetProperty("personId").GetGuid();
        Guid namesake = await McpTestClient.CreatePersonAsync(client, "Antonio Alagon", ct);

        JsonElement answer = await McpTestClient.CallOkAsync(
            client,
            "search",
            """
            {"searches": [
              {"kind": "place", "query": "Jandig, Maribojoc"},
              {"kind": "source", "query": "Nothing"},
              {"kind": "person", "query": "Antonio Alagon", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}},
              {"kind": "person", "query": "Antonio Alagon", "externalId": {"system": "familysearch", "value": "LZ6M-QX4"}, "limit": 1},
              {"kind": "person", "externalId": {"system": "familysearch", "value": "LZ6M-QX4"}}
            ]}
            """,
            ct);
        JsonElement[] results = [.. answer.GetProperty("searches").EnumerateArray()];

        static Guid[] Ids(JsonElement result) => [.. result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid())];

        Assert.Equal(["place", "source", "person", "person", "person"], results.Select(r => r.GetProperty("kind").GetString()));
        Assert.Equal([maribojoc], Ids(results[0]));
        Assert.False(results[0].TryGetProperty("matchedBy", out _));
        Assert.Empty(Ids(results[1]));
        Assert.Equal([carrier], Ids(results[2]));
        Assert.Equal("externalId", results[2].GetProperty("matchedBy").GetString());
        Assert.Contains(Assert.Single(Ids(results[3])), new[] { carrier, namesake });
        Assert.True(results[3].GetProperty("truncated").GetBoolean());
        Assert.Equal("query", results[3].GetProperty("matchedBy").GetString());
        Assert.Empty(Ids(results[4]));

        await McpTestClient.AssertRefusedAsync(client, "search", """{"searches": []}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "search", """{"searches": [null]}""", "invalid_value: Search 0:", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "search", """{"searches": [{"kind": "person", "query": "ana"}, {"kind": "fact", "query": "ana"}]}""", "invalid_value: Search 1:", ct);
        string tooMany = string.Join(", ", Enumerable.Repeat("""{"kind": "person", "query": "ana"}""", 26));
        await McpTestClient.AssertRefusedAsync(client, "search", $$$"""{"searches": [{{{tooMany}}}]}""", "invalid_value", ct);
    }

    [Fact]
    public async Task Search_by_external_ID_returns_everyone_who_carries_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string guestToken, _) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await using McpClient guest = await McpTestClient.ConnectAsync(factory, guestToken);
        using HttpClient admin = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<Guid> CreateAsync(string given, string surname, string id) =>
            (await McpTestClient.CallOkAsync(
                client,
                "create_person",
                $$$"""
                {"nameAsWritten": "{{{given}}} {{{surname}}}",
                 "nameParts": [{"type": "given", "value": "{{{given}}}"}, {"type": "paternal_surname", "value": "{{{surname}}}"}],
                 "externalId": {"system": "familysearch", "value": "{{{id}}}"}}
                """,
                ct)).GetProperty("personId").GetGuid();

        Guid zoe = await CreateAsync("Zoe", "Reyes", "PJJW-YBJ");
        Guid ana = await CreateAsync("Ana", "Cruz", "PJJW-YBJ");
        await CreateAsync("Ben", "Santos", "LZ6M-QX4");

        const string shared = """{"kind": "person", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}""";
        static Guid[] Ids(JsonElement result) => [.. result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid())];

        JsonElement found = await McpTestClient.SearchAsync(client, shared, ct);
        Assert.Equal([ana, zoe], Ids(found));
        Assert.Equal("externalId", found.GetProperty("matchedBy").GetString());
        Assert.False(found.GetProperty("truncated").GetBoolean());

        JsonElement beside = await McpTestClient.SearchAsync(
            client, """{"kind": "person", "query": "Ben Santos", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}""", ct);
        Assert.Equal([ana, zoe], Ids(beside));
        Assert.Equal("externalId", beside.GetProperty("matchedBy").GetString());

        JsonElement first = await McpTestClient.SearchAsync(
            client, """{"kind": "person", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}, "limit": 1}""", ct);
        Assert.Equal([ana], Ids(first));
        Assert.True(first.GetProperty("truncated").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await LivingSettings.PutLivingAsync(
            admin, LivingSettings.Audience("visible"), LivingSettings.Audience("masked"), ct)).StatusCode);
        Assert.Empty(Ids(await McpTestClient.SearchAsync(guest, shared, ct)));

        // A masked carrier takes no place under the limit: with Zoe dead, she alone is the hit and nothing is cut off.
        await McpTestClient.AddFactAsync(client, "death", "subject", zoe, "1940", ct);
        JsonElement dead = await McpTestClient.SearchAsync(
            guest, """{"kind": "person", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}, "limit": 1}""", ct);
        Assert.Equal([zoe], Ids(dead));
        Assert.False(dead.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task A_person_hit_carries_dates_and_parents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid older = await McpTestClient.CreatePersonAsync(client, "Juan Cruz", ct);
        Guid younger = await McpTestClient.CreatePersonAsync(client, "Juan Cruz", ct);
        Guid mother = await McpTestClient.CreatePersonAsync(client, "Rosa Molina", ct);
        Guid notFather = await McpTestClient.CreatePersonAsync(client, "Pedro Cruz", ct);
        await McpTestClient.AddFactAsync(client, "birth", "child", older, "1880", ct);
        await McpTestClient.AddFactAsync(client, "death", "subject", older, "1940", ct);
        await McpTestClient.AddFactAsync(client, "birth", "child", mother, "1860", ct);
        await McpTestClient.RelateAsync(client, mother, older, ct);
        await McpTestClient.RelateAsync(client, notFather, older, ct, status: "disproven");

        JsonElement found = await McpTestClient.SearchAsync(client, """{"kind": "person", "query": "juan cruz"}""", ct);
        Dictionary<Guid, JsonElement> hits = found.GetProperty("results").EnumerateArray().ToDictionary(h => h.GetProperty("id").GetGuid());

        JsonElement life = hits[older].GetProperty("life");
        Assert.Equal("1880", life.GetProperty("birth").GetProperty("normalized").GetString());
        Assert.Equal("1940", life.GetProperty("death").GetProperty("normalized").GetString());
        JsonElement parent = Assert.Single(hits[older].GetProperty("parents").EnumerateArray());
        Assert.Equal(mother, parent.GetProperty("personId").GetGuid());
        Assert.Equal("Rosa Molina", parent.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("1860", parent.GetProperty("life").GetProperty("birth").GetProperty("normalized").GetString());

        Assert.False(hits[younger].TryGetProperty("life", out _));
        Assert.Empty(hits[younger].GetProperty("parents").EnumerateArray());
    }

    [Fact]
    public async Task A_person_query_matches_word_by_word_and_the_tool_says_so()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid anne = await McpTestClient.CreatePersonAsync(client, "Clara Anne Whitfield", ct);

        JsonElement found = await McpTestClient.SearchAsync(client, """{"kind": "person", "query": "whitfield clara"}""", ct);

        Assert.Equal(anne, Assert.Single(found.GetProperty("results").EnumerateArray()).GetProperty("id").GetGuid());
        McpClientTool tool = Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == "search");
        Assert.Contains("Every word of a person query", tool.Description, StringComparison.Ordinal);
    }
}
