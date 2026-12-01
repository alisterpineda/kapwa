using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class McpBaptismEntryTests(PostgresFixture postgres)
{
    private static readonly string[] Women = ["mother", "paternalGrandmother", "maternalGrandmother"];

    private static JsonElement[] Items(JsonElement array) => array.EnumerateArray().ToArray();

    [Fact]
    public async Task Loading_a_baptism_entry_gives_the_child_a_baptism_fact_with_the_godparent_and_claim_backed_parents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, AccessToken tokenRow) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        JsonObject entry = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "maribojoc-1917-entry-461.json"), ct))!.AsObject();
        entry["treeId"] = treeId.ToString();
        JsonElement bundle = await McpTestClient.CallOkAsync(client, "add_source_bundle", entry.ToJsonString(), ct);
        List<Guid> batchIds = [bundle.GetProperty("batchId").GetGuid()];
        Guid[] claimIds = Items(bundle.GetProperty("claimIds")).Select(c => c.GetGuid()).ToArray();
        Assert.Equal(9, claimIds.Length);
        Dictionary<string, Guid> recordPersons = Items(bundle.GetProperty("recordPersons"))
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("id").GetGuid());
        Dictionary<string, string> names = entry["recordPersons"]!.AsArray()
            .ToDictionary(r => r!["ref"]!.GetValue<string>(), r => r!["nameAsWritten"]!.GetValue<string>());

        Dictionary<string, Guid> persons = [];
        foreach ((string key, string name) in names)
        {
            string sex = Women.Contains(key) ? "female" : "male";
            JsonObject person = new() { ["nameAsWritten"] = name, ["sex"] = sex, ["livingStatus"] = "deceased" };
            JsonObject args = new() { ["treeId"] = treeId.ToString(), ["kind"] = "person", ["person"] = person };
            persons[key] = (await McpTestClient.CallOkAsync(client, "create_conclusion", args.ToJsonString(), ct)).GetProperty("id").GetGuid();
        }

        JsonArray links = [];
        foreach ((string key, Guid personId) in persons)
        {
            links.Add(new JsonObject
            {
                ["recordPersonId"] = recordPersons[key].ToString(),
                ["personId"] = personId.ToString(),
                ["confidence"] = "high",
            });
        }

        JsonObject linkArgs = new() { ["treeId"] = treeId.ToString(), ["links"] = links };
        JsonElement linked = await McpTestClient.CallOkAsync(client, "link_record_persons", linkArgs.ToJsonString(), ct);
        Guid linkBatch = linked.GetProperty("batchId").GetGuid();
        batchIds.Add(linkBatch);

        List<Guid> promoteBatches = [];
        foreach (Guid claimId in claimIds)
        {
            JsonElement promoted = await McpTestClient.CallOkAsync(client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}"}""", ct);
            promoteBatches.Add(promoted.GetProperty("batchId").GetGuid());
        }

        batchIds.AddRange(promoteBatches);

        JsonElement child = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{persons["child"]}}}"}""", ct);
        JsonElement[] facts = Items(child.GetProperty("facts"));
        Assert.Equal(
            ["baptism", "birth", "legitimacy"],
            facts.Select(f => f.GetProperty("type").GetString()!).Order().ToArray());
        JsonElement baptism = Assert.Single(facts, f => f.GetProperty("type").GetString() == "baptism");
        Assert.Equal("catorce de Octubre de mil novecientos diez y siete", baptism.GetProperty("untrusted").GetProperty("dateAsWritten").GetString());
        JsonElement[] participants = Items(baptism.GetProperty("participants"));
        Assert.Equal(5, participants.Length);
        JsonElement principal = Assert.Single(participants, p => p.GetProperty("principal").GetBoolean());
        Assert.Equal((persons["child"], "child"), (principal.GetProperty("personId").GetGuid(), principal.GetProperty("role").GetString()));
        JsonElement godparent = Assert.Single(participants, p => p.GetProperty("role").GetString() == "godparent");
        Assert.Equal(persons["godfather"], godparent.GetProperty("personId").GetGuid());
        Assert.Equal("Vicente Pantillana", godparent.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal("padrino", godparent.GetProperty("untrusted").GetProperty("roleAsWritten").GetString());
        Assert.Single(participants, p => p.GetProperty("role").GetString() == "officiant");
        Assert.Equal(2, participants.Count(p => p.GetProperty("role").GetString() == "witness"));
        JsonElement baptismSupport = Assert.Single(Items(baptism.GetProperty("support")));
        Assert.Equal(claimIds[0], baptismSupport.GetProperty("claimId").GetGuid());
        Assert.Equal("supports", baptismSupport.GetProperty("stance").GetString());
        Assert.Equal("Geronimo Sofranco, Cura Párroco de Maribojoc", baptismSupport.GetProperty("untrusted").GetProperty("informant").GetString());

        JsonElement[] relationships = Items(child.GetProperty("relationships"));
        Assert.Equal(2, relationships.Length);
        foreach (JsonElement relationship in relationships)
        {
            Assert.Equal(("child", "parent_child", "birth", "proven"), (relationship.GetProperty("role").GetString(), relationship.GetProperty("kind").GetString(), relationship.GetProperty("relationshipType").GetString(), relationship.GetProperty("status").GetString()));
        }

        JsonElement toFather = Assert.Single(relationships, r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == persons["father"]);
        JsonElement toMother = Assert.Single(relationships, r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == persons["mother"]);
        Assert.Equal(claimIds[3], Assert.Single(Items(toFather.GetProperty("support"))).GetProperty("claimId").GetGuid());
        Assert.Equal(claimIds[4], Assert.Single(Items(toMother.GetProperty("support"))).GetProperty("claimId").GetGuid());

        JsonElement father = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{treeId}}}", "personId": "{{{persons["father"]}}}"}""", ct);
        JsonElement[] fatherRelationships = Items(father.GetProperty("relationships"));
        Assert.Equal(3, fatherRelationships.Length);
        JsonElement toChild = Assert.Single(fatherRelationships, r => r.GetProperty("role").GetString() == "parent");
        Assert.Equal(persons["child"], toChild.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        Assert.Equal(
            new[] { persons["paternalGrandfather"], persons["paternalGrandmother"] }.Order(),
            fatherRelationships.Where(r => r.GetProperty("role").GetString() == "child")
                .Select(r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid()).Order());

        Assert.Equal(batchIds.Count, batchIds.Distinct().Count());
        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        db.CurrentTreeId = treeId;
        List<AuditEntry> audit = await db.AuditEntries.ToListAsync(ct);
        Assert.Equal(41, audit.Count(a => a.BatchId == batchIds[0]));
        Assert.Equal(11, audit.Count(a => a.BatchId == linkBatch && a.OperationType == AuditOperationType.Link));
        Assert.Equal(11, audit.Count(a => a.BatchId == linkBatch));
        Assert.Equal(7, audit.Count(a => a.BatchId == promoteBatches[0]));
        foreach (Guid batch in promoteBatches.Skip(3))
        {
            Assert.Equal(2, audit.Count(a => a.BatchId == batch));
        }

        Assert.All(audit, a => Assert.Equal((tokenRow.Id, 1), (a.ClientId, a.VersionAfter)));
    }
}