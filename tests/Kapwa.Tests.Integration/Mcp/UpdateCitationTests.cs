using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class UpdateCitationTests(PostgresFixture postgres)
{
    // A citation with one copy, three names (Ana and Luis linked, the witness not) and two facts.
    private const string CitationJson = """
        {
          "source": {"title": "Register U"},
          "citation": {"locator": "no. 5", "date": "1901-02-03", "notes": "first look",
                       "repositories": [{"repositoryName": "FamilySearch", "locator": "image 4", "url": "https://records.example/U"}]},
          "names": [
            {"ref": "ana", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana Cruz"}},
            {"ref": "luis", "nameAsWritten": "Luis", "person": {"nameAsWritten": "Luis Cruz"}},
            {"ref": "witness", "nameAsWritten": "Pedor", "notes": "witness"}
          ],
          "facts": [
            {"type": "birth", "participants": [{"name": "ana", "role": "child"}], "date": "1901-02-01"},
            {"type": "residence", "participants": [{"name": "luis", "role": "subject"}]}
          ]
        }
        """;

    [Fact]
    public async Task Update_citation_changes_only_what_it_names()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_citation", CitationJson, ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();
        Guid witness = NameId(loaded, "witness");
        JsonElement before = await GetCitationAsync(client, citationId, ct);

        JsonElement updated = await McpTestClient.CallOkAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new
            {
                citationId,
                notes = "checked against the film",
                changeNames = new[] { new { id = witness, nameAsWritten = "Pedro" } },
            }),
            ct);

        JsonElement after = await GetCitationAsync(client, citationId, ct);
        Assert.Equal(after.GetRawText(), updated.GetRawText());
        Assert.Equal("checked against the film", after.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(
            before.GetProperty("untrusted").GetProperty("locator").GetString(),
            after.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal(before.GetProperty("date").GetRawText(), after.GetProperty("date").GetRawText());
        Assert.Equal(before.GetProperty("repositories").GetRawText(), after.GetProperty("repositories").GetRawText());
        Assert.Equal(before.GetProperty("cites").GetRawText(), after.GetProperty("cites").GetRawText());

        Dictionary<Guid, JsonElement> beforeNames = Names(before);
        Dictionary<Guid, JsonElement> afterNames = Names(after);
        Assert.Equal(beforeNames.Keys.Order(), afterNames.Keys.Order());
        foreach (Guid nameId in beforeNames.Keys.Where(id => id != witness))
        {
            Assert.Equal(beforeNames[nameId].GetRawText(), afterNames[nameId].GetRawText());
        }

        JsonElement renamed = afterNames[witness];
        Assert.Equal("Pedro", renamed.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("witness", renamed.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Null(PersonId(renamed));
    }

    [Fact]
    public async Task Update_citation_moves_the_citation_to_another_source_or_a_new_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_citation", CitationJson, ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();
        Guid sourceU = loaded.GetProperty("sourceId").GetGuid();
        JsonElement before = await GetCitationAsync(client, citationId, ct);
        JsonElement second = await McpTestClient.CallOkAsync(
            client, "add_citation", """{"source": {"title": "Register V"}, "citation": {"locator": "no. 1"}, "names": [{"ref": "ana", "nameAsWritten": "Ana"}]}""", ct);
        Guid sourceV = second.GetProperty("sourceId").GetGuid();

        JsonElement movedToV = await McpTestClient.CallOkAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId, sourceId = sourceV, notes = "moved" }), ct);
        Assert.Equal(sourceV, movedToV.GetProperty("source").GetProperty("id").GetGuid());
        Assert.Equal("moved", movedToV.GetProperty("untrusted").GetProperty("notes").GetString());
        JsonElement copy = Assert.Single(movedToV.GetProperty("repositories").EnumerateArray());
        JsonElement copyBefore = Assert.Single(before.GetProperty("repositories").EnumerateArray());
        Assert.Equal(copyBefore.GetProperty("id").GetGuid(), copy.GetProperty("id").GetGuid());
        Assert.Equal("image 4", copy.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal("https://records.example/U", copy.GetProperty("untrusted").GetProperty("url").GetString());

        JsonElement readV = await McpTestClient.CallOkAsync(client, "get_source", JsonSerializer.Serialize(new { sourceId = sourceV }), ct);
        JsonElement holding = Assert.Single(readV.GetProperty("holdings").EnumerateArray());
        Assert.Equal("FamilySearch", holding.GetProperty("untrusted").GetProperty("repositoryName").GetString());
        Assert.Contains(citationId, readV.GetProperty("citations").EnumerateArray().Select(c => c.GetProperty("citationId").GetGuid()));
        JsonElement readU = await McpTestClient.CallOkAsync(client, "get_source", JsonSerializer.Serialize(new { sourceId = sourceU }), ct);
        Assert.Equal(0, readU.GetProperty("citations").GetArrayLength());

        JsonElement movedToW = await McpTestClient.CallOkAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId, source = new { title = "Register W" } }), ct);
        JsonElement sourceW = movedToW.GetProperty("source");
        Assert.Equal("Register W", sourceW.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.NotEqual(sourceU, sourceW.GetProperty("id").GetGuid());
        Assert.NotEqual(sourceV, sourceW.GetProperty("id").GetGuid());
        Assert.Equal(copyBefore.GetProperty("id").GetGuid(), Assert.Single(movedToW.GetProperty("repositories").EnumerateArray()).GetProperty("id").GetGuid());

        await McpTestClient.AssertRefusedAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId, sourceId = sourceV, source = new { title = "Register X" } }), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId, sourceId = Guid.NewGuid() }), "record_not_found", ct);
        Assert.Equal(sourceW.GetProperty("id").GetGuid(), (await GetCitationAsync(client, citationId, ct)).GetProperty("source").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Update_citation_links_unlinks_adds_and_removes_names_and_copies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_citation", CitationJson, ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();
        Guid ana = NameId(loaded, "ana");
        Guid luis = NameId(loaded, "luis");
        Guid witness = NameId(loaded, "witness");
        Guid pedro = await McpTestClient.CreatePersonAsync(client, "Pedro Reyes", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, "Rosa Cruz", ct);
        Guid originalCopy = (await GetCitationAsync(client, citationId, ct)).GetProperty("repositories")[0].GetProperty("id").GetGuid();

        await McpTestClient.CallOkAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new
            {
                citationId,
                changeNames = new object[]
                {
                    new { id = witness, linkPersonId = pedro },
                    new { id = luis, unlink = true },
                },
                addNames = new[] { new { @ref = "godmother", nameAsWritten = "Rosa", personId = rosa } },
                removeNameIds = new[] { ana },
                addCopies = new[] { new { repositoryName = "Archive X", locator = "box 2", url = "https://archive.example/x" } },
                removeCopyIds = new[] { originalCopy },
            }),
            ct);

        JsonElement read = await GetCitationAsync(client, citationId, ct);
        Dictionary<Guid, JsonElement> names = Names(read);
        Assert.False(names.ContainsKey(ana));
        Assert.Equal(pedro, PersonId(names[witness]));
        Assert.Null(PersonId(names[luis]));
        JsonElement added = Assert.Single(names.Values, n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == "Rosa");
        Assert.Equal(rosa, PersonId(added));

        JsonElement copy = Assert.Single(read.GetProperty("repositories").EnumerateArray());
        Assert.NotEqual(originalCopy, copy.GetProperty("id").GetGuid());
        Assert.Equal("Archive X", copy.GetProperty("untrusted").GetProperty("repositoryName").GetString());
        Assert.Equal("box 2", copy.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal("https://archive.example/x", copy.GetProperty("untrusted").GetProperty("url").GetString());

        // A link to the person the name already has changes nothing; a link to someone else is refused.
        await McpTestClient.CallOkAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId, changeNames = new[] { new { id = witness, linkPersonId = pedro } } }), ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new { citationId, changeNames = new[] { new { id = witness, linkPersonId = rosa } } }),
            "already_linked",
            ct);
        Assert.Equal(pedro, PersonId(Names(await GetCitationAsync(client, citationId, ct))[witness]));
    }

    [Fact]
    public async Task Update_citation_refuses_a_value_both_given_and_cleared_and_an_unknown_citation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_citation", CitationJson, ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();

        await McpTestClient.AssertRefusedAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId, notes = "x", clear = new[] { "notes" } }), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId, clear = new[] { "source" } }), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new { citationId, addNames = new[] { new { @ref = "stored:x", nameAsWritten = "Rosa" } } }),
            "invalid_value",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId = Guid.NewGuid(), notes = "x" }), "record_not_found", ct);

        JsonElement cleared = await McpTestClient.CallOkAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId, clear = new[] { "notes", "date" } }), ct);
        Assert.True(!cleared.GetProperty("untrusted").TryGetProperty("notes", out JsonElement notes) || notes.ValueKind == JsonValueKind.Null);
        Assert.True(!cleared.TryGetProperty("date", out JsonElement date) || date.ValueKind == JsonValueKind.Null);
        Assert.Equal("no. 5", cleared.GetProperty("untrusted").GetProperty("locator").GetString());
    }

    [Fact]
    public async Task Update_citation_adds_a_fact_about_a_stored_name_and_leaves_facts_it_cites_unchanged()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid maria = await McpTestClient.CreatePersonAsync(client, "Maria Santos", ct);
        JsonElement first = await LoadAsync(
            client, "V1", maria, """[{"type": "birth", "participants": [{"name": "maria", "role": "child"}], "date": "abt 1890", "factNotes": "first reading"}]""", ct);
        Guid birth = first.GetProperty("facts")[0].GetProperty("factId").GetGuid();
        JsonElement second = await LoadAsync(client, "V2", maria, $$$"""[{"factId": "{{{birth}}}"}]""", ct);
        Guid secondCitation = second.GetProperty("citationId").GetGuid();
        Guid secondMaria = NameId(second, "maria");
        JsonElement birthBefore = FactOf(await GetPersonAsync(client, maria, ct), birth);
        Assert.Equal(2, birthBefore.GetProperty("citations").GetArrayLength());
        JsonElement mariaBefore = Names(await GetCitationAsync(client, secondCitation, ct))[secondMaria];

        JsonElement updated = await McpTestClient.CallOkAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new
            {
                citationId = secondCitation,
                addNames = new[] { new { @ref = "child", nameAsWritten = "Juan", person = new { nameAsWritten = "Juan Santos" } } },
                addFacts = new[]
                {
                    new { type = "residence", participants = new[] { new { citationNameId = secondMaria, role = "subject" } }, notes = "from the margin" },
                },
                addRelationships = new[] { new { fromCitationNameId = secondMaria, to = "child", status = "challenged", notes = "from the margin" } },
            }),
            ct);

        JsonElement person = await GetPersonAsync(client, maria, ct);
        JsonElement birthAfter = FactOf(person, birth);
        foreach (string part in new[] { "untrusted", "date", "participants", "order" })
        {
            Assert.Equal(birthBefore.GetProperty(part).GetRawText(), birthAfter.GetProperty(part).GetRawText());
        }

        Assert.Equal(CitationIds(birthBefore), CitationIds(birthAfter));
        Assert.Equal("first reading", birthAfter.GetProperty("untrusted").GetProperty("notes").GetString());
        JsonElement residence = Assert.Single(person.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "residence");
        Assert.Equal("from the margin", residence.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(secondCitation, Assert.Single(residence.GetProperty("citations").EnumerateArray()).GetProperty("citationId").GetGuid());
        Assert.Equal(mariaBefore.GetRawText(), Names(updated)[secondMaria].GetRawText());

        JsonElement relationship = Assert.Single(person.GetProperty("relationships").EnumerateArray());
        Guid juan = relationship.GetProperty("otherPerson").GetProperty("personId").GetGuid();
        Assert.Equal("challenged", relationship.GetProperty("status").GetString());
        Assert.Equal("from the margin", relationship.GetProperty("untrusted").GetProperty("notes").GetString());

        // A second citation of the same parent and child cites the stored relationship and leaves its status and notes as they are.
        Guid firstMaria = NameId(first, "maria");
        await McpTestClient.CallOkAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new
            {
                citationId = first.GetProperty("citationId").GetGuid(),
                addNames = new[] { new { @ref = "child", nameAsWritten = "Juan", personId = juan } },
                addRelationships = new[] { new { fromCitationNameId = firstMaria, to = "child", status = "disproven", notes = "another reading" } },
            }),
            ct);
        JsonElement cited = Assert.Single((await GetPersonAsync(client, maria, ct)).GetProperty("relationships").EnumerateArray());
        Assert.Equal(relationship.GetProperty("id").GetGuid(), cited.GetProperty("id").GetGuid());
        Assert.Equal("challenged", cited.GetProperty("status").GetString());
        Assert.Equal("from the margin", cited.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(2, cited.GetProperty("citations").GetArrayLength());

        // A fact cited by its ID takes nothing that would change it.
        await McpTestClient.AssertRefusedAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new { citationId = secondCitation, addFacts = new[] { new { factId = birth, date = "1891" } } }),
            "invalid_value",
            ct);
    }

    [Fact]
    public async Task Update_citation_adds_a_military_service_with_its_force_unit_and_rank()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid maria = await McpTestClient.CreatePersonAsync(client, "Maria Santos", ct);
        JsonElement loaded = await LoadAsync(client, "V1", maria, "[]", ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();
        Guid nameId = NameId(loaded, "maria");
        Guid birth = await McpTestClient.AddFactAsync(client, "birth", "child", maria, "1920", ct);

        JsonElement updated = await McpTestClient.CallOkAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new
            {
                citationId,
                addFacts = new[]
                {
                    new
                    {
                        type = "military_service",
                        participants = new[] { new { citationNameId = nameId, role = "subject" } },
                        militaryForce = "Luzon Guerrilla Army Forces",
                        unit = "Squadron 203",
                        rank = "Private",
                    },
                },
            }),
            ct);

        JsonElement stored = FactOf(await GetPersonAsync(client, maria, ct), Assert.Single(updated.GetProperty("cites").EnumerateArray()).GetProperty("targetId").GetGuid());
        foreach (JsonElement read in new[] { stored, Assert.Single(updated.GetProperty("cites").EnumerateArray()).GetProperty("fact") })
        {
            JsonElement untrusted = read.GetProperty("untrusted");
            Assert.Equal("Luzon Guerrilla Army Forces", untrusted.GetProperty("militaryForce").GetString());
            Assert.Equal("Squadron 203", untrusted.GetProperty("unit").GetString());
            Assert.Equal("Private", untrusted.GetProperty("rank").GetString());
        }

        await McpTestClient.AssertRefusedAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId, addFacts = new[] { new { factId = birth, rank = "Private" } } }), "invalid_value", ct);
    }

    [Fact]
    public async Task Removing_a_link_with_its_fact_or_relationship_deletes_it_only_when_no_other_citation_cites_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid maria = await McpTestClient.CreatePersonAsync(client, "Maria Santos", ct);
        JsonElement first = await LoadAsync(
            client,
            "W1",
            maria,
            """
            [{"type": "birth", "participants": [{"name": "maria", "role": "child"}], "date": "1890"},
             {"type": "death", "participants": [{"name": "maria", "role": "subject"}], "date": "1950"}]
            """,
            ct);
        Guid citationId = first.GetProperty("citationId").GetGuid();
        JsonElement birthLine = first.GetProperty("facts")[0];
        JsonElement deathLine = first.GetProperty("facts")[1];
        Guid birth = birthLine.GetProperty("factId").GetGuid();
        Guid death = deathLine.GetProperty("factId").GetGuid();
        JsonElement second = await LoadAsync(client, "W2", maria, $$$"""[{"factId": "{{{birth}}}"}]""", ct);

        await McpTestClient.CallOkAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new { citationId, removeLinkIdsWithFactOrRelationship = new[] { deathLine.GetProperty("citationLinkId").GetGuid() } }),
            ct);
        Assert.DoesNotContain((await GetPersonAsync(client, maria, ct)).GetProperty("facts").EnumerateArray(), f => f.GetProperty("id").GetGuid() == death);

        JsonElement citationBefore = await GetCitationAsync(client, citationId, ct);
        JsonElement birthBefore = FactOf(await GetPersonAsync(client, maria, ct), birth);
        await McpTestClient.AssertRefusedAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new { citationId, removeLinkIdsWithFactOrRelationship = new[] { birthLine.GetProperty("citationLinkId").GetGuid() } }),
            "cited_elsewhere",
            ct);
        Assert.Equal(citationBefore.GetRawText(), (await GetCitationAsync(client, citationId, ct)).GetRawText());
        Assert.Equal(birthBefore.GetRawText(), FactOf(await GetPersonAsync(client, maria, ct), birth).GetRawText());

        await McpTestClient.CallOkAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new { citationId, removeLinkIds = new[] { birthLine.GetProperty("citationLinkId").GetGuid() } }),
            ct);
        JsonElement birthAfter = FactOf(await GetPersonAsync(client, maria, ct), birth);
        Assert.Equal(
            second.GetProperty("citationId").GetGuid(),
            Assert.Single(birthAfter.GetProperty("citations").EnumerateArray()).GetProperty("citationId").GetGuid());
        Assert.Empty((await GetCitationAsync(client, citationId, ct)).GetProperty("cites").EnumerateArray());
    }

    // Loads a citation of its own source naming the person as maria, with the facts given.
    private static Task<JsonElement> LoadAsync(McpClient client, string register, Guid person, string factsJson, CancellationToken ct) =>
        McpTestClient.CallOkAsync(
            client,
            "add_citation",
            $$$"""
            {
              "source": {"title": "Register {{{register}}}"},
              "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "FamilySearch", "url": "https://records.example/{{{register}}}"}]},
              "names": [{"ref": "maria", "nameAsWritten": "Maria", "personId": "{{{person}}}"}],
              "facts": {{{factsJson}}}
            }
            """,
            ct);

    private static Task<JsonElement> GetPersonAsync(McpClient client, Guid personId, CancellationToken ct) =>
        McpTestClient.GetPersonAsync(client, personId, ct);

    private static Guid[] CitationIds(JsonElement target) =>
        [.. target.GetProperty("citations").EnumerateArray().Select(c => c.GetProperty("citationLinkId").GetGuid()).Order()];

    private static JsonElement FactOf(JsonElement person, Guid factId) =>
        Assert.Single(person.GetProperty("facts").EnumerateArray(), f => f.GetProperty("id").GetGuid() == factId);

    private static Task<JsonElement> GetCitationAsync(McpClient client, Guid citationId, CancellationToken ct) =>
        McpTestClient.CallOkAsync(client, "get_citation", JsonSerializer.Serialize(new { citationId }), ct);

    private static Guid NameId(JsonElement loaded, string reference) =>
        loaded.GetProperty("names").EnumerateArray().Single(n => n.GetProperty("ref").GetString() == reference).GetProperty("id").GetGuid();

    private static Dictionary<Guid, JsonElement> Names(JsonElement citation) =>
        citation.GetProperty("names").EnumerateArray().ToDictionary(n => n.GetProperty("id").GetGuid());

    private static Guid? PersonId(JsonElement name) =>
        name.TryGetProperty("person", out JsonElement person) && person.ValueKind == JsonValueKind.Object
            ? person.GetProperty("personId").GetGuid()
            : null;

    [Fact]
    public async Task Update_citation_sets_and_clears_a_names_role()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_citation", CitationJson, ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();
        Guid witness = NameId(loaded, "witness");

        static string? RoleOf(JsonElement citation, Guid id) => Names(citation)[id].TryGetProperty("role", out JsonElement role) ? role.GetString() : null;
        Task<JsonElement> UpdateAsync(object change, string property) =>
            McpTestClient.CallOkAsync(client, "update_citation", JsonSerializer.Serialize(new Dictionary<string, object> { ["citationId"] = citationId, [property] = new[] { change } }), ct);

        Assert.Null(RoleOf(await GetCitationAsync(client, citationId, ct), witness));

        JsonElement set = await UpdateAsync(new { id = witness, role = "witness" }, "changeNames");
        Assert.Equal("witness", RoleOf(set, witness));
        Assert.Equal("witness", Names(set)[witness].GetProperty("untrusted").GetProperty("notes").GetString());

        JsonElement added = await UpdateAsync(new { @ref = "priest", nameAsWritten = "Fr. Lopez", role = "officiant" }, "addNames");
        Assert.Contains("officiant", Names(added).Values.Select(n => n.TryGetProperty("role", out JsonElement r) ? r.GetString() : null));

        JsonElement renamed = await UpdateAsync(new { id = witness, nameAsWritten = "Pedro" }, "changeNames");
        Assert.Equal("witness", RoleOf(renamed, witness));

        JsonElement cleared = await UpdateAsync(new { id = witness, clear = new[] { "role" } }, "changeNames");
        Assert.Null(RoleOf(cleared, witness));
        Assert.Equal("witness", Names(cleared)[witness].GetProperty("untrusted").GetProperty("notes").GetString());

        await McpTestClient.AssertRefusedAsync(client, "update_citation", JsonSerializer.Serialize(new { citationId, changeNames = new[] { new { id = witness, role = "sponsor" } } }), "invalid_value", ct);
    }

    [Fact]
    public async Task Update_citation_renames_an_image_changes_its_copy_and_removes_images()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        JsonElement loaded = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            """
            {
              "source": {"title": "Register I"},
              "citation": {"locator": "no. 5",
                           "repositories": [{"repositoryName": "FamilySearch"}, {"repositoryName": "Parish archive"}]},
              "names": [{"ref": "ana", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana Cruz"}}]
            }
            """,
            ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();
        JsonElement other = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            """
            {"source": {"title": "Register J"}, "citation": {"locator": "no. 6"}, "names": [{"ref": "x", "nameAsWritten": "Xavier", "person": {"nameAsWritten": "Xavier Cruz"}}]}
            """,
            ct);
        Guid otherCitation = other.GetProperty("citationId").GetGuid();

        JsonElement stored = await GetCitationAsync(client, citationId, ct);
        Guid familySearch = CopyAt(stored, "FamilySearch");
        Guid parish = CopyAt(stored, "Parish archive");

        async Task<Guid> AttachAsync(Guid citation, byte[] bytes, string fileName, string? repositoryName) =>
            (await McpTestClient.CallOkAsync(
                client, "attach_citation_image", JsonSerializer.Serialize(new { citationId = citation, data = Convert.ToBase64String(bytes), fileName, repositoryName }), ct))
            .GetProperty("mediaId").GetGuid();

        Guid first = await AttachAsync(citationId, TestImages.Png(16), "scan-1.png", "FamilySearch");
        Guid second = await AttachAsync(citationId, TestImages.Png(32), "scan-2.png", null);
        Guid third = await AttachAsync(otherCitation, TestImages.Png(48), "scan-3.png", null);

        async Task<JsonElement> ImageAsync(Guid id) =>
            (await GetCitationAsync(client, citationId, ct)).GetProperty("media").EnumerateArray().Single(m => m.GetProperty("mediaId").GetGuid() == id);

        Task<JsonElement> ChangeAsync(object changes) =>
            McpTestClient.CallOkAsync(client, "update_citation", JsonSerializer.Serialize(new { citationId, changeImages = changes }), ct);

        await ChangeAsync(new[] { new { id = first, name = "Register page f. 84" } });
        JsonElement image = await ImageAsync(first);
        Assert.Equal("Register page f. 84", image.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(familySearch, image.GetProperty("citationHoldingId").GetGuid());

        await ChangeAsync(new[] { new { id = first, repositoryName = "Parish archive" } });
        image = await ImageAsync(first);
        Assert.Equal(parish, image.GetProperty("citationHoldingId").GetGuid());
        Assert.Equal("Register page f. 84", image.GetProperty("untrusted").GetProperty("name").GetString());

        await ChangeAsync(new[] { new { id = first, clear = new[] { "name" } } });
        image = await ImageAsync(first);
        Assert.Equal("scan-1.png", image.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(parish, image.GetProperty("citationHoldingId").GetGuid());

        await ChangeAsync(new[] { new { id = first, clear = new[] { "repositoryName" } } });
        image = await ImageAsync(first);
        Assert.True(!image.TryGetProperty("citationHoldingId", out JsonElement copy) || copy.ValueKind == JsonValueKind.Null);

        async Task<HashSet<Guid>> AuditIdsAsync()
        {
            using IServiceScope scope = factory.Services.CreateScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return [.. await db.AuditEntries.Select(a => a.Id).ToListAsync(ct)];
        }

        HashSet<Guid> before = await AuditIdsAsync();
        JsonElement removed = await McpTestClient.CallOkAsync(
            client,
            "update_citation",
            JsonSerializer.Serialize(new { citationId, locator = "no. 5a", removeImageIds = new[] { second } }),
            ct);
        Assert.Equal("no. 5a", removed.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal(first, Assert.Single(removed.GetProperty("media").EnumerateArray()).GetProperty("mediaId").GetGuid());
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            List<AuditEntry> rows = [.. (await db.AuditEntries.ToListAsync(ct)).Where(a => !before.Contains(a.Id))];
            Assert.Contains(rows, r => r.RecordType == "citation" && r.RecordId == citationId);
            Assert.Contains(rows, r => r.RecordType == "citation_image" && r.RecordId == second);
            Assert.Single(rows.Select(r => r.BatchId).Distinct());
        }

        await McpTestClient.AssertRefusedAsync(client, "get_media", JsonSerializer.Serialize(new { mediaId = second }), "media_not_found", ct);

        string mediaBefore = (await GetCitationAsync(client, citationId, ct)).GetProperty("media").GetRawText();
        async Task RefusedAsync(object arguments, string code)
        {
            await McpTestClient.AssertRefusedAsync(client, "update_citation", JsonSerializer.Serialize(arguments), code, ct);
            Assert.Equal(mediaBefore, (await GetCitationAsync(client, citationId, ct)).GetProperty("media").GetRawText());
        }

        await RefusedAsync(new { citationId, changeImages = new[] { new { id = third, name = "x" } } }, "record_not_found");
        await RefusedAsync(new { citationId, removeImageIds = new[] { third } }, "record_not_found");
        await RefusedAsync(new { citationId, changeImages = new[] { new { id = first, repositoryName = "Nowhere" } } }, "record_not_found");
        await RefusedAsync(new { citationId, changeImages = new[] { new { id = first, name = "x" } }, removeImageIds = new[] { first } }, "invalid_value");
        await RefusedAsync(new { citationId, changeImages = new[] { new { id = first, name = "x" }, new { id = first, name = "y" } } }, "invalid_value");
        await RefusedAsync(new { citationId, removeImageIds = new[] { first, first } }, "invalid_value");
        await RefusedAsync(new { citationId, changeImages = new[] { new { id = first, name = "x", clear = new[] { "name" } } } }, "invalid_value");

        // An ID named twice is refused as such whether or not it is the citation's.
        await RefusedAsync(new { citationId, changeImages = new[] { new { id = third, name = "x" }, new { id = third, name = "y" } } }, "invalid_value");
        await RefusedAsync(new { citationId, removeImageIds = new[] { third, third } }, "invalid_value");
        await RefusedAsync(new { citationId, changeImages = new[] { new { id = third, name = "x" } }, removeImageIds = new[] { third } }, "invalid_value");
        await RefusedAsync(new { citationId, changeNames = new[] { new { id = third, nameAsWritten = "x" }, new { id = third, nameAsWritten = "y" } } }, "invalid_value");
        await RefusedAsync(new { citationId, changeCopies = new[] { new { id = third, locator = "x" }, new { id = third, locator = "y" } } }, "invalid_value");
        await RefusedAsync(new { citationId, removeNameIds = new[] { third, third } }, "invalid_value");
        await RefusedAsync(new { citationId, changeNames = new[] { new { id = third, nameAsWritten = "x" } }, removeNameIds = new[] { third } }, "invalid_value");
        await RefusedAsync(new { citationId, removeCopyIds = new[] { third, third } }, "invalid_value");
        await RefusedAsync(new { citationId, changeCopies = new[] { new { id = third, locator = "x" } }, removeCopyIds = new[] { third } }, "invalid_value");
    }

    [Fact]
    public async Task A_photo_taken_from_an_image_update_citation_removes_stays_and_reads_its_original_removed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        Guid child = baptism.Persons["child"];
        Guid imageId = await TestMedia.UploadToCitationAsync(web, baptism.CitationId, TestImages.Png(), ct);

        string key = new('c', 64);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                (writes, token) => writes.SetPersonPhotoAsync(child, key, null, imageId, new PhotoFrameView(0, 0, 1, 1), token),
                ct);
        }

        JsonElement photo = (await GetPersonAsync(client, child, ct)).GetProperty("photo");
        Assert.Equal(key, photo.GetProperty("key").GetString());
        Assert.False(photo.GetProperty("originalRemoved").GetBoolean());

        await McpTestClient.CallOkAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId = baptism.CitationId, removeImageIds = new[] { imageId } }), ct);

        photo = (await GetPersonAsync(client, child, ct)).GetProperty("photo");
        Assert.Equal(key, photo.GetProperty("key").GetString());
        Assert.True(photo.GetProperty("originalRemoved").GetBoolean());
    }

    private static Guid CopyAt(JsonElement citation, string repository) =>
        citation.GetProperty("repositories").EnumerateArray()
            .Single(r => r.GetProperty("untrusted").GetProperty("repositoryName").GetString() == repository)
            .GetProperty("id").GetGuid();
}
