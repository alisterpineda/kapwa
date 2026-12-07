using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpConclusionTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Create_conclusion_stores_notes_on_a_fact_and_on_a_relationship()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid parent = await McpTestClient.CreatePersonAsync(client, "Luis Cruz", ct);
        Guid child = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);

        await McpTestClient.CallOkAsync(client, "create_conclusion", $$$"""
            {"kind": "fact", "fact": {"type": "birth", "notes": "Born before the move.",
              "participants": [{"personId": "{{{child}}}", "role": "child"}]}}
            """, ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", $$$"""
            {"kind": "relationship", "relationship": {"parentPersonId": "{{{parent}}}", "childPersonId": "{{{child}}}", "notes": "Named as father in two records."}}
            """, ct);

        JsonElement person = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{child}}}"}""", ct);
        JsonElement fact = Assert.Single(person.GetProperty("facts").EnumerateArray());
        Assert.Equal("Born before the move.", fact.GetProperty("untrusted").GetProperty("notes").GetString());
        JsonElement relationship = Assert.Single(person.GetProperty("relationships").EnumerateArray());
        Assert.Equal("Named as father in two records.", relationship.GetProperty("untrusted").GetProperty("notes").GetString());
    }

    [Fact]
    public async Task Create_conclusion_creates_an_unsourced_person_fact_or_relationship()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        async Task<CallToolResult> CallAsync(string json) =>
            await McpTestClient.CallJsonAsync(client, "create_conclusion", json, ct);

        CallToolResult luisResult = await CallAsync($$$"""{"kind": "person", "person": {"nameAsWritten": "Luis Cruz", "sex": "male"}}""");
        CallToolResult anaResult = await CallAsync($$$"""{"kind": "person", "person": {"nameAsWritten": "Ana Cruz"}}""");
        Assert.NotEqual(true, luisResult.IsError);
        Assert.NotEqual(true, anaResult.IsError);
        JsonElement luisContent = luisResult.StructuredContent!.Value;
        JsonElement anaContent = anaResult.StructuredContent!.Value;
        Assert.Equal("person", luisContent.GetProperty("kind").GetString());
        Assert.Equal("person", anaContent.GetProperty("kind").GetString());
        Guid luisId = luisContent.GetProperty("id").GetGuid();
        Guid anaId = anaContent.GetProperty("id").GetGuid();
        Guid luisBatchId = luisContent.GetProperty("batchId").GetGuid();
        Assert.NotEqual(Guid.Empty, luisContent.GetProperty("nameId").GetGuid());
        Assert.NotEqual(Guid.Empty, anaContent.GetProperty("nameId").GetGuid());

        CallToolResult factResult = await CallAsync($$$"""
            {"kind": "fact", "fact": {"type": "birth", "dateAsWritten": "1 de mayo",
              "participants": [{"personId": "{{{anaId}}}", "role": "child"}]}}
            """);
        Assert.NotEqual(true, factResult.IsError);
        JsonElement factContent = factResult.StructuredContent!.Value;
        Assert.Equal("fact", factContent.GetProperty("kind").GetString());
        Assert.False(factContent.TryGetProperty("nameId", out JsonElement factNameId) && factNameId.ValueKind != JsonValueKind.Null);
        Guid factId = factContent.GetProperty("id").GetGuid();

        CallToolResult relationshipResult = await CallAsync($$$"""
            {"kind": "relationship", "relationship": {"parentPersonId": "{{{luisId}}}", "childPersonId": "{{{anaId}}}"}}
            """);
        Assert.NotEqual(true, relationshipResult.IsError);
        JsonElement relationshipContent = relationshipResult.StructuredContent!.Value;
        Assert.Equal("relationship", relationshipContent.GetProperty("kind").GetString());
        Guid relationshipId = relationshipContent.GetProperty("id").GetGuid();

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();

            Person luis = await db.Persons.SingleAsync(p => p.Id == luisId, ct);
            Person ana = await db.Persons.SingleAsync(p => p.Id == anaId, ct);
            Assert.Equal("male", luis.Sex);
            Assert.Equal("unknown", luis.LivingStatus);
            Assert.Equal("unknown", ana.Sex);
            PersonName luisName = await db.PersonNames.SingleAsync(n => n.PersonId == luisId, ct);
            PersonName anaName = await db.PersonNames.SingleAsync(n => n.PersonId == anaId, ct);
            Assert.Equal(0, luisName.Order);
            Assert.Equal(0, anaName.Order);
            Assert.Equal("Luis Cruz", luisName.NameAsWritten);

            List<AuditEntry> audit = await db.AuditEntries.Where(a => a.BatchId == luisBatchId).ToListAsync(ct);
            Assert.Equal(["person", "person_name"], audit.Select(a => a.RecordType).Order(StringComparer.Ordinal));

            Fact fact = await db.Facts.SingleAsync(f => f.Id == factId, ct);
            Assert.Equal("1 de mayo", fact.DateAsWritten);
            FactParticipant participant = await db.FactParticipants.SingleAsync(p => p.FactId == factId, ct);
            Assert.Equal(anaId, participant.PersonId);

            Relationship relationship = await db.Relationships.SingleAsync(r => r.Id == relationshipId, ct);
            Assert.Equal(luisId, relationship.FromPersonId);
            Assert.Equal(anaId, relationship.ToPersonId);
            Assert.Equal("birth", relationship.RelationshipType);
            Assert.Equal("proven", relationship.Status);
            Assert.Equal(0, await db.CitationLinks.CountAsync(ct));
        }

        async Task AssertRefusedAsync(string json, string code)
        {
            CallToolResult refused = await CallAsync(json);
            Assert.True(refused.IsError);
            Assert.StartsWith(code, McpTestClient.Text(refused));
        }

        await AssertRefusedAsync(
            $$$"""{"kind": "person", "person": {"nameAsWritten": "X"}, "fact": {"type": "birth", "participants": []}}""",
            "invalid_conclusion");
        await AssertRefusedAsync($$$"""{"kind": "couple"}""", "invalid_conclusion");
        await AssertRefusedAsync(
            $$$"""
            {"kind": "fact", "fact": {"type": "birth", "participants": [
              {"personId": "{{{anaId}}}", "role": "child"},
              {"personId": "{{{luisId}}}", "role": "parent"}]}}
            """,
            "invalid_participants");
        await AssertRefusedAsync(
            $$$"""{"kind": "relationship", "relationship": {"parentPersonId": "{{{anaId}}}", "childPersonId": "{{{anaId}}}"}}""",
            "invalid_relationship");
        await AssertRefusedAsync(
            $$$"""
            {"kind": "fact", "fact": {"type": "birth", "participants": [
              {"personId": "{{{Guid.NewGuid()}}}", "role": "child"}]}}
            """,
            "record_not_found");

        using IServiceScope countScope = factory.Services.CreateScope();
        KapwaDbContext countDb = countScope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Assert.Equal(2, await countDb.Persons.CountAsync(ct));
    }

    [Fact]
    public async Task A_fact_takes_one_person_or_two_spouses_and_no_witness_or_godparent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid anaId = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);
        Guid luisId = await McpTestClient.CreatePersonAsync(client, "Luis Cruz", ct);

        string Participant(Guid personId, string role) => $$$"""{"personId": "{{{personId}}}", "role": "{{{role}}}"}""";
        string FactJson(string type, params string[] participants) =>
            $$$"""{"kind": "fact", "fact": {"type": "{{{type}}}", "participants": [{{{string.Join(", ", participants)}}}]}}""";

        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("baptism", Participant(anaId, "child")), ct);
        JsonElement person = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{anaId}}}"}""", ct);
        JsonElement participant = person.GetProperty("facts").EnumerateArray().Single().GetProperty("participants").EnumerateArray().Single();
        Assert.Equal("child", participant.GetProperty("role").GetString());
        Assert.False(participant.TryGetProperty("principal", out _));

        await McpTestClient.AssertRefusedAsync(
            client, "create_conclusion", FactJson("baptism", Participant(anaId, "child"), Participant(luisId, "parent")), "invalid_participants", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_conclusion", FactJson("baptism"), "invalid_participants", ct);
        foreach (string role in new[] { "godparent", "officiant", "witness" })
        {
            await McpTestClient.AssertRefusedAsync(client, "create_conclusion", FactJson("baptism", Participant(luisId, role)), "unknown_role", ct);
        }

        await McpTestClient.CallOkAsync(
            client, "create_conclusion", FactJson("marriage", Participant(anaId, "spouse"), Participant(luisId, "spouse")), ct);
        await McpTestClient.AssertRefusedAsync(
            client, "create_conclusion", FactJson("marriage", Participant(anaId, "spouse"), Participant(anaId, "spouse")), "invalid_participants", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "create_conclusion", FactJson("marriage", Participant(anaId, "spouse")), "invalid_participants", ct);
    }

    [Fact]
    public async Task A_fact_takes_a_value_only_when_its_type_has_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid personId = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);

        string FactJson(string type, string role, string? value)
        {
            string valueJson = value is null ? "" : $$$""", "value": "{{{value}}}" """;
            return $$$"""
                {"kind": "fact", "fact": {"type": "{{{type}}}"{{{valueJson}}},
                  "participants": [{"personId": "{{{personId}}}", "role": "{{{role}}}"}]}}
                """;
        }

        await McpTestClient.AssertRefusedAsync(client, "create_conclusion", FactJson("birth", "child", "x"), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_conclusion", FactJson("residence", "subject", "Calle Real"), "invalid_value", ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("birth", "child", null), ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("occupation", "subject", "labrador"), ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("legitimacy", "child", "hijo legítimo"), ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("death", "subject", "fiebre"), ct);
        await McpTestClient.AssertRefusedAsync(client, "create_conclusion", FactJson("marital_status", "subject", "soltero"), "invalid_value", ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("marital_status", "subject", "widowed"), ct);
    }

    [Fact]
    public async Task A_death_fact_keeps_its_cause_as_its_value_and_a_burial_fact_is_read_back()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid personId = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);

        string FactJson(string type, string? value, string? date)
        {
            string valueJson = value is null ? "" : $$$""", "value": "{{{value}}}" """;
            string dateJson = date is null ? "" : $$$""", "date": "{{{date}}}" """;
            return $$$"""
                {"kind": "fact", "fact": {"type": "{{{type}}}"{{{valueJson}}}{{{dateJson}}},
                  "participants": [{"personId": "{{{personId}}}", "role": "subject"}]}}
                """;
        }

        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("death", "fiebre", "1920-03-02"), ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("burial", null, "1920-03-03"), ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("occupation", "labrador", null), ct);
        await McpTestClient.AssertRefusedAsync(client, "create_conclusion", FactJson("marital_status", "soltero", null), "invalid_value", ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", FactJson("marital_status", "widowed", null), ct);

        JsonElement person = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{personId}}}"}""", ct);
        JsonElement[] facts = person.GetProperty("facts").EnumerateArray().ToArray();
        JsonElement Fact(string type) => facts.Single(f => f.GetProperty("type").GetString() == type);

        JsonElement death = Fact("death");
        Assert.Equal("fiebre", death.GetProperty("untrusted").GetProperty("value").GetString());
        Assert.Equal("event", death.GetProperty("kind").GetString());
        Assert.Equal("1920-03-02", death.GetProperty("date").GetProperty("normalized").GetString());
        JsonElement burial = Fact("burial");
        Assert.Equal("event", burial.GetProperty("kind").GetString());
        Assert.Equal("1920-03-03", burial.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("state", Fact("occupation").GetProperty("kind").GetString());
        Assert.Equal("widowed", Fact("marital_status").GetProperty("untrusted").GetProperty("value").GetString());
        Assert.Equal(4, facts.Length);
    }

    [Fact]
    public async Task Create_conclusion_with_a_read_only_token_is_refused_before_any_other_check()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        CallToolResult refused = await McpTestClient.CallJsonAsync(
            client, "create_conclusion", $$$"""{"kind": "place"}""", ct);

        Assert.True(refused.IsError);
        Assert.StartsWith("forbidden_scope", McpTestClient.Text(refused));
    }

    [Fact]
    public async Task Create_conclusion_refuses_a_couple()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid luis = await McpTestClient.CreatePersonAsync(client, "Luis Cruz", ct);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);

        await McpTestClient.AssertRefusedAsync(
            client,
            "create_conclusion",
            $$$"""{"kind": "couple", "relationship": {"parentPersonId": "{{{luis}}}", "childPersonId": "{{{ana}}}"}}""",
            "invalid_conclusion",
            ct);

        McpClientTool tool = Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == "create_conclusion");
        Assert.False(tool.ProtocolTool.InputSchema.GetProperty("properties").TryGetProperty("couple", out _));
    }
}