using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpGetPersonTests(PostgresFixture postgres)
{
    private static readonly string[] RecordTextNames =
        ["nameAsWritten", "roleAsWritten", "dateAsWritten", "value", "informant", "sourceTitle", "notes"];

    private static async Task<JsonElement> GetPersonAsync(McpClient client, Guid personId, CancellationToken ct) =>
        await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{personId}}}"}""", ct);

    private static async Task AssertNotFoundAsync(McpClient client, Guid personId, CancellationToken ct)
    {
        CallToolResult result = await McpTestClient.CallJsonAsync(
            client, "get_person", $$$"""{"personId": "{{{personId}}}"}""", ct);
        Assert.True(result.IsError);
        Assert.StartsWith("person_not_found", McpTestClient.Text(result));
    }

    private static void AssertRecordTextOnlyUnderUntrusted(JsonElement element, bool underUntrusted)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (!underUntrusted)
                    {
                        Assert.DoesNotContain(property.Name, RecordTextNames);
                    }

                    AssertRecordTextOnlyUnderUntrusted(property.Value, underUntrusted || property.Name == "untrusted");
                }

                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    AssertRecordTextOnlyUnderUntrusted(item, underUntrusted);
                }

                break;
        }
    }

    [Fact]
    public async Task The_person_read_names_each_sample_citation_by_its_record_event()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        Guid groomId = marriage.Persons["groom"];
        Guid childId = baptism.Persons["child"];
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement viaRest = await WebTestClient.GetOkAsync(web, $"/api/persons/{groomId}", ct);
        JsonElement viaMcp = await GetPersonAsync(client, groomId, ct);

        foreach (JsonElement groom in new[] { viaRest, viaMcp })
        {
            JsonElement[] facts = groom.GetProperty("facts").EnumerateArray().ToArray();
            JsonElement[] factLinks = facts
                .Where(f => f.GetProperty("type").GetString() == "birth"
                    || (f.GetProperty("type").GetString() == "residence" && f.GetProperty("place").GetProperty("untrusted").GetProperty("name").GetString() == "Maribojoc"))
                .SelectMany(f => f.GetProperty("citations").EnumerateArray())
                .ToArray();
            Assert.NotEmpty(factLinks);
            Assert.All(factLinks, l => Assert.Equal("marriage", l.GetProperty("recordEvent").GetString()));

            JsonElement fatherOf = Assert.Single(
                groom.GetProperty("relationships").EnumerateArray(),
                r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == childId);
            JsonElement fatherLink = Assert.Single(fatherOf.GetProperty("citations").EnumerateArray());
            Assert.Equal("baptism", fatherLink.GetProperty("recordEvent").GetString());

            JsonElement[] namedIn = groom.GetProperty("namedIn").EnumerateArray().ToArray();
            Assert.Equal("marriage", Assert.Single(namedIn, n => n.GetProperty("citationId").GetGuid() == marriage.CitationId).GetProperty("recordEvent").GetString());
            Assert.Equal("baptism", Assert.Single(namedIn, n => n.GetProperty("citationId").GetGuid() == baptism.CitationId).GetProperty("recordEvent").GetString());
        }

        AssertRecordTextOnlyUnderUntrusted(viaMcp, false);
    }

    [Fact]
    public async Task Get_person_returns_names_facts_relationships_and_evidence_with_record_text_marked_untrusted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        (string otherToken, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await using McpClient otherClient = await McpTestClient.ConnectAsync(factory, otherToken);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "source": {"title": "Register A"},
              "citation": {"locator": "no. 1"},
              "names": [
                {"ref": "kid", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}},
                {"ref": "dad", "nameAsWritten": "Luis", "person": {"nameAsWritten": "Luis"}},
                {"ref": "gp", "nameAsWritten": "Rosa", "notes": "madrina", "person": {"nameAsWritten": "Rosa"}}
              ],
              "facts": [
                {"type": "baptism", "date": "1890", "factNotes": "bautizó",
                  "participants": [{"name": "kid", "role": "child", "roleAsWritten": "hija"}]},
                {"type": "occupation", "value": "solemnemente", "participants": [{"name": "kid", "role": "subject"}]}
              ],
              "relationships": [{"kind": "parent_child", "from": "dad", "to": "kid"}]
            }
            """,
            ct);
        Dictionary<string, Guid> persons = bundle.GetProperty("names").EnumerateArray()
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("personId").GetGuid());
        Guid citationId = bundle.GetProperty("citationId").GetGuid();
        Guid sourceId = bundle.GetProperty("sourceId").GetGuid();
        Guid ana = persons["kid"];
        Guid luis = persons["dad"];
        Guid rosa = persons["gp"];
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"kind": "fact", "fact": {"type": "birth", "participants": [{"personId": "{{{ana}}}", "role": "child"}]}}""",
            ct);

        JsonElement anaView = await GetPersonAsync(client, ana, ct);
        Assert.Equal(ana, anaView.GetProperty("id").GetGuid());
        Assert.True(anaView.TryGetProperty("sex", out _));
        Assert.True(anaView.TryGetProperty("livingStatus", out _));
        JsonElement name = Assert.Single(anaView.GetProperty("names").EnumerateArray());
        Assert.Equal("Ana", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        JsonElement[] facts = anaView.GetProperty("facts").EnumerateArray().ToArray();
        Assert.Equal(3, facts.Length);
        JsonElement baptism = Assert.Single(facts, f => f.GetProperty("type").GetString() == "baptism");
        JsonElement fact = baptism.GetProperty("untrusted");
        Assert.Equal((false, "bautizó"), (fact.TryGetProperty("value", out _), fact.GetProperty("notes").GetString()));
        Assert.False(fact.TryGetProperty("dateAsWritten", out _));
        Assert.Equal("1890", baptism.GetProperty("date").GetProperty("normalized").GetString());
        JsonElement occupation = Assert.Single(facts, f => f.GetProperty("type").GetString() == "occupation");
        Assert.Equal("solemnemente", occupation.GetProperty("untrusted").GetProperty("value").GetString());
        JsonElement participant = Assert.Single(baptism.GetProperty("participants").EnumerateArray());
        Assert.Equal((ana, "child", "hija", "Ana"), (participant.GetProperty("personId").GetGuid(), participant.GetProperty("role").GetString(), participant.GetProperty("untrusted").GetProperty("roleAsWritten").GetString(), participant.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()));
        JsonElement citation = Assert.Single(baptism.GetProperty("citations").EnumerateArray());
        Assert.Equal((citationId, sourceId, "Register A"), (citation.GetProperty("citationId").GetGuid(), citation.GetProperty("sourceId").GetGuid(), citation.GetProperty("untrusted").GetProperty("sourceTitle").GetString()));
        Assert.False(citation.GetProperty("untrusted").TryGetProperty("quote", out _));
        Assert.False(baptism.GetProperty("unsourced").GetBoolean());
        JsonElement birth = Assert.Single(facts, f => f.GetProperty("type").GetString() == "birth");
        Assert.Empty(birth.GetProperty("citations").EnumerateArray());
        Assert.True(birth.GetProperty("unsourced").GetBoolean());

        JsonElement relationship = Assert.Single(anaView.GetProperty("relationships").EnumerateArray());
        Assert.Equal("child", relationship.GetProperty("role").GetString());
        Assert.Equal(luis, relationship.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        Assert.Equal("Luis", relationship.GetProperty("otherPerson").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(citationId, Assert.Single(relationship.GetProperty("citations").EnumerateArray()).GetProperty("citationId").GetGuid());

        JsonElement namedIn = Assert.Single(anaView.GetProperty("namedIn").EnumerateArray());
        Assert.Equal(bundle.GetProperty("names")[0].GetProperty("id").GetGuid(), namedIn.GetProperty("citationNameId").GetGuid());
        Assert.Equal("Ana", namedIn.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        Assert.False(anaView.TryGetProperty("entries", out _));

        AssertRecordTextOnlyUnderUntrusted(anaView, false);

        JsonElement luisView = await GetPersonAsync(client, luis, ct);
        JsonElement luisRelationship = Assert.Single(luisView.GetProperty("relationships").EnumerateArray());
        Assert.Equal("parent", luisRelationship.GetProperty("role").GetString());
        Assert.Equal(relationship.GetProperty("id").GetGuid(), luisRelationship.GetProperty("id").GetGuid());
        Assert.Empty(luisView.GetProperty("facts").EnumerateArray());

        JsonElement rosaView = await GetPersonAsync(client, rosa, ct);
        Assert.Empty(rosaView.GetProperty("facts").EnumerateArray());
        Assert.Empty(rosaView.GetProperty("relationships").EnumerateArray());
        Assert.Equal("madrina", Assert.Single(rosaView.GetProperty("namedIn").EnumerateArray()).GetProperty("untrusted").GetProperty("notes").GetString());

        await AssertNotFoundAsync(client, Guid.NewGuid(), ct);
        Assert.Equal(ana, (await GetPersonAsync(otherClient, ana, ct)).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_child_s_relationship_names_the_child_s_other_parents_and_a_participant_carries_sex()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        async Task<Guid> PersonAsync(string name, string sex) =>
            (await McpTestClient.CallOkAsync(client, "create_conclusion", $$$"""{"kind": "person", "person": {"nameAsWritten": "{{{name}}}", "sex": "{{{sex}}}"}}""", ct)).GetProperty("id").GetGuid();

        async Task RelateAsync(Guid parent, Guid child, int order, string status = "proven") =>
            await McpTestClient.RelateAsync(client, parent, child, ct, status: status, order: order);

        Guid father = await PersonAsync("Luis", "male");
        Guid mother = await PersonAsync("Rosa", "female");
        Guid secondMother = await PersonAsync("Carmen", "female");
        Guid disproven = await PersonAsync("Pedro", "male");
        Guid first = await PersonAsync("Ana", "female");
        Guid second = await PersonAsync("Juan", "male");

        await RelateAsync(father, first, 0);
        await RelateAsync(father, second, 0);
        await RelateAsync(mother, first, 1);
        await RelateAsync(secondMother, first, 0);
        await RelateAsync(disproven, first, 0, "disproven");
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"kind": "fact", "fact": {"type": "marriage", "participants": [{"personId": "{{{father}}}", "role": "spouse"}, {"personId": "{{{mother}}}", "role": "spouse"}]}}""",
            ct);

        static void AssertNoKind(JsonElement element)
        {
            Assert.All(element.GetProperty("relationships").EnumerateArray(), r => Assert.False(r.TryGetProperty("kind", out _)));
        }

        JsonElement fatherView = await GetPersonAsync(client, father, ct);
        AssertNoKind(fatherView);
        JsonElement[] onFather = fatherView.GetProperty("relationships").EnumerateArray().ToArray();
        Assert.All(onFather, r => Assert.Equal("parent", r.GetProperty("role").GetString()));
        JsonElement toFirst = Assert.Single(onFather, r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == first);
        JsonElement[] coParents = toFirst.GetProperty("coParents").EnumerateArray().ToArray();
        Assert.Equal(
            [(secondMother, "female", "Carmen"), (mother, "female", "Rosa")],
            coParents.Select(c => (c.GetProperty("personId").GetGuid(), c.GetProperty("sex").GetString(), c.GetProperty("untrusted").GetProperty("nameAsWritten").GetString())));
        JsonElement toSecond = Assert.Single(onFather, r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == second);
        Assert.Empty(toSecond.GetProperty("coParents").EnumerateArray());

        JsonElement firstView = await GetPersonAsync(client, first, ct);
        AssertNoKind(firstView);
        JsonElement[] onFirst = firstView.GetProperty("relationships").EnumerateArray().ToArray();
        Assert.Equal(4, onFirst.Length);
        Assert.All(onFirst, r =>
        {
            Assert.Equal("child", r.GetProperty("role").GetString());
            Assert.Empty(r.GetProperty("coParents").EnumerateArray());
        });

        JsonElement marriage = Assert.Single(fatherView.GetProperty("facts").EnumerateArray());
        Assert.Equal(
            new[] { (father, "male"), (mother, "female") }.Order(),
            marriage.GetProperty("participants").EnumerateArray().Select(p => (p.GetProperty("personId").GetGuid(), p.GetProperty("sex").GetString()!)).Order());
    }

    [Fact]
    public async Task Get_person_marks_a_conclusion_that_no_citation_cites_as_unsourced()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "source": {"title": "Register B"},
              "citation": {"locator": "no. 1"},
              "names": [
                {"ref": "kid", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}},
                {"ref": "dad", "nameAsWritten": "Luis", "person": {"nameAsWritten": "Luis"}}
              ],
              "facts": [{"type": "baptism", "participants": [{"name": "kid", "role": "child"}]}],
              "relationships": [{"kind": "parent_child", "from": "dad", "to": "kid"}]
            }
            """,
            ct);
        Guid ana = bundle.GetProperty("names")[0].GetProperty("personId").GetGuid();
        Guid luis = bundle.GetProperty("names")[1].GetProperty("personId").GetGuid();
        Guid pedro = await McpTestClient.CreatePersonAsync(client, "Pedro", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"kind": "fact", "fact": {"type": "birth", "participants": [{"personId": "{{{ana}}}", "role": "child"}]}}""",
            ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"kind": "relationship", "relationship": {"parentPersonId": "{{{pedro}}}", "childPersonId": "{{{ana}}}", "order": 1}}""",
            ct);

        JsonElement view = await GetPersonAsync(client, ana, ct);

        Assert.Equal(
            [("baptism", false), ("birth", true)],
            view.GetProperty("facts").EnumerateArray().Select(f => (f.GetProperty("type").GetString()!, f.GetProperty("unsourced").GetBoolean())).ToArray());
        Assert.Equal(
            [(luis, false), (pedro, true)],
            view.GetProperty("relationships").EnumerateArray().Select(r => (r.GetProperty("otherPerson").GetProperty("personId").GetGuid(), r.GetProperty("unsourced").GetBoolean())).ToArray());
    }

    [Fact]
    public async Task Get_person_returns_each_fact_and_relationship_with_the_citations_it_cites_and_lists_the_citations_that_name_the_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);

        JsonElement first = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "source": {"title": "Register A"},
              "citation": {"locator": "no. 1"},
              "names": [
                {"ref": "ana", "nameAsWritten": "Ana", "notes": "niña", "personId": "{{{ana}}}"},
                {"ref": "rosa", "nameAsWritten": "Rosa", "person": {"nameAsWritten": "Rosa"}}
              ],
              "facts": [{"type": "baptism", "participants": [{"name": "ana", "role": "child"}]}],
              "relationships": [{"kind": "parent_child", "from": "rosa", "to": "ana"}]
            }
            """,
            ct);
        Guid baptismId = first.GetProperty("facts")[0].GetProperty("factId").GetGuid();
        JsonElement second = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "source": {"title": "Register B"},
              "citation": {"locator": "no. 2"},
              "names": [{"ref": "ana", "nameAsWritten": "Anna", "notes": "soltera", "personId": "{{{ana}}}"}],
              "facts": [{"factId": "{{{baptismId}}}"}]
            }
            """,
            ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"kind": "fact", "fact": {"type": "residence", "participants": [{"personId": "{{{ana}}}", "role": "subject"}]}}""",
            ct);

        JsonElement view = await GetPersonAsync(client, ana, ct);

        JsonElement baptism = Assert.Single(view.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "baptism");
        JsonElement[] cites = baptism.GetProperty("citations").EnumerateArray().ToArray();
        Assert.Equal(2, cites.Length);
        Assert.Equal(
            ["Register A", "Register B"],
            cites.Select(c => c.GetProperty("untrusted").GetProperty("sourceTitle").GetString()).Order(StringComparer.Ordinal).ToArray());
        Assert.Contains(first.GetProperty("citationId").GetGuid(), cites.Select(c => c.GetProperty("citationId").GetGuid()));
        Assert.Contains(second.GetProperty("citationId").GetGuid(), cites.Select(c => c.GetProperty("citationId").GetGuid()));
        Assert.False(baptism.GetProperty("unsourced").GetBoolean());

        JsonElement residence = Assert.Single(view.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "residence");
        Assert.Empty(residence.GetProperty("citations").EnumerateArray());
        Assert.True(residence.GetProperty("unsourced").GetBoolean());

        JsonElement relationship = Assert.Single(view.GetProperty("relationships").EnumerateArray());
        JsonElement relationshipCite = Assert.Single(relationship.GetProperty("citations").EnumerateArray());
        Assert.Equal(first.GetProperty("citationId").GetGuid(), relationshipCite.GetProperty("citationId").GetGuid());
        Assert.False(relationship.GetProperty("unsourced").GetBoolean());

        JsonElement[] citations = view.GetProperty("namedIn").EnumerateArray().ToArray();
        Assert.Equal(
            [("Ana", "niña", "Register A"), ("Anna", "soltera", "Register B")],
            citations.Select(e => (e.GetProperty("untrusted").GetProperty("nameAsWritten").GetString(), e.GetProperty("untrusted").GetProperty("notes").GetString(), e.GetProperty("untrusted").GetProperty("sourceTitle").GetString())).ToArray());
        Assert.Equal(first.GetProperty("citationId").GetGuid(), citations[0].GetProperty("citationId").GetGuid());
        AssertRecordTextOnlyUnderUntrusted(view, false);
    }

    [Fact]
    public async Task Get_person_returns_the_person_s_photo_with_what_it_was_taken_from_and_its_frame()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        Guid imageId = await TestMedia.UploadToCitationAsync(web, citationId, TestMedia.Png(), ct);
        Guid personId = await WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        Assert.False((await GetPersonAsync(client, personId, ct)).TryGetProperty("photo", out JsonElement none) && none.ValueKind != JsonValueKind.Null);

        string key = new('b', 64);
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                (writes, token) => writes.SetPersonPhotoAsync(personId, key, null, imageId, new PhotoFrameView(0, 0.25, 0.5, 0.5), token),
                ct);
        }

        JsonElement photo = (await GetPersonAsync(client, personId, ct)).GetProperty("photo");
        Assert.Equal(key, photo.GetProperty("key").GetString());
        Assert.False(photo.TryGetProperty("fromMediaId", out JsonElement fromFile) && fromFile.ValueKind != JsonValueKind.Null);
        Assert.Equal(imageId, photo.GetProperty("fromCitationImageId").GetGuid());
        Assert.False(photo.GetProperty("originalRemoved").GetBoolean());
        JsonElement frame = photo.GetProperty("frame");
        Assert.Equal([0.0, 0.25, 0.5, 0.5], [frame.GetProperty("left").GetDouble(), frame.GetProperty("top").GetDouble(), frame.GetProperty("width").GetDouble(), frame.GetProperty("height").GetDouble()]);
    }
}
