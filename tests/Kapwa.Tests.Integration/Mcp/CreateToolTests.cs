using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class CreateToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Create_fact_and_create_relationship_store_their_notes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid parent = await McpTestClient.CreatePersonAsync(client, "Luis Cruz", ct);
        Guid child = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);

        await McpTestClient.CallOkAsync(client, "create_fact", $$$"""
            {"type": "birth", "notes": "Born before the move.",
              "participants": [{"personId": "{{{child}}}", "role": "child"}]}
            """, ct);
        await McpTestClient.CallOkAsync(client, "create_relationship", $$$"""
            {"parentPersonId": "{{{parent}}}", "childPersonId": "{{{child}}}", "notes": "Named as father in two records."}
            """, ct);

        JsonElement person = await McpTestClient.GetPersonAsync(client, child, ct);
        JsonElement fact = Assert.Single(person.GetProperty("facts").EnumerateArray());
        Assert.Equal("Born before the move.", fact.GetProperty("untrusted").GetProperty("notes").GetString());
        JsonElement relationship = Assert.Single(person.GetProperty("relationships").EnumerateArray());
        Assert.Equal("Named as father in two records.", relationship.GetProperty("untrusted").GetProperty("notes").GetString());
    }

    [Fact]
    public async Task Only_a_military_service_takes_a_force_unit_or_rank()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);

        async Task AssertTakesNoneAsync(string tool, string arguments, string message)
        {
            CallToolResult result = await McpTestClient.CallJsonAsync(client, tool, arguments, ct);
            Assert.True(result.IsError);
            string text = McpTestClient.Text(result);
            Assert.Contains("invalid_value", text);
            Assert.Contains(message, text);
        }

        foreach ((string name, string words) in new[] { ("militaryForce", "military force"), ("unit", "unit"), ("rank", "rank") })
        {
            await AssertTakesNoneAsync(
                "create_fact",
                $$$"""{"type": "birth", "{{{name}}}": "x", "participants": [{"personId": "{{{person}}}", "role": "child"}]}""",
                $"A birth fact takes no {words}.");
        }

        await McpTestClient.AssertRefusedAsync(
            client, "create_fact", $$$"""{"type": "military_service", "value": "x", "participants": [{"personId": "{{{person}}}", "role": "subject"}]}""", "invalid_value", ct);

        Guid occupation = await McpTestClient.AddFactAsync(client, "occupation", "subject", person, null, ct);
        await AssertTakesNoneAsync("update_fact", $$$"""{"factId": "{{{occupation}}}", "rank": "Private"}""", "takes no rank.");

        foreach (int order in new[] { 0, 1 })
        {
            await McpTestClient.CallOkAsync(
                client,
                "create_fact",
                $$$"""{"type": "military_service", "order": {{{order}}}, "participants": [{"personId": "{{{person}}}", "role": "subject"}]}""",
                ct);
        }

        JsonElement read = await McpTestClient.GetPersonAsync(client, person, ct);
        Assert.Equal(
            [0, 1],
            read.GetProperty("facts").EnumerateArray()
                .Where(f => f.GetProperty("type").GetString() == "military_service")
                .Select(f => f.GetProperty("order").GetInt32()));
    }

    [Fact]
    public async Task Create_person_fact_and_relationship_write_rows_that_cite_no_citation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement luisContent = await McpTestClient.CallOkAsync(client, "create_person", """{"nameAsWritten": "Luis Cruz", "sex": "male"}""", ct);
        JsonElement anaContent = await McpTestClient.CallOkAsync(client, "create_person", """{"nameAsWritten": "Ana Cruz"}""", ct);
        Guid luisId = luisContent.GetProperty("personId").GetGuid();
        Guid anaId = anaContent.GetProperty("personId").GetGuid();
        Guid luisBatchId = luisContent.GetProperty("batchId").GetGuid();
        Assert.NotEqual(Guid.Empty, luisContent.GetProperty("nameId").GetGuid());
        Assert.NotEqual(Guid.Empty, anaContent.GetProperty("nameId").GetGuid());

        JsonElement factContent = await McpTestClient.CallOkAsync(client, "create_fact", $$$"""
            {"type": "birth", "date": "1890", "participants": [{"personId": "{{{anaId}}}", "role": "child"}]}
            """, ct);
        Guid factId = factContent.GetProperty("factId").GetGuid();

        JsonElement relationshipContent = await McpTestClient.CallOkAsync(
            client, "create_relationship", $$$"""{"parentPersonId": "{{{luisId}}}", "childPersonId": "{{{anaId}}}"}""", ct);
        Guid relationshipId = relationshipContent.GetProperty("relationshipId").GetGuid();

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();

            Person luis = await db.Persons.SingleAsync(p => p.Id == luisId, ct);
            Person ana = await db.Persons.SingleAsync(p => p.Id == anaId, ct);
            Assert.Equal("male", luis.Sex);
            Assert.Equal("unknown", ana.Sex);
            PersonName luisName = await db.PersonNames.SingleAsync(n => n.PersonId == luisId, ct);
            PersonName anaName = await db.PersonNames.SingleAsync(n => n.PersonId == anaId, ct);
            Assert.Equal(0, luisName.Order);
            Assert.Equal(0, anaName.Order);
            Assert.Equal("Luis Cruz", luisName.NameAsWritten);

            List<AuditEntry> audit = await db.AuditEntries.Where(a => a.BatchId == luisBatchId).ToListAsync(ct);
            Assert.Equal(["person", "person_name"], audit.Select(a => a.RecordType).Order(StringComparer.Ordinal));

            Fact fact = await db.Facts.SingleAsync(f => f.Id == factId, ct);
            Assert.Equal("1890", fact.Date);
            FactParticipant participant = await db.FactParticipants.SingleAsync(p => p.FactId == factId, ct);
            Assert.Equal(anaId, participant.PersonId);

            Relationship relationship = await db.Relationships.SingleAsync(r => r.Id == relationshipId, ct);
            Assert.Equal(luisId, relationship.FromPersonId);
            Assert.Equal(anaId, relationship.ToPersonId);
            Assert.Equal("birth", relationship.RelationshipType);
            Assert.Null(relationship.Status);
            Assert.Equal(0, await db.CitationLinks.CountAsync(ct));
        }

        await McpTestClient.AssertRefusedAsync(
            client,
            "create_fact",
            $$$"""
            {"type": "birth", "participants": [
              {"personId": "{{{anaId}}}", "role": "child"},
              {"personId": "{{{luisId}}}", "role": "parent"}]}
            """,
            "invalid_participants",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client, "create_relationship", $$$"""{"parentPersonId": "{{{anaId}}}", "childPersonId": "{{{anaId}}}"}""", "invalid_relationship", ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "create_fact",
            $$$"""{"type": "birth", "participants": [{"personId": "{{{Guid.NewGuid()}}}", "role": "child"}]}""",
            "record_not_found",
            ct);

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
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid anaId = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);
        Guid luisId = await McpTestClient.CreatePersonAsync(client, "Luis Cruz", ct);

        string Participant(Guid personId, string role) => $$$"""{"personId": "{{{personId}}}", "role": "{{{role}}}"}""";
        string FactJson(string type, params string[] participants) =>
            $$$"""{"type": "{{{type}}}", "participants": [{{{string.Join(", ", participants)}}}]}""";

        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("baptism", Participant(anaId, "child")), ct);
        JsonElement person = await McpTestClient.GetPersonAsync(client, anaId, ct);
        JsonElement participant = person.GetProperty("facts").EnumerateArray().Single().GetProperty("participants").EnumerateArray().Single();
        Assert.Equal("child", participant.GetProperty("role").GetString());

        await McpTestClient.AssertRefusedAsync(
            client, "create_fact", FactJson("baptism", Participant(anaId, "child"), Participant(luisId, "parent")), "invalid_participants", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("baptism"), "invalid_participants", ct);
        foreach (string role in new[] { "godparent", "officiant", "witness" })
        {
            await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("baptism", Participant(luisId, role)), "unknown_role", ct);
        }

        await McpTestClient.CallOkAsync(
            client, "create_fact", FactJson("marriage", Participant(anaId, "spouse"), Participant(luisId, "spouse")), ct);
        await McpTestClient.AssertRefusedAsync(
            client, "create_fact", FactJson("marriage", Participant(anaId, "spouse"), Participant(anaId, "spouse")), "invalid_participants", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "create_fact", FactJson("marriage", Participant(anaId, "spouse")), "invalid_participants", ct);
    }

    [Fact]
    public async Task A_fact_takes_a_value_only_when_its_type_has_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid personId = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);

        string FactJson(string type, string role, string? value)
        {
            string valueJson = value is null ? "" : $$$""", "value": "{{{value}}}" """;
            return $$$"""
                {"type": "{{{type}}}"{{{valueJson}}},
                  "participants": [{"personId": "{{{personId}}}", "role": "{{{role}}}"}]}
                """;
        }

        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("birth", "child", "x"), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("residence", "subject", "Calle Real"), "invalid_value", ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("birth", "child", null), ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("occupation", "subject", "labrador"), ct);
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("legitimacy", "child", "hijo legítimo"), "unknown_type", ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("death", "subject", "fiebre"), ct);
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("marital_status", "subject", "widowed"), "unknown_type", ct);
    }

    [Fact]
    public async Task Create_fact_takes_couple_types_in_their_own_role_and_refuses_the_other_role_and_a_wrong_marriage_kind()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid anaId = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);
        Guid luisId = await McpTestClient.CreatePersonAsync(client, "Luis Cruz", ct);

        string FactJson(string type, string role, string? value = null, string? date = null)
        {
            string valueJson = value is null ? "" : $$$""", "value": "{{{value}}}" """;
            string dateJson = date is null ? "" : $$$""", "date": "{{{date}}}" """;
            return $$$"""
                {"type": "{{{type}}}"{{{valueJson}}}{{{dateJson}}},
                  "participants": [{"personId": "{{{anaId}}}", "role": "{{{role}}}"}, {"personId": "{{{luisId}}}", "role": "{{{role}}}"}]}
                """;
        }

        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("divorce", "spouse"), ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("engagement", "partner"), ct);
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("divorce", "partner"), "invalid_participants", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("engagement", "spouse"), "invalid_participants", ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("marriage", "spouse", "civil_union"), ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("marriage", "spouse"), ct);
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("marriage", "spouse", "common law"), "invalid_value", ct);
        JsonElement partnership = await McpTestClient.CallOkAsync(client, "create_fact", FactJson("partnership", "partner", "lived together"), ct);
        Assert.NotEqual(Guid.Empty, partnership.GetProperty("factId").GetGuid());
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("divorce", "spouse", "x"), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("engagement", "partner", "x"), "invalid_value", ct);

        JsonElement person = await McpTestClient.GetPersonAsync(client, anaId, ct);
        JsonElement[] facts = person.GetProperty("facts").EnumerateArray().ToArray();
        JsonElement[] kinds = facts.Where(f => f.GetProperty("type").GetString() == "partnership").ToArray();
        Assert.Equal("state", Assert.Single(kinds).GetProperty("kind").GetString());

        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("marriage", "spouse", "civil", "1914"), ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("marriage", "spouse", "religious", "1915"), ct);
        person = await McpTestClient.GetPersonAsync(client, anaId, ct);
        JsonElement[] marriages = person.GetProperty("facts").EnumerateArray()
            .Where(f => f.GetProperty("type").GetString() == "marriage" && f.TryGetProperty("date", out JsonElement d) && d.ValueKind == JsonValueKind.Object).ToArray();
        Assert.Equal(2, marriages.Length);
        Assert.Contains(marriages, m => m.GetProperty("untrusted").GetProperty("value").GetString() == "civil"
            && m.GetProperty("date").GetProperty("normalized").GetString() == "1914");
        Assert.Contains(marriages, m => m.GetProperty("untrusted").GetProperty("value").GetString() == "religious"
            && m.GetProperty("date").GetProperty("normalized").GetString() == "1915");
    }

    [Fact]
    public async Task A_death_fact_keeps_its_cause_as_its_value_and_a_burial_fact_is_read_back()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid personId = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);

        string FactJson(string type, string? value, string? date)
        {
            string valueJson = value is null ? "" : $$$""", "value": "{{{value}}}" """;
            string dateJson = date is null ? "" : $$$""", "date": "{{{date}}}" """;
            return $$$"""
                {"type": "{{{type}}}"{{{valueJson}}}{{{dateJson}}},
                  "participants": [{"personId": "{{{personId}}}", "role": "subject"}]}
                """;
        }

        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("death", "fiebre", "1920-03-02"), ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("burial", null, "1920-03-03"), ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("occupation", "labrador", null), ct);

        JsonElement person = await McpTestClient.GetPersonAsync(client, personId, ct);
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
        Assert.Equal(3, facts.Length);
    }

    [Fact]
    public async Task A_confirmation_and_a_classification_are_created_and_read_back()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid personId = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);
        Guid place = await McpTestClient.CreatePlaceAsync(client, "Maribojoc", null, ct);

        string FactJson(string type, string details) => $$$"""
            {"type": "{{{type}}}",{{{details}}},
              "participants": [{"personId": "{{{personId}}}", "role": "subject"}]}
            """;

        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("confirmation", $$$""" "date": "1899-05-02", "placeId": "{{{place}}}" """), ct);
        await McpTestClient.CallOkAsync(client, "create_fact", FactJson("classification", """ "value": "Yeoman" """), ct);
        await McpTestClient.AssertRefusedAsync(client, "create_fact", FactJson("confirmation", """ "value": "x" """), "invalid_value", ct);

        JsonElement person = await McpTestClient.GetPersonAsync(client, personId, ct);
        JsonElement[] facts = person.GetProperty("facts").EnumerateArray().ToArray();
        Assert.Equal(2, facts.Length);
        JsonElement Fact(string type) => facts.Single(f => f.GetProperty("type").GetString() == type);

        JsonElement confirmation = Fact("confirmation");
        Assert.Equal("event", confirmation.GetProperty("kind").GetString());
        Assert.Equal("subject", Assert.Single(confirmation.GetProperty("participants").EnumerateArray()).GetProperty("role").GetString());
        Assert.Equal("1899-05-02", confirmation.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(place, confirmation.GetProperty("place").GetProperty("id").GetGuid());
        JsonElement classification = Fact("classification");
        Assert.Equal("state", classification.GetProperty("kind").GetString());
        Assert.Equal("subject", Assert.Single(classification.GetProperty("participants").EnumerateArray()).GetProperty("role").GetString());
        Assert.Equal("Yeoman", classification.GetProperty("untrusted").GetProperty("value").GetString());
    }
}