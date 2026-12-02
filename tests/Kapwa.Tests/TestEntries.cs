using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public sealed record LoadedEntry(
    JsonElement Bundle,
    Guid CitationId,
    IReadOnlyDictionary<string, Guid> RecordPersons,
    IReadOnlyDictionary<string, Guid> Persons,
    Guid? BundleBatchId,
    Guid? LinkBatchId,
    IReadOnlyList<Guid?> PromoteBatchIds);

public static class TestEntries
{
    private static readonly string[] Women = ["mother", "paternalGrandmother", "maternalGrandmother"];

    private static readonly (string Ref, string ExternalId, string Name, string Given, string Surname)[] Familysearch =
    [
        ("groom", "PJJW-YBJ", "Antonio Alagon", "Antonio", "Alagon"),
        ("bride", "PJJW-BX7", "Aleja Ramasola", "Aleja", "Ramasola"),
        ("groomFather", "PJJW-24N", "Agustin Alagon", "Agustin", "Alagon"),
        ("groomMother", "PJJW-K7R", "Tomasa Molina", "Tomasa", "Molina"),
        ("brideFather", "PJJW-194", "Fulgencio Ramasola", "Fulgencio", "Ramasola"),
        ("brideMother", "PJJ4-QF8", "Fermina Faviosa", "Fermina", "Faviosa"),
    ];

    private static JsonElement[] Items(JsonElement array) => array.EnumerateArray().ToArray();

    private static Guid? BatchId(JsonElement result) =>
        result.TryGetProperty("batchId", out JsonElement batch) && batch.ValueKind == JsonValueKind.String ? batch.GetGuid() : null;

    public static async Task<JsonObject> ReadBaptismFixtureAsync(CancellationToken ct) =>
        JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "maribojoc-1917-entry-461.json"), ct))!.AsObject();

    public static async Task<LoadedEntry> LoadBaptismAsync(McpClient client, Guid treeId, CancellationToken ct)
    {
        JsonObject entry = await ReadBaptismFixtureAsync(ct);
        entry["treeId"] = treeId.ToString();
        JsonElement bundle = await McpTestClient.CallOkAsync(client, "add_source_bundle", entry.ToJsonString(), ct);
        Guid[] claimIds = Items(bundle.GetProperty("claimIds")).Select(c => c.GetGuid()).ToArray();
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

        List<Guid?> promoteBatchIds = [];
        foreach (Guid claimId in claimIds)
        {
            JsonElement promoted = await McpTestClient.CallOkAsync(client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{claimId}}}"}""", ct);
            promoteBatchIds.Add(BatchId(promoted));
        }

        return new LoadedEntry(bundle, bundle.GetProperty("citationId").GetGuid(), recordPersons, persons, BatchId(bundle), BatchId(linked), promoteBatchIds);
    }

    // The marriage entry as the fixture file holds it, before a tree is set on it.
    public static async Task<JsonObject> ReadMarriageFixtureAsync(CancellationToken ct) =>
        JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "maribojoc-1914-marriage-85.json"), ct))!.AsObject();

    public static async Task<LoadedEntry> LoadMarriageAsync(McpClient client, Guid treeId, CancellationToken ct)
    {
        string tree = treeId.ToString();
        JsonObject entry = await ReadMarriageFixtureAsync(ct);
        entry["treeId"] = tree;
        JsonElement bundle = await McpTestClient.CallOkAsync(client, "add_source_bundle", entry.ToJsonString(), ct);

        Dictionary<string, Guid> places = [];
        Guid? parent = null;
        foreach (string name in new[] { "Philippines", "Bohol", "Maribojoc", "Jandig" })
        {
            JsonElement found = await McpTestClient.CallOkAsync(
                client, "search", $$$"""{"treeId": "{{{tree}}}", "kind": "place", "query": "{{{name}}}"}""", ct);
            JsonElement[] hits = Items(found.GetProperty("results")).Where(h =>
                h.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == name
                && (h.TryGetProperty("parentPlaceId", out JsonElement p) && p.ValueKind == JsonValueKind.String ? p.GetGuid() : (Guid?)null) == parent).ToArray();
            Guid id;
            if (hits.Length > 0)
            {
                id = hits[0].GetProperty("id").GetGuid();
            }
            else
            {
                id = await McpTestClient.CreatePlaceAsync(client, treeId, name, parent, ct);
            }

            places[name] = id;
            parent = id;
        }

        Dictionary<string, Guid> recordPersons = Items(bundle.GetProperty("recordPersons"))
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("id").GetGuid());
        Dictionary<string, Guid> persons = Items(bundle.GetProperty("recordPersons"))
            .Where(r => r.TryGetProperty("personId", out JsonElement p) && p.ValueKind == JsonValueKind.String)
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("personId").GetGuid());
        Dictionary<string, string> names = entry["recordPersons"]!.AsArray()
            .ToDictionary(r => r!["ref"]!.GetValue<string>(), r => r!["nameAsWritten"]!.GetValue<string>());

        foreach ((string key, string externalId, string name, string given, string surname) in Familysearch)
        {
            if (persons.ContainsKey(key))
            {
                continue;
            }

            JsonElement person = await McpTestClient.CallOkAsync(
                client,
                "find_or_create_person",
                $$$"""
                {"treeId": "{{{tree}}}", "externalId": {"system": "familysearch", "value": "{{{externalId}}}"},
                 "person": {"nameAsWritten": "{{{name}}}", "nameParts": [
                   {"type": "given", "value": "{{{given}}}"}, {"type": "paternal_surname", "value": "{{{surname}}}"}]}}
                """,
                ct);
            persons[key] = person.GetProperty("personId").GetGuid();
        }

        foreach (string key in new[] { "officiant", "witness1", "witness2" })
        {
            if (!persons.ContainsKey(key))
            {
                persons[key] = await McpTestClient.CreatePersonAsync(client, treeId, names[key], ct);
            }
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

        JsonObject linkArgs = new() { ["treeId"] = tree, ["links"] = links };
        JsonElement linked = await McpTestClient.CallOkAsync(client, "link_record_persons", linkArgs.ToJsonString(), ct);

        Guid[] claimIds = Items(bundle.GetProperty("claimIds")).Select(c => c.GetGuid()).ToArray();
        Assert.Equal(14, claimIds.Length);
        List<Guid?> promoteBatchIds = [];
        for (int i = 0; i < claimIds.Length; i++)
        {
            string place = i switch
            {
                0 => $$$""", "placeId": "{{{places["Maribojoc"]}}}" """,
                >= 8 and <= 11 => $$$""", "placeId": "{{{places["Jandig"]}}}" """,
                _ => "",
            };
            JsonElement promoted = await McpTestClient.CallOkAsync(
                client, "promote_claim", $$$"""{"treeId": "{{{tree}}}", "claimId": "{{{claimIds[i]}}}"{{{place}}}}""", ct);
            promoteBatchIds.Add(BatchId(promoted));
        }

        JsonElement groom = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{tree}}}", "personId": "{{{persons["groom"]}}}"}""", ct);
        if (!Items(groom.GetProperty("facts")).Any(f => f.GetProperty("type").GetString() == "birth"))
        {
            await McpTestClient.CallOkAsync(
                client,
                "create_conclusion",
                $$$"""
                {"treeId": "{{{tree}}}", "kind": "fact", "fact": {"type": "birth", "dateAsWritten": "about 1891", "date": "abt 1891",
                  "participants": [{"personId": "{{{persons["groom"]}}}", "role": "subject", "principal": true}]}}
                """,
                ct);
        }

        return new LoadedEntry(bundle, bundle.GetProperty("citationId").GetGuid(), recordPersons, persons, BatchId(bundle), BatchId(linked), promoteBatchIds);
    }
}