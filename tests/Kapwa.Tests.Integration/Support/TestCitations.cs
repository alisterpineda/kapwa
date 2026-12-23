using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

public sealed record LoadedCitation(
    JsonElement Bundle,
    Guid CitationId,
    IReadOnlyDictionary<string, Guid> Names,
    IReadOnlyDictionary<string, Guid> Persons,
    Guid? BundleBatchId,
    JsonObject? Request = null);

public static class TestCitations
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

    internal static Guid? BatchId(JsonElement result) =>
        result.TryGetProperty("batchId", out JsonElement batch) && batch.ValueKind == JsonValueKind.String ? batch.GetGuid() : null;

    public static async Task<JsonObject> ReadBaptismFixtureAsync(CancellationToken ct) =>
        JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "maribojoc-1917-entry-461.json"), ct))!.AsObject();

    // The baptism citation as add_citation takes it: its places made and its priest linked when he is in the tree.
    public static async Task<JsonObject> PrepareBaptismAsync(McpClient client, CancellationToken ct)
    {
        JsonObject citation = await ReadBaptismFixtureAsync(ct);
        Dictionary<string, Guid> places = await EnsurePlacesAsync(client, ct);
        ReplacePlaces(citation, places);
        await LinkPriestAsync(client, citation, ct);
        await LinkByExternalIdAsync(client, citation, ct);
        return citation;
    }

    public static async Task<LoadedCitation> LoadBaptismAsync(McpClient client, CancellationToken ct)
    {
        JsonObject citation = await PrepareBaptismAsync(client, ct);
        JsonElement bundle = await McpTestClient.CallOkAsync(client, "add_citation", citation.ToJsonString(), ct);
        return Loaded(bundle, citation);
    }

    // The priest signs both citations and has no FamilySearch ID, so an agent searches for him by name and passes his ID when exactly one person is found.
    private static async Task LinkPriestAsync(McpClient client, JsonObject citation, CancellationToken ct)
    {
        const string priest = "Geronimo Sofranco";
        JsonElement found = await McpTestClient.SearchAsync(client, $$$"""{"kind": "person", "query": "{{{priest}}}"}""", ct);
        JsonElement[] hits = Items(found.GetProperty("results"))
            .Where(h => h.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == priest).ToArray();
        if (hits.Length != 1)
        {
            return;
        }

        foreach (JsonNode? name in citation["names"]!.AsArray())
        {
            JsonObject item = name!.AsObject();
            if (item["nameAsWritten"]!.GetValue<string>() == priest)
            {
                item.Remove("person");
                item["personId"] = hits[0].GetProperty("id").GetGuid().ToString();
            }
        }
    }

    // The server matches nobody by external ID, so an agent searches for each FamilySearch ID and passes the ID of the person found.
    private static async Task LinkByExternalIdAsync(McpClient client, JsonObject citation, CancellationToken ct)
    {
        foreach (JsonNode? name in citation["names"]!.AsArray())
        {
            JsonObject item = name!.AsObject();
            if (item["person"]?["externalId"]?["value"]?.GetValue<string>() is { } externalId
                && await McpTestClient.FindPersonByExternalIdAsync(client, externalId, ct) is { } found)
            {
                item.Remove("person");
                item["personId"] = found.ToString();
            }
        }
    }

    private static void ReplacePlaces(JsonObject citation, Dictionary<string, Guid> places)
    {
        foreach (JsonNode? fact in citation["facts"]!.AsArray())
        {
            if (fact!.AsObject().Remove("$place", out JsonNode? place))
            {
                fact["placeId"] = places[place!.GetValue<string>()].ToString();
            }
        }
    }

    private static LoadedCitation Loaded(JsonElement bundle, JsonObject request)
    {
        Dictionary<string, Guid> names = Items(bundle.GetProperty("names"))
            .ToDictionary(n => n.GetProperty("ref").GetString()!, n => n.GetProperty("id").GetGuid());
        Dictionary<string, Guid> persons = Items(bundle.GetProperty("names"))
            .Where(n => n.TryGetProperty("personId", out JsonElement p) && p.ValueKind == JsonValueKind.String)
            .ToDictionary(n => n.GetProperty("ref").GetString()!, n => n.GetProperty("personId").GetGuid());
        return new LoadedCitation(bundle, bundle.GetProperty("citationId").GetGuid(), names, persons, BatchId(bundle), request);
    }

    // Finds or creates the chain Philippines, Bohol, Maribojoc, Jandig and returns each place's ID by name.
    private static async Task<Dictionary<string, Guid>> EnsurePlacesAsync(McpClient client, CancellationToken ct)
    {
        Dictionary<string, Guid> places = [];
        Guid? parent = null;
        foreach (string name in new[] { "Philippines", "Bohol", "Maribojoc", "Jandig" })
        {
            JsonElement found = await McpTestClient.SearchAsync(client, $$$"""{"kind": "place", "query": "{{{name}}}"}""", ct);
            JsonElement[] hits = Items(found.GetProperty("results")).Where(h =>
                h.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == name
                && (h.TryGetProperty("parentPlaceId", out JsonElement p) && p.ValueKind == JsonValueKind.String ? p.GetGuid() : (Guid?)null) == parent).ToArray();
            Guid id = hits.Length > 0
                ? hits[0].GetProperty("id").GetGuid()
                : await McpTestClient.CreatePlaceAsync(client, name, parent, ct);
            places[name] = id;
            parent = id;
        }

        return places;
    }

    // The marriage citation as the fixture file holds it.
    public static async Task<JsonObject> ReadMarriageFixtureAsync(CancellationToken ct) =>
        JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "maribojoc-1914-marriage-85.json"), ct))!.AsObject();

    // The marriage citation as add_citation takes it, without sending it: the groom found or created, the fact it points at made, its places made and its priest linked when he is in the tree.
    public static async Task<JsonObject> PrepareMarriageAsync(McpClient client, CancellationToken ct)
    {
        JsonObject citation = await ReadMarriageFixtureAsync(ct);

        (_, string externalId, string name, string given, string surname) = Familysearch.Single(f => f.Ref == "groom");
        Guid groomId = await McpTestClient.FindPersonByExternalIdAsync(client, externalId, ct)
            ?? (await McpTestClient.CallOkAsync(
                client,
                "create_person",
                $$$"""
                {"externalId": {"system": "familysearch", "value": "{{{externalId}}}"},
                 "nameAsWritten": "{{{name}}}", "nameParts": [
                   {"type": "given", "value": "{{{given}}}"}, {"type": "paternal_surname", "value": "{{{surname}}}"}]}
                """,
                ct)).GetProperty("personId").GetGuid();

        // FamilySearch holds a birth year for the groom, so his profile already has an unsourced birth fact.
        JsonElement groom = await McpTestClient.GetPersonAsync(client, groomId, ct);
        JsonElement[] births = Items(groom.GetProperty("facts")).Where(f => f.GetProperty("type").GetString() == "birth").ToArray();
        Guid birthId = births.Length > 0
            ? births[0].GetProperty("id").GetGuid()
            : (await McpTestClient.CallOkAsync(
                client,
                "create_fact",
                $$$"""
                {"type": "birth", "date": "abt 1891",
                  "participants": [{"personId": "{{{groomId}}}", "role": "child"}]}
                """,
                ct)).GetProperty("factId").GetGuid();

        ReplacePlaces(citation, await EnsurePlacesAsync(client, ct));
        await LinkPriestAsync(client, citation, ct);
        await LinkByExternalIdAsync(client, citation, ct);
        foreach (JsonNode? fact in citation["facts"]!.AsArray())
        {
            if (fact!.AsObject().Remove("$fact", out JsonNode? pointed))
            {
                Assert.Equal("groomBirth", pointed!.GetValue<string>());
                fact["factId"] = birthId.ToString();
            }
        }

        return citation;
    }

    public static async Task<LoadedCitation> LoadMarriageAsync(McpClient client, CancellationToken ct)
    {
        JsonObject citation = await PrepareMarriageAsync(client, ct);
        return Loaded(await McpTestClient.CallOkAsync(client, "add_citation", citation.ToJsonString(), ct), citation);
    }
}