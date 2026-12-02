using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public sealed record LoadedEntry(
    JsonElement Bundle,
    Guid CitationId,
    IReadOnlyDictionary<string, Guid> Names,
    IReadOnlyDictionary<string, Guid> Persons,
    Guid? BundleBatchId);

public static class TestEntries
{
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
        Dictionary<string, Guid> places = await EnsurePlacesAsync(client, treeId, ct);
        ReplacePlaces(entry, places);
        await LinkPriestAsync(client, treeId, entry, ct);

        JsonElement bundle = await McpTestClient.CallOkAsync(client, "add_source_bundle", entry.ToJsonString(), ct);
        return Loaded(bundle);
    }

    // The priest signs both entries and has no FamilySearch ID, so an agent searches for him by name and passes his ID when exactly one person is found.
    private static async Task LinkPriestAsync(McpClient client, Guid treeId, JsonObject entry, CancellationToken ct)
    {
        const string priest = "Geronimo Sofranco";
        JsonElement found = await McpTestClient.CallOkAsync(
            client, "search", $$$"""{"treeId": "{{{treeId}}}", "kind": "person", "query": "{{{priest}}}"}""", ct);
        JsonElement[] hits = Items(found.GetProperty("results"))
            .Where(h => h.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == priest).ToArray();
        if (hits.Length != 1)
        {
            return;
        }

        foreach (JsonNode? name in entry["names"]!.AsArray())
        {
            JsonObject item = name!.AsObject();
            if (item["nameAsWritten"]!.GetValue<string>() == priest)
            {
                item.Remove("person");
                item["personId"] = hits[0].GetProperty("id").GetGuid().ToString();
            }
        }
    }

    private static void ReplacePlaces(JsonObject entry, Dictionary<string, Guid> places)
    {
        foreach (JsonNode? fact in entry["facts"]!.AsArray())
        {
            if (fact!.AsObject().Remove("$place", out JsonNode? place))
            {
                fact["placeId"] = places[place!.GetValue<string>()].ToString();
            }
        }
    }

    private static LoadedEntry Loaded(JsonElement bundle)
    {
        Dictionary<string, Guid> names = Items(bundle.GetProperty("names"))
            .ToDictionary(n => n.GetProperty("ref").GetString()!, n => n.GetProperty("id").GetGuid());
        Dictionary<string, Guid> persons = Items(bundle.GetProperty("names"))
            .Where(n => n.TryGetProperty("personId", out JsonElement p) && p.ValueKind == JsonValueKind.String)
            .ToDictionary(n => n.GetProperty("ref").GetString()!, n => n.GetProperty("personId").GetGuid());
        return new LoadedEntry(bundle, bundle.GetProperty("citationId").GetGuid(), names, persons, BatchId(bundle));
    }

    // Finds or creates the chain Philippines, Bohol, Maribojoc, Jandig and returns each place's ID by name.
    private static async Task<Dictionary<string, Guid>> EnsurePlacesAsync(McpClient client, Guid treeId, CancellationToken ct)
    {
        string tree = treeId.ToString();
        Dictionary<string, Guid> places = [];
        Guid? parent = null;
        foreach (string name in new[] { "Philippines", "Bohol", "Maribojoc", "Jandig" })
        {
            JsonElement found = await McpTestClient.CallOkAsync(
                client, "search", $$$"""{"treeId": "{{{tree}}}", "kind": "place", "query": "{{{name}}}"}""", ct);
            JsonElement[] hits = Items(found.GetProperty("results")).Where(h =>
                h.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == name
                && (h.TryGetProperty("parentPlaceId", out JsonElement p) && p.ValueKind == JsonValueKind.String ? p.GetGuid() : (Guid?)null) == parent).ToArray();
            Guid id = hits.Length > 0
                ? hits[0].GetProperty("id").GetGuid()
                : await McpTestClient.CreatePlaceAsync(client, treeId, name, parent, ct);
            places[name] = id;
            parent = id;
        }

        return places;
    }

    // The marriage entry as the fixture file holds it, before a tree is set on it.
    public static async Task<JsonObject> ReadMarriageFixtureAsync(CancellationToken ct) =>
        JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "maribojoc-1914-marriage-85.json"), ct))!.AsObject();

    public static async Task<LoadedEntry> LoadMarriageAsync(McpClient client, Guid treeId, CancellationToken ct)
    {
        string tree = treeId.ToString();
        JsonObject entry = await ReadMarriageFixtureAsync(ct);
        entry["treeId"] = tree;

        (_, string externalId, string name, string given, string surname) = Familysearch.Single(f => f.Ref == "groom");
        JsonElement found = await McpTestClient.CallOkAsync(
            client,
            "find_or_create_person",
            $$$"""
            {"treeId": "{{{tree}}}", "externalId": {"system": "familysearch", "value": "{{{externalId}}}"},
             "person": {"nameAsWritten": "{{{name}}}", "nameParts": [
               {"type": "given", "value": "{{{given}}}"}, {"type": "paternal_surname", "value": "{{{surname}}}"}]}}
            """,
            ct);
        Guid groomId = found.GetProperty("personId").GetGuid();

        // FamilySearch holds a birth year for the groom, so his profile already has an unsourced birth fact.
        JsonElement groom = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"treeId": "{{{tree}}}", "personId": "{{{groomId}}}"}""", ct);
        JsonElement[] births = Items(groom.GetProperty("facts")).Where(f => f.GetProperty("type").GetString() == "birth").ToArray();
        Guid birthId = births.Length > 0
            ? births[0].GetProperty("id").GetGuid()
            : (await McpTestClient.CallOkAsync(
                client,
                "create_conclusion",
                $$$"""
                {"treeId": "{{{tree}}}", "kind": "fact", "fact": {"type": "birth", "dateAsWritten": "about 1891", "date": "abt 1891",
                  "participants": [{"personId": "{{{groomId}}}", "role": "child", "principal": true}]}}
                """,
                ct)).GetProperty("id").GetGuid();

        ReplacePlaces(entry, await EnsurePlacesAsync(client, treeId, ct));
        await LinkPriestAsync(client, treeId, entry, ct);
        foreach (JsonNode? fact in entry["facts"]!.AsArray())
        {
            if (fact!.AsObject().Remove("$fact", out JsonNode? pointed))
            {
                Assert.Equal("groomBirth", pointed!.GetValue<string>());
                fact["factId"] = birthId.ToString();
            }
        }

        return Loaded(await McpTestClient.CallOkAsync(client, "add_source_bundle", entry.ToJsonString(), ct));
    }
}