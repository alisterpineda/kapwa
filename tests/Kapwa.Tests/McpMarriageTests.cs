using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class McpMarriageTests(PostgresFixture postgres)
{
    private static string MarriageBundle(Guid treeId, string claimParticipants, string recordPersons) =>
        $$$"""
        {
          "treeId": "{{{treeId}}}",
          "source": {"title": "Marriage Register"},
          "citation": {"film": "F", "imageNumber": "1", "entryNumber": "85"},
          "recordPersons": [{{{recordPersons}}}],
          "claims": [{"type": "marriage", "participants": [{{{claimParticipants}}}]}]
        }
        """;

    [Fact]
    public async Task A_marriage_claim_promotes_to_one_fact_with_two_principal_spouses()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        TestDb testDb = new(connectionString);

        string[] refs = ["groom", "bride", "priest", "w1", "w2"];
        string recordPersons = string.Join(", ", refs.Select(r => $$"""{"ref": "{{r}}"}"""));
        const string Groom = """{"recordPerson": "groom", "role": "spouse", "principal": true}""";
        const string Bride = """{"recordPerson": "bride", "role": "spouse", "principal": true}""";
        const string Priest = """{"recordPerson": "priest", "role": "officiant"}""";
        const string W1 = """{"recordPerson": "w1", "role": "witness"}""";
        const string W2 = """{"recordPerson": "w2", "role": "witness"}""";

        JsonElement loaded = await McpTestClient.CallOkAsync(
            client, "add_source_bundle", MarriageBundle(treeId, string.Join(", ", Groom, Bride, Priest, W1, W2), recordPersons), ct);
        Dictionary<string, Guid> rp = loaded.GetProperty("recordPersons").EnumerateArray()
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("id").GetGuid());
        Guid claimId = loaded.GetProperty("claimIds")[0].GetGuid();

        Dictionary<string, Guid> persons = [];
        foreach (string name in refs)
        {
            persons[name] = await McpTestClient.CreatePersonAsync(client, treeId, name, ct);
            await McpTestClient.LinkAsync(client, treeId, rp[name], persons[name], ct);
        }

        JsonElement promoted = await McpTestClient.CallOkAsync(
            client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}"}""", ct);
        Guid factId = promoted.GetProperty("conclusionId").GetGuid();

        foreach (string spouse in new[] { "groom", "bride" })
        {
            JsonElement view = await McpTestClient.CallOkAsync(
                client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{persons[spouse]}}}"}""", ct);
            JsonElement fact = Assert.Single(view.GetProperty("facts").EnumerateArray());
            Assert.Equal(factId, fact.GetProperty("id").GetGuid());
            JsonElement[] participants = fact.GetProperty("participants").EnumerateArray().ToArray();
            Assert.Equal(5, participants.Length);
            JsonElement[] principals = participants.Where(p => p.GetProperty("principal").GetBoolean()).ToArray();
            Assert.Equal(2, principals.Length);
            Assert.All(principals, p => Assert.Equal("spouse", p.GetProperty("role").GetString()));
        }

        long claimsBefore = await testDb.CountAsync("""SELECT count(*) FROM "Claims" """, ct);
        long factsBefore = await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct);

        await RefuseBundleAsync(client, treeId, Groom + ", " + Priest, "one principal", ct);
        await RefuseBundleAsync(
            client, treeId, string.Join(", ", Groom, Bride, """{"recordPerson": "priest", "role": "spouse", "principal": true}"""), "three principals", ct);
        await RefuseBundleAsync(
            client, treeId, Groom + ", " + """{"recordPerson": "bride", "role": "witness", "principal": true}""", "a witness principal", ct);

        await McpTestClient.AssertRefusedAsync(
            client,
            "create_conclusion",
            $$$"""
            {"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "marriage",
              "participants": [{"personId": "{{{persons["groom"]}}}", "role": "spouse", "principal": true}]}}
            """,
            "invalid_participants",
            ct);

        await McpTestClient.AssertRefusedAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Baptism Register"},
              "citation": {"film": "F", "imageNumber": "2", "entryNumber": "1"},
              "recordPersons": [{"ref": "a"}, {"ref": "b"}],
              "claims": [{"type": "baptism", "participants": [
                {"recordPerson": "a", "role": "child", "principal": true},
                {"recordPerson": "b", "role": "child", "principal": true}
              ]}]
            }
            """,
            "invalid_participants",
            ct);

        Assert.Equal(claimsBefore, await testDb.CountAsync("""SELECT count(*) FROM "Claims" """, ct));
        Assert.Equal(factsBefore, await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct));
    }

    [Fact]
    public async Task A_marriage_of_one_person_to_themselves_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        TestDb testDb = new(connectionString);
        const string Groom = """{"recordPerson": "groom", "role": "spouse", "principal": true}""";
        const string Bride = """{"recordPerson": "bride", "role": "spouse", "principal": true}""";
        const string RecordPersons = """{"ref": "groom"}, {"ref": "bride"}""";

        // The same record-person as both spouses of a claim.
        await McpTestClient.AssertRefusedAsync(
            client, "add_source_bundle", MarriageBundle(treeId, Groom + ", " + Groom, RecordPersons), "invalid_participants", ct);
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "Claims" """, ct));

        // The same person as both spouses of a fact.
        Guid person = await McpTestClient.CreatePersonAsync(client, treeId, "Antonio", ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "create_conclusion",
            $$$"""
            {"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "marriage", "participants": [
              {"personId": "{{{person}}}", "role": "spouse", "principal": true},
              {"personId": "{{{person}}}", "role": "spouse", "principal": true}]}}
            """,
            "invalid_participants",
            ct);

        // Two record-persons of a claim that are linked to one person.
        JsonElement loaded = await McpTestClient.CallOkAsync(
            client, "add_source_bundle", MarriageBundle(treeId, Groom + ", " + Bride, RecordPersons), ct);
        foreach (JsonElement recordPerson in loaded.GetProperty("recordPersons").EnumerateArray())
        {
            await McpTestClient.LinkAsync(client, treeId, recordPerson.GetProperty("id").GetGuid(), person, ct);
        }

        await McpTestClient.AssertRefusedAsync(
            client,
            "promote_claim",
            $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{loaded.GetProperty("claimIds")[0].GetGuid()}}}"}""",
            "invalid_participants",
            ct);
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct));
    }

    [Fact]
    public async Task A_couple_claim_promotes_to_a_couple_relationship_each_spouse_sees_as_spouse()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        TestDb testDb = new(connectionString);

        const string Left = """{"recordPerson": "left", "role": "spouse"}""";
        const string Right = """{"recordPerson": "right", "role": "spouse"}""";

        string CoupleBundle(string participants, string entry) =>
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Couple Register"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "{{{entry}}}"},
              "recordPersons": [{"ref": "left"}, {"ref": "right"}, {"ref": "extra"}],
              "claims": [{"type": "couple", "participants": [{{{participants}}}]}]
            }
            """;

        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_source_bundle", CoupleBundle(Left + ", " + Right, "1"), ct);
        Dictionary<string, Guid> rp = loaded.GetProperty("recordPersons").EnumerateArray()
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("id").GetGuid());
        Guid claimId = loaded.GetProperty("claimIds")[0].GetGuid();

        Guid a = await McpTestClient.CreatePersonAsync(client, treeId, "A", ct);
        Guid b = await McpTestClient.CreatePersonAsync(client, treeId, "B", ct);
        Guid c = await McpTestClient.CreatePersonAsync(client, treeId, "C", ct);
        await McpTestClient.LinkAsync(client, treeId, rp["left"], a, ct);
        await McpTestClient.LinkAsync(client, treeId, rp["right"], b, ct);

        JsonElement promoted = await McpTestClient.CallOkAsync(
            client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}"}""", ct);
        Assert.Equal("relationship", promoted.GetProperty("conclusionKind").GetString());
        Guid coupleId = promoted.GetProperty("conclusionId").GetGuid();

        async Task<JsonElement> RelationshipOfAsync(Guid personId)
        {
            JsonElement view = await McpTestClient.CallOkAsync(
                client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{personId}}}"}""", ct);
            return Assert.Single(view.GetProperty("relationships").EnumerateArray());
        }

        foreach ((Guid self, Guid other) in new[] { (a, b), (b, a) })
        {
            JsonElement relationship = await RelationshipOfAsync(self);
            Assert.Equal(coupleId, relationship.GetProperty("id").GetGuid());
            Assert.Equal("couple", relationship.GetProperty("kind").GetString());
            Assert.Equal("marriage", relationship.GetProperty("relationshipType").GetString());
            Assert.True(!relationship.TryGetProperty("status", out JsonElement status) || status.ValueKind == JsonValueKind.Null);
            Assert.Equal("spouse", relationship.GetProperty("role").GetString());
            Assert.Equal(other, relationship.GetProperty("otherPerson").GetProperty("personId").GetGuid());
            Assert.Equal(claimId, Assert.Single(relationship.GetProperty("support").EnumerateArray()).GetProperty("claimId").GetGuid());
        }

        JsonElement unsourced = await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "couple", "couple": {"firstPersonId": "{{{a}}}", "secondPersonId": "{{{c}}}", "relationshipType": "unknown"}}""",
            ct);
        Guid acId = unsourced.GetProperty("id").GetGuid();
        JsonElement parentChild = await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "relationship", "relationship": {"parentPersonId": "{{{a}}}", "childPersonId": "{{{b}}}"}}""",
            ct);
        Guid parentChildId = parentChild.GetProperty("id").GetGuid();

        JsonElement cView = await McpTestClient.CallOkAsync(
            client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{c}}}"}""", ct);
        JsonElement cRelationship = Assert.Single(cView.GetProperty("relationships").EnumerateArray());
        Assert.Equal("couple", cRelationship.GetProperty("kind").GetString());
        Assert.Equal("unknown", cRelationship.GetProperty("relationshipType").GetString());
        Assert.Equal("spouse", cRelationship.GetProperty("role").GetString());
        Assert.Empty(cRelationship.GetProperty("support").EnumerateArray());

        long relationshipsBefore = await testDb.CountAsync("""SELECT count(*) FROM "Relationships" """, ct);
        long claimsBefore = await testDb.CountAsync("""SELECT count(*) FROM "Claims" """, ct);
        long linksBefore = await testDb.CountAsync("""SELECT count(*) FROM "SupportLinks" """, ct);

        await McpTestClient.AssertRefusedAsync(
            client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}", "targetId": "{{{acId}}}"}""", "support_inconsistent", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}", "targetId": "{{{parentChildId}}}"}""", "support_inconsistent", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}", "relationshipType": "adopted"}""", "invalid_value", ct);

        await McpTestClient.AssertRefusedAsync(
            client, "add_source_bundle", CoupleBundle(Left + ", " + Right + ", " + """{"recordPerson": "extra", "role": "spouse"}""", "2"), "invalid_participants", ct);
        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", CoupleBundle(Left + ", " + Left, "3"), "invalid_participants", ct);

        await McpTestClient.AssertRefusedAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "couple", "couple": {"firstPersonId": "{{{a}}}", "secondPersonId": "{{{a}}}"}}""",
            "invalid_relationship",
            ct);

        Assert.Equal(relationshipsBefore, await testDb.CountAsync("""SELECT count(*) FROM "Relationships" """, ct));
        Assert.Equal(claimsBefore, await testDb.CountAsync("""SELECT count(*) FROM "Claims" """, ct));
        Assert.Equal(linksBefore, await testDb.CountAsync("""SELECT count(*) FROM "SupportLinks" """, ct));
    }

    private static async Task RefuseBundleAsync(McpClient client, Guid treeId, string claimParticipants, string title, CancellationToken ct)
    {
        string recordPersons = """{"ref": "groom"}, {"ref": "bride"}, {"ref": "priest"}""";
        string json = MarriageBundle(treeId, claimParticipants, recordPersons).Replace("Marriage Register", title, StringComparison.Ordinal);
        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", json, "invalid_participants", ct);
    }
}