using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpGetPersonTests(PostgresFixture postgres)
{
    private static readonly string[] RecordTextNames =
        ["nameAsWritten", "roleAsWritten", "dateAsWritten", "placeAsWritten", "value", "informant", "sourceTitle"];

    private static async Task<JsonElement> GetPersonAsync(McpClient client, Guid treeId, Guid personId, CancellationToken ct) =>
        await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{personId}}}"}""", ct);

    private static async Task AssertNotFoundAsync(McpClient client, Guid treeId, Guid personId, CancellationToken ct)
    {
        CallToolResult result = await McpTestClient.CallJsonAsync(
            client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{personId}}}"}""", ct);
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
    public async Task Get_person_returns_names_facts_relationships_and_evidence_with_record_text_marked_untrusted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (string readToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly, userName: user.UserName);
        (string otherToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await using McpClient readClient = await McpTestClient.ConnectAsync(factory, readToken);
        await using McpClient otherClient = await McpTestClient.ConnectAsync(factory, otherToken);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid otherTreeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid strangerInOtherTree = await McpTestClient.CreatePersonAsync(client, otherTreeId, "Elsewhere", ct);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register A"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "recordPersons": [{"ref": "kid", "nameAsWritten": "Ana"}, {"ref": "dad", "nameAsWritten": "Luis"}, {"ref": "gp", "nameAsWritten": "Rosa"}],
              "claims": [
                {"type": "baptism", "value": "solemnemente", "dateAsWritten": "1 de mayo", "placeAsWritten": "Iglesia X", "informant": "the priest", "participants": [
                  {"recordPerson": "kid", "role": "child", "principal": true},
                  {"recordPerson": "gp", "role": "godparent", "roleAsWritten": "madrina"}
                ]},
                {"type": "parent_child", "participants": [
                  {"recordPerson": "dad", "role": "parent"},
                  {"recordPerson": "kid", "role": "child"}
                ]}
              ]
            }
            """,
            ct);
        Dictionary<string, Guid> rp = bundle.GetProperty("recordPersons").EnumerateArray()
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("id").GetGuid());
        Guid citationId = bundle.GetProperty("citationId").GetGuid();
        Guid sourceId = bundle.GetProperty("sourceId").GetGuid();
        Guid baptismClaim = bundle.GetProperty("claimIds")[0].GetGuid();
        Guid parentChildClaim = bundle.GetProperty("claimIds")[1].GetGuid();
        Guid ana = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        Guid luis = await McpTestClient.CreatePersonAsync(client, treeId, "Luis", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, treeId, "Rosa", ct);
        await McpTestClient.LinkAsync(client, treeId, rp["kid"], ana, ct);
        await McpTestClient.LinkAsync(client, treeId, rp["dad"], luis, ct);
        await McpTestClient.LinkAsync(client, treeId, rp["gp"], rosa, ct);
        await McpTestClient.CallOkAsync(client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{baptismClaim}}}"}""", ct);
        await McpTestClient.CallOkAsync(client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{parentChildClaim}}}"}""", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "birth", "participants": [{"personId": "{{{ana}}}", "role": "child", "principal": true}]}}""",
            ct);

        JsonElement anaView = await GetPersonAsync(readClient, treeId, ana, ct);
        Assert.Equal(ana, anaView.GetProperty("id").GetGuid());
        Assert.True(anaView.TryGetProperty("sex", out _));
        Assert.True(anaView.TryGetProperty("livingStatus", out _));
        JsonElement name = Assert.Single(anaView.GetProperty("names").EnumerateArray());
        Assert.Equal("Ana", name.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        JsonElement[] facts = anaView.GetProperty("facts").EnumerateArray().ToArray();
        Assert.Equal(2, facts.Length);
        JsonElement baptism = Assert.Single(facts, f => f.GetProperty("type").GetString() == "baptism");
        JsonElement fact = baptism.GetProperty("untrusted");
        Assert.Equal(("solemnemente", "1 de mayo", "Iglesia X"), (fact.GetProperty("value").GetString(), fact.GetProperty("dateAsWritten").GetString(), fact.GetProperty("placeAsWritten").GetString()));
        JsonElement[] participants = baptism.GetProperty("participants").EnumerateArray().ToArray();
        Assert.Equal(2, participants.Length);
        Assert.Equal((ana, "child", true, "Ana"), (participants[0].GetProperty("personId").GetGuid(), participants[0].GetProperty("role").GetString(), participants[0].GetProperty("principal").GetBoolean(), participants[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString()));
        Assert.Equal((rosa, "godparent", false, "madrina", "Rosa"), (participants[1].GetProperty("personId").GetGuid(), participants[1].GetProperty("role").GetString(), participants[1].GetProperty("principal").GetBoolean(), participants[1].GetProperty("untrusted").GetProperty("roleAsWritten").GetString(), participants[1].GetProperty("untrusted").GetProperty("nameAsWritten").GetString()));
        JsonElement support = Assert.Single(baptism.GetProperty("support").EnumerateArray());
        Assert.Equal(baptismClaim, support.GetProperty("claimId").GetGuid());
        Assert.Equal(("baptism", "supports", citationId, sourceId), (support.GetProperty("claimType").GetString(), support.GetProperty("stance").GetString(), support.GetProperty("citationId").GetGuid(), support.GetProperty("sourceId").GetGuid()));
        Assert.Equal(("the priest", "Register A"), (support.GetProperty("untrusted").GetProperty("informant").GetString(), support.GetProperty("untrusted").GetProperty("sourceTitle").GetString()));
        JsonElement birth = Assert.Single(facts, f => f.GetProperty("type").GetString() == "birth");
        Assert.Empty(birth.GetProperty("support").EnumerateArray());

        JsonElement relationship = Assert.Single(anaView.GetProperty("relationships").EnumerateArray());
        Assert.Equal("child", relationship.GetProperty("role").GetString());
        Assert.Equal(luis, relationship.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        Assert.Equal("Luis", relationship.GetProperty("otherPerson").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(parentChildClaim, Assert.Single(relationship.GetProperty("support").EnumerateArray()).GetProperty("claimId").GetGuid());

        JsonElement linked = Assert.Single(anaView.GetProperty("recordPersons").EnumerateArray());
        Assert.Equal(rp["kid"], linked.GetProperty("recordPersonId").GetGuid());
        Assert.Equal("Ana", linked.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        AssertRecordTextOnlyUnderUntrusted(anaView, false);

        JsonElement luisView = await GetPersonAsync(readClient, treeId, luis, ct);
        JsonElement luisRelationship = Assert.Single(luisView.GetProperty("relationships").EnumerateArray());
        Assert.Equal("parent", luisRelationship.GetProperty("role").GetString());
        Assert.Equal(relationship.GetProperty("id").GetGuid(), luisRelationship.GetProperty("id").GetGuid());
        Assert.Empty(luisView.GetProperty("facts").EnumerateArray());

        JsonElement rosaView = await GetPersonAsync(readClient, treeId, rosa, ct);
        Assert.Equal(baptism.GetProperty("id").GetGuid(), Assert.Single(rosaView.GetProperty("facts").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Empty(rosaView.GetProperty("relationships").EnumerateArray());

        await AssertNotFoundAsync(readClient, treeId, strangerInOtherTree, ct);
        await AssertNotFoundAsync(readClient, treeId, Guid.NewGuid(), ct);
        await AssertNotFoundAsync(otherClient, treeId, ana, ct);
    }

    [Fact]
    public async Task Get_person_marks_a_conclusion_with_no_supporting_claim_as_unsourced()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register B"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "recordPersons": [{"ref": "kid", "nameAsWritten": "Ana"}, {"ref": "dad", "nameAsWritten": "Luis"}],
              "claims": [
                {"type": "baptism", "participants": [{"recordPerson": "kid", "role": "child", "principal": true}]},
                {"type": "parent_child", "participants": [
                  {"recordPerson": "dad", "role": "parent"},
                  {"recordPerson": "kid", "role": "child"}
                ]}
              ]
            }
            """,
            ct);
        Dictionary<string, Guid> rp = bundle.GetProperty("recordPersons").EnumerateArray()
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("id").GetGuid());
        Guid ana = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        Guid luis = await McpTestClient.CreatePersonAsync(client, treeId, "Luis", ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, treeId, "Pedro", ct);
        await McpTestClient.LinkAsync(client, treeId, rp["kid"], ana, ct);
        await McpTestClient.LinkAsync(client, treeId, rp["dad"], luis, ct);
        await McpTestClient.CallOkAsync(client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{bundle.GetProperty("claimIds")[0].GetGuid()}}}"}""", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "birth", "participants": [{"personId": "{{{ana}}}", "role": "child", "principal": true}]}}""",
            ct);
        await McpTestClient.CallOkAsync(client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{bundle.GetProperty("claimIds")[1].GetGuid()}}}"}""", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "relationship", "relationship": {"parentPersonId": "{{{pedro}}}", "childPersonId": "{{{ana}}}", "order": 1}}""",
            ct);

        JsonElement view = await GetPersonAsync(client, treeId, ana, ct);

        Assert.Equal(
            [("baptism", false), ("birth", true)],
            view.GetProperty("facts").EnumerateArray().Select(f => (f.GetProperty("type").GetString()!, f.GetProperty("unsourced").GetBoolean())).ToArray());
        Assert.Equal(
            [(luis, false), (pedro, true)],
            view.GetProperty("relationships").EnumerateArray().Select(r => (r.GetProperty("otherPerson").GetProperty("personId").GetGuid(), r.GetProperty("unsourced").GetBoolean())).ToArray());
    }

    [Fact]
    public async Task Get_person_returns_each_fact_and_relationship_with_the_entries_it_cites_and_lists_the_entries_that_name_the_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid ana = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);

        JsonElement first = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register A"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "names": [
                {"ref": "ana", "nameAsWritten": "Ana", "description": "niña", "personId": "{{{ana}}}"},
                {"ref": "rosa", "nameAsWritten": "Rosa", "person": {"nameAsWritten": "Rosa"}}
              ],
              "facts": [{"type": "baptism", "participants": [{"name": "ana", "role": "child"}], "quote": "bautizó"}],
              "relationships": [{"kind": "parent_child", "from": "rosa", "to": "ana", "quote": "hija de"}]
            }
            """,
            ct);
        Guid baptismId = first.GetProperty("facts")[0].GetProperty("factId").GetGuid();
        JsonElement second = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register B"},
              "citation": {"film": "F", "imageNumber": "2", "entryNumber": "1"},
              "names": [{"ref": "ana", "nameAsWritten": "Anna", "description": "soltera", "personId": "{{{ana}}}"}],
              "facts": [{"factId": "{{{baptismId}}}", "quote": "bautizada", "note": "later copy"}]
            }
            """,
            ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "residence", "participants": [{"personId": "{{{ana}}}", "role": "subject", "principal": true}]}}""",
            ct);

        JsonElement view = await GetPersonAsync(client, treeId, ana, ct);

        JsonElement baptism = Assert.Single(view.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "baptism");
        JsonElement[] cites = baptism.GetProperty("citations").EnumerateArray().ToArray();
        Assert.Equal(2, cites.Length);
        Assert.Equal(
            [("bautizó", null, "Register A"), ("bautizada", "later copy", "Register B")],
            cites.Select(c => (c.GetProperty("untrusted").GetProperty("quote").GetString(), (c.GetProperty("untrusted").TryGetProperty("note", out JsonElement note) ? note.GetString() : null), c.GetProperty("untrusted").GetProperty("sourceTitle").GetString()))
                .OrderBy(c => c.Item3, StringComparer.Ordinal).ToArray());
        Assert.Contains(first.GetProperty("citationId").GetGuid(), cites.Select(c => c.GetProperty("citationId").GetGuid()));
        Assert.Contains(second.GetProperty("citationId").GetGuid(), cites.Select(c => c.GetProperty("citationId").GetGuid()));
        Assert.False(baptism.GetProperty("unsourced").GetBoolean());

        JsonElement residence = Assert.Single(view.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "residence");
        Assert.Empty(residence.GetProperty("citations").EnumerateArray());
        Assert.True(residence.GetProperty("unsourced").GetBoolean());

        JsonElement relationship = Assert.Single(view.GetProperty("relationships").EnumerateArray());
        JsonElement relationshipCite = Assert.Single(relationship.GetProperty("citations").EnumerateArray());
        Assert.Equal("hija de", relationshipCite.GetProperty("untrusted").GetProperty("quote").GetString());
        Assert.False(relationship.GetProperty("unsourced").GetBoolean());

        JsonElement[] entries = view.GetProperty("entries").EnumerateArray().ToArray();
        Assert.Equal(
            [("Ana", "niña", "Register A"), ("Anna", "soltera", "Register B")],
            entries.Select(e => (e.GetProperty("untrusted").GetProperty("nameAsWritten").GetString(), e.GetProperty("untrusted").GetProperty("description").GetString(), e.GetProperty("untrusted").GetProperty("sourceTitle").GetString())).ToArray());
        Assert.Equal(first.GetProperty("citationId").GetGuid(), entries[0].GetProperty("citationId").GetGuid());
        AssertRecordTextOnlyUnderUntrusted(view, false);
    }
}