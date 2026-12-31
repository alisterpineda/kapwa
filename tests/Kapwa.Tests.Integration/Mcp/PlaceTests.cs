using System.Net;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

using static Kapwa.Tests.Integration.Support.TestReads;

namespace Kapwa.Tests.Integration.Mcp;

public class PlaceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_fact_points_at_a_place()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Task<Guid> CreatePlaceAsync(string name, Guid? parent = null) =>
            McpTestClient.CreatePlaceAsync(client, name, parent, ct);

        Guid bohol = await CreatePlaceAsync("Bohol");
        Guid maribojoc = await CreatePlaceAsync("Maribojoc", bohol);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana", ct);

        await McpTestClient.CallOkAsync(
            client,
            "create_fact",
            $$$"""
            {"type": "residence", "placeId": "{{{maribojoc}}}",
              "participants": [{"personId": "{{{person}}}", "role": "subject"}]}
            """,
            ct);

        Guid dad = await McpTestClient.CreatePersonAsync(client, "Luis", ct);
        string BundleJson(string locator, Guid placeId) =>
            $$$"""
            {
              "source": {"title": "Register"},
              "citation": {"locator": "{{{locator}}}"},
              "names": [{"ref": "kid", "personId": "{{{person}}}"}, {"ref": "dad", "personId": "{{{dad}}}"}],
              "facts": [{"type": "baptism", "placeId": "{{{placeId}}}", "participants": [{"name": "kid", "role": "child"}]}],
              "relationships": [{"kind": "parent_child", "from": "dad", "to": "kid"}]
            }
            """;
        JsonElement bundle = await McpTestClient.CallOkAsync(client, "add_citation", BundleJson("1", bohol), ct);
        Guid baptismFact = bundle.GetProperty("facts")[0].GetProperty("factId").GetGuid();

        JsonElement view = await McpTestClient.GetPersonAsync(client, person, ct);
        JsonElement[] facts = view.GetProperty("facts").EnumerateArray().ToArray();
        JsonElement residence = Assert.Single(facts, f => f.GetProperty("type").GetString() == "residence");
        JsonElement place = residence.GetProperty("place");
        Assert.Equal(maribojoc, place.GetProperty("id").GetGuid());
        Assert.Equal(bohol, place.GetProperty("parentPlaceId").GetGuid());
        Assert.Equal("Maribojoc", place.GetProperty("untrusted").GetProperty("name").GetString());

        JsonElement baptism = Assert.Single(facts, f => f.GetProperty("type").GetString() == "baptism");
        Assert.Equal(baptismFact, baptism.GetProperty("id").GetGuid());
        Assert.Equal(bohol, baptism.GetProperty("place").GetProperty("id").GetGuid());

        TestDb testDb = new(connectionString);
        long places = await testDb.CountAsync("""SELECT count(*) FROM "Places" """, ct);
        long factCount = await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct);
        long relationships = await testDb.CountAsync("""SELECT count(*) FROM "Relationships" """, ct);

        Task AssertRefusedAsync(string tool, string json, string code) => McpTestClient.AssertRefusedAsync(client, tool, json, code, ct);

        await AssertRefusedAsync("create_place", $$$"""{"names": ["  "]}""", "invalid_text");
        await AssertRefusedAsync(
            "create_fact",
            $$$"""
            {"type": "residence", "placeId": "{{{Guid.NewGuid()}}}",
              "participants": [{"personId": "{{{person}}}", "role": "subject"}]}
            """,
            "record_not_found");
        await AssertRefusedAsync("add_citation", BundleJson("2", Guid.NewGuid()), "record_not_found");

        Assert.Equal(places, await testDb.CountAsync("""SELECT count(*) FROM "Places" """, ct));
        Assert.Equal(factCount, await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct));
        Assert.Equal(relationships, await testDb.CountAsync("""SELECT count(*) FROM "Relationships" """, ct));
    }

    [Fact]
    public async Task Create_place_gives_a_new_place_its_other_names()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement created = await McpTestClient.CallOkAsync(
            client,
            "create_place",
            """{"names": ["Maribojoc"], "alternativeNames": ["Mariboxoc", "  "]}""",
            ct);
        Guid maribojoc = created.GetProperty("placeId").GetGuid();

        JsonElement found = await McpTestClient.SearchAsync(client, """{"kind": "place", "query": "mariboxoc"}""", ct);
        JsonElement hit = Assert.Single(found.GetProperty("results").EnumerateArray());
        Assert.Equal(maribojoc, hit.GetProperty("id").GetGuid());
        Assert.Equal("Mariboxoc", hit.GetProperty("untrusted").GetProperty("writtenAs").GetString());

        await McpTestClient.AssertRefusedAsync(
            client,
            "create_place",
            """{"names": ["Loon"], "alternativeNames": ["loón"]}""",
            "duplicate_place_name",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "create_place",
            """{"names": ["Jagna"], "alternativeNames": ["Xagna", "xágna"]}""",
            "duplicate_place_name",
            ct);

        TestDb testDb = new(connectionString);
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "Places" WHERE "Name" IN ('Loon', 'Jagna')""", ct));
    }

    [Fact]
    public async Task Create_place_makes_the_places_a_path_search_found_missing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid maribojoc = await McpTestClient.CreatePlaceAsync(client, "Maribojoc", null, ct);

        async Task<JsonElement> SearchOneAsync(string query)
        {
            JsonElement result = await McpTestClient.SearchAsync(client, JsonSerializer.Serialize(new { kind = "place", query }), ct);
            return Assert.Single(result.GetProperty("results").EnumerateArray());
        }

        static string[] Strings(JsonElement hit, string property) =>
            hit.GetProperty("untrusted").GetProperty(property).EnumerateArray().Select(e => e.GetString()!).ToArray();

        JsonElement before = await SearchOneAsync("Tinago, Jandig, Maribojoc");
        Assert.Equal(maribojoc, before.GetProperty("id").GetGuid());
        string[] missing = Strings(before, "newNames");
        Assert.Equal(["Jandig", "Tinago"], missing);

        JsonElement created = await McpTestClient.CallOkAsync(
            client,
            "create_place",
            JsonSerializer.Serialize(new { names = missing, parentPlaceId = maribojoc, alternativeNames = new[] { "Tinagho" }, notes = "By the river." }),
            ct);
        Guid tinago = created.GetProperty("placeId").GetGuid();

        JsonElement after = await SearchOneAsync("Tinago, Jandig, Maribojoc");
        Assert.Equal(tinago, after.GetProperty("id").GetGuid());
        Assert.Equal(["Jandig", "Maribojoc"], Strings(after, "parentNames"));
        Assert.Empty(Strings(after, "newNames"));

        // The other names and notes are the last place's, and the whole chain is one batch.
        async Task<JsonElement> TextAsync(Guid id) =>
            (await McpTestClient.CallOkAsync(client, "get_place", JsonSerializer.Serialize(new { placeId = id }), ct)).GetProperty("untrusted");

        JsonElement last = await TextAsync(tinago);
        Assert.Equal(["Tinagho"], last.GetProperty("alternativeNames").EnumerateArray().Select(n => n.GetString()));
        Assert.Equal("By the river.", last.GetProperty("notes").GetString());
        JsonElement middle = await TextAsync((await SearchOneAsync("Jandig, Maribojoc")).GetProperty("id").GetGuid());
        Assert.Empty(middle.GetProperty("alternativeNames").EnumerateArray());
        Assert.False(middle.TryGetProperty("notes", out _));
        TestDb testDb = new(connectionString);
        Guid batchId = created.GetProperty("batchId").GetGuid();
        Assert.Equal(2, await testDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "RecordType" = 'place' """, ct));

        long places = await testDb.CountAsync("""SELECT count(*) FROM "Places" """, ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "create_place",
            JsonSerializer.Serialize(new { names = Array.Empty<string>(), parentPlaceId = maribojoc }),
            "invalid_value",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "create_place",
            """{"names": ["Loon", "Cabilao"], "alternativeNames": ["cabiláo"]}""",
            "duplicate_place_name",
            ct);
        Assert.Equal(places, await testDb.CountAsync("""SELECT count(*) FROM "Places" """, ct));
    }

    [Fact]
    public async Task A_write_naming_a_merged_place_is_refused_with_the_place_it_was_merged_into()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await McpTestClient.CreatePlaceAsync(client, "Maribojoc", null, ct);
        Guid b = await McpTestClient.CreatePlaceAsync(client, "Malabojoc", null, ct);
        Guid c = await McpTestClient.CreatePlaceAsync(client, "Maribojok", null, ct);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/places/{b}/merge", new { intoPlaceId = a }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/places/{a}/merge", new { intoPlaceId = c }, ct)).StatusCode);

        async Task AssertMergedAsync(string tool, string json)
        {
            CallToolResult refused = await McpTestClient.CallJsonAsync(client, tool, json, ct);
            Assert.True(refused.IsError);
            string text = McpTestClient.Text(refused);
            Assert.StartsWith("place_merged", text);
            Assert.Contains(c.ToString(), text);
            Assert.DoesNotContain(a.ToString(), text);
        }

        await AssertMergedAsync(
            "create_fact",
            $$$"""
            {"type": "residence", "placeId": "{{{b}}}",
              "participants": [{"personId": "{{{person}}}", "role": "subject"}]}
            """);
        await AssertMergedAsync("create_place", $$$"""{"names": ["Jandig"], "parentPlaceId": "{{{b}}}"}""");
        await AssertMergedAsync(
            "add_citation",
            $$$"""
            {
              "source": {"title": "Register"},
              "citation": {"locator": "1"},
              "names": [{"ref": "kid", "personId": "{{{person}}}"}],
              "facts": [{"type": "baptism", "placeId": "{{{b}}}", "participants": [{"name": "kid", "role": "child"}]}]
            }
            """);
    }

    [Fact]
    public async Task Get_place_reads_a_place_and_update_place_changes_and_clears_its_notes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<JsonElement> GetPlaceAsync(Guid id) => McpTestClient.CallOkAsync(client, "get_place", $$$"""{"placeId": "{{{id}}}"}""", ct);
        static string? Notes(JsonElement place) =>
            place.GetProperty("untrusted").TryGetProperty("notes", out JsonElement notes) && notes.ValueKind != JsonValueKind.Null ? notes.GetString() : null;
        Task<JsonElement> UpdateAsync(string arguments) => McpTestClient.CallOkAsync(client, "update_place", arguments, ct);

        Guid bohol = await McpTestClient.CreatePlaceAsync(client, "Bohol", null, ct);
        Guid maribojoc = (await McpTestClient.CallOkAsync(
            client,
            "create_place",
            $$$"""{"names": ["Maribojoc"], "parentPlaceId": "{{{bohol}}}", "alternativeNames": ["Malabojoc"], "notes": "Baptisms at San Vicente."}""",
            ct)).GetProperty("placeId").GetGuid();
        Guid jandig = await McpTestClient.CreatePlaceAsync(client, "Jandig", maribojoc, ct);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_fact",
            $$$"""{"type": "residence", "placeId": "{{{maribojoc}}}", "participants": [{"personId": "{{{person}}}", "role": "subject"}]}""",
            ct);

        // get_place reads the place as its page does, notes included.
        JsonElement place = await GetPlaceAsync(maribojoc);
        Assert.Equal(maribojoc, place.GetProperty("id").GetGuid());
        Assert.Equal("Maribojoc", place.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(["Malabojoc"], place.GetProperty("untrusted").GetProperty("alternativeNames").EnumerateArray().Select(n => n.GetString()!).ToArray());
        Assert.Equal("Baptisms at San Vicente.", Notes(place));
        Assert.Equal([bohol], place.GetProperty("ancestors").EnumerateArray().Select(a => a.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal([jandig], place.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal(1, place.GetProperty("factCount").GetInt32());
        Assert.Equal(person, place.GetProperty("facts")[0].GetProperty("participants")[0].GetProperty("personId").GetGuid());
        Assert.Null(Notes(await GetPlaceAsync(bohol)));

        // update_place changes the notes and keeps the name, other names and parent; clear empties them.
        JsonElement updated = await UpdateAsync($$$"""{"placeId": "{{{maribojoc}}}", "notes": "Civil records from 1885."}""");
        Assert.Equal(maribojoc, updated.GetProperty("id").GetGuid());
        place = await GetPlaceAsync(maribojoc);
        Assert.Equal("Civil records from 1885.", Notes(place));
        Assert.Equal("Maribojoc", place.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(["Malabojoc"], place.GetProperty("untrusted").GetProperty("alternativeNames").EnumerateArray().Select(n => n.GetString()!).ToArray());
        Assert.Equal([bohol], place.GetProperty("ancestors").EnumerateArray().Select(a => a.GetProperty("id").GetGuid()).ToArray());
        await UpdateAsync($$$"""{"placeId": "{{{maribojoc}}}"}""");
        Assert.Equal("Civil records from 1885.", Notes(await GetPlaceAsync(maribojoc)));
        await UpdateAsync($$$"""{"placeId": "{{{maribojoc}}}", "clear": ["notes"]}""");
        Assert.Null(Notes(await GetPlaceAsync(maribojoc)));

        await McpTestClient.AssertRefusedAsync(client, "update_place", $$$"""{"placeId": "{{{maribojoc}}}", "clear": ["placeId"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "update_place", $$$"""{"placeId": "{{{maribojoc}}}", "notes": "{{{new string('x', 65_537)}}}"}""", "invalid_text", ct);
        await McpTestClient.AssertRefusedAsync(client, "update_place", $$$"""{"placeId": "{{{person}}}", "notes": "x"}""", "record_not_found", ct);
        await McpTestClient.AssertRefusedAsync(client, "get_place", $$$"""{"placeId": "{{{Guid.NewGuid()}}}"}""", "place_not_found", ct);

        // A merged place's ID answers with the place that stays.
        HttpResponseMessage merged = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/places/{jandig}/merge", new { intoPlaceId = bohol }, ct);
        Assert.Equal(HttpStatusCode.NoContent, merged.StatusCode);
        Assert.Equal(bohol, (await GetPlaceAsync(jandig)).GetProperty("id").GetGuid());
        await McpTestClient.AssertRefusedAsync(client, "update_place", $$$"""{"placeId": "{{{jandig}}}", "notes": "x"}""", "place_merged", ct);
    }

    [Fact]
    public async Task Create_and_update_place_manage_coordinates_on_the_last_place_and_refuse_bad_numbers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Task<JsonElement> GetPlaceAsync(Guid id) => McpTestClient.CallOkAsync(client, "get_place", $$$"""{"placeId": "{{{id}}}"}""", ct);

        foreach ((string arguments, string expected) in new[]
        {
            ("""{"names": ["Lyon"], "latitude": "not-a-number", "longitude": 4.8}""", "latitude must be a number; received a string."),
            ("""{"names": ["Lyon"], "latitude": 45.7, "longitude": [4.8]}""", "longitude must be a number; received an array."),
            ("""{"names": ["Lyon"], "latitude": 1e400, "longitude": 4.8}""", "latitude must be a number; received a number."),
        })
        {
            CallToolResult refused = await McpTestClient.CallJsonAsync(client, "create_place", arguments, ct);
            Assert.True(refused.IsError);
            Assert.Equal($"invalid_value: {expected}", McpTestClient.Text(refused));
        }

        foreach (string arguments in new[]
        {
            """{"names": ["Lyon"], "latitude": 45.7}""",
            """{"names": ["Lyon"], "latitude": 45.7, "longitude": 181}""",
        })
        {
            await McpTestClient.AssertRefusedAsync(client, "create_place", arguments, "invalid_value", ct);
        }

        Assert.Equal(0, await new TestDb(connectionString).CountAsync("""SELECT count(*) FROM "Places" """, ct));

        // Only the last place of a chain gets the coordinates.
        Guid lyon = (await McpTestClient.CallOkAsync(
            client, "create_place", """{"names": ["Rhône", "Lyon"], "latitude": 45.764043, "longitude": 4.835659, "notes": "Seat of the archdiocese."}""", ct))
            .GetProperty("placeId").GetGuid();
        JsonElement place = await GetPlaceAsync(lyon);
        Assert.Equal((45.764043m, 4.835659m), Coordinates(place));
        JsonElement rhone = await GetPlaceAsync(Assert.Single(place.GetProperty("ancestors").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal((null, null), Coordinates(rhone));
        Assert.Equal((45.764043m, 4.835659m), Coordinates(Assert.Single(rhone.GetProperty("children").EnumerateArray())));

        // A change names only what it changes.
        Task UpdateAsync(string fields) => McpTestClient.CallOkAsync(client, "update_place", $$$"""{"placeId": "{{{lyon}}}", {{{fields}}}}""", ct);
        await UpdateAsync("\"notes\": \"On the Saône.\"");
        Assert.Equal((45.764043m, 4.835659m), Coordinates(await GetPlaceAsync(lyon)));
        await UpdateAsync("\"latitude\": 45.75, \"longitude\": 4.85");
        place = await GetPlaceAsync(lyon);
        Assert.Equal((45.75m, 4.85m), Coordinates(place));
        Assert.Equal("On the Saône.", place.GetProperty("untrusted").GetProperty("notes").GetString());

        foreach (string fields in new[]
        {
            "\"latitude\": 45",
            "\"latitude\": 91, \"longitude\": 4",
            "\"latitude\": 45, \"longitude\": 4, \"clear\": [\"coordinates\"]",
            "\"longitude\": 4, \"clear\": [\"coordinates\"]",
            "\"clear\": [\"latitude\"]",
        })
        {
            await McpTestClient.AssertRefusedAsync(client, "update_place", $$$"""{"placeId": "{{{lyon}}}", {{{fields}}}}""", "invalid_value", ct);
        }

        Assert.Equal((45.75m, 4.85m), Coordinates(await GetPlaceAsync(lyon)));
        await UpdateAsync("\"clear\": [\"coordinates\"]");
        place = await GetPlaceAsync(lyon);
        Assert.Equal((null, null), Coordinates(place));
        Assert.Equal("On the Saône.", place.GetProperty("untrusted").GetProperty("notes").GetString());
    }
}
