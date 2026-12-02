using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class McpSearchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Search_finds_persons_places_and_sources_by_name_ignoring_case_and_accents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (string readToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly, userName: user.UserName);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await using McpClient readClient = await McpTestClient.ConnectAsync(factory, readToken);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid otherTreeId = await McpTestClient.CreateTreeAsync(client, ct);

        Guid jose = await McpTestClient.CreatePersonAsync(client, treeId, "José Cabanura", ct);
        Guid josefa = await McpTestClient.CreatePersonAsync(client, treeId, "Josefa Molmisa", ct);
        Guid anaLuz = await McpTestClient.CreatePersonAsync(client, treeId, "Ana_Luz 100%", ct);
        await McpTestClient.CreatePersonAsync(client, otherTreeId, "José Elsewhere", ct);

        Task<Guid> CreatePlaceAsync(string name, Guid? parent = null) =>
            McpTestClient.CreatePlaceAsync(client, treeId, name, parent, ct);

        Guid philippines = await CreatePlaceAsync("Philippines");
        await CreatePlaceAsync("Maribojoc");
        Guid cebu = await CreatePlaceAsync("Cebú", philippines);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Maribojoc Church. Religious Marriage Records"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "names": [{"ref": "a", "nameAsWritten": "Ana"}]
            }
            """,
            ct);
        Guid sourceId = bundle.GetProperty("sourceId").GetGuid();

        async Task<JsonElement> SearchAsync(McpClient who, Guid tree, string kind, string query, string extra = "") =>
            await McpTestClient.CallOkAsync(
                who,
                "search",
                $$$"""{"treeId": "{{{tree}}}", "kind": "{{{kind}}}", "query": {{{JsonSerializer.Serialize(query)}}}{{{extra}}}}""",
                ct);

        static Guid[] Ids(JsonElement result) =>
            result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();

        JsonElement joses = await SearchAsync(client, treeId, "person", "JOSE");
        Assert.Equal("person", joses.GetProperty("kind").GetString());
        Assert.Equal([jose, josefa], Ids(joses));
        Assert.False(joses.GetProperty("truncated").GetBoolean());
        Assert.Equal("José Cabanura", joses.GetProperty("results")[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        Assert.Equal([jose], Ids(await SearchAsync(client, treeId, "person", "cabañura")));

        JsonElement places = await SearchAsync(client, treeId, "place", "cebu");
        Assert.Equal([cebu], Ids(places));
        Assert.Equal(philippines, places.GetProperty("results")[0].GetProperty("parentPlaceId").GetGuid());
        Assert.Equal("Cebú", places.GetProperty("results")[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        Assert.Equal([sourceId], Ids(await SearchAsync(client, treeId, "source", "marriage")));
        Assert.Empty(Ids(await SearchAsync(client, treeId, "person", "maribojoc")));
        Assert.Equal([anaLuz], Ids(await SearchAsync(client, treeId, "person", "%")));
        Assert.Equal([anaLuz], Ids(await SearchAsync(client, treeId, "person", "_")));

        JsonElement limited = await SearchAsync(client, treeId, "person", "jose", ", \"limit\": 1");
        Assert.Single(Ids(limited));
        Assert.True(limited.GetProperty("truncated").GetBoolean());

        Assert.Empty(Ids(await SearchAsync(client, otherTreeId, "place", "cebu")));
        Assert.Single(Ids(await SearchAsync(client, otherTreeId, "person", "jose")));
        Assert.Equal([jose, josefa], Ids(await SearchAsync(readClient, treeId, "person", "jose")));

        async Task AssertRefusedAsync(string kind, string query, string code, string extra = "") =>
            await McpTestClient.AssertRefusedAsync(
                client,
                "search",
                $$$"""{"treeId": "{{{treeId}}}", "kind": "{{{kind}}}", "query": {{{JsonSerializer.Serialize(query)}}}{{{extra}}}}""",
                code,
                ct);

        await AssertRefusedAsync("person", "   ", "invalid_query");
        await AssertRefusedAsync("person", "jo\0se", "invalid_query");
        await AssertRefusedAsync("fact", "jose", "invalid_value");
        await AssertRefusedAsync("person", "jose", "invalid_value", ", \"limit\": 51");
        await AssertRefusedAsync("person", "jose", "invalid_value", ", \"limit\": 0");
        await McpTestClient.AssertRefusedAsync(
            client, "search", $$$"""{"treeId": "{{{Guid.NewGuid()}}}", "kind": "person", "query": "jose"}""", "tree_not_found", ct);
    }

    [Fact]
    public async Task Search_finds_a_person_by_a_spelling_on_a_linked_entry_name_and_says_which()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid otherTreeId = await McpTestClient.CreateTreeAsync(client, ct);

        Guid tomasa = await McpTestClient.CreatePersonAsync(client, treeId, "Tomasa Molina", ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, treeId, "Pedro Molinsa", ct);

        JsonElement bundle = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Libro de casamientos"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "names": [
                {"ref": "a", "nameAsWritten": "Tomasa Molinsa", "personId": "{{{tomasa}}}"},
                {"ref": "b", "nameAsWritten": "Juana Molinsay"}
              ]
            }
            """,
            ct);
        Guid citationId = bundle.GetProperty("citationId").GetGuid();

        async Task<JsonElement> SearchAsync(Guid tree, string query) =>
            await McpTestClient.CallOkAsync(
                client,
                "search",
                $$$"""{"treeId": "{{{tree}}}", "kind": "person", "query": {{{JsonSerializer.Serialize(query)}}}}""",
                ct);

        static Guid[] Ids(JsonElement result) =>
            result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();

        static string? Field(JsonElement hit, string name) =>
            hit.GetProperty("untrusted").TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        JsonElement spelling = await SearchAsync(treeId, "molinsa");
        Assert.Equal([pedro, tomasa], Ids(spelling));
        JsonElement tomasaHit = spelling.GetProperty("results")[1];
        Assert.Equal("Tomasa Molinsa", Field(tomasaHit, "writtenAs"));
        Assert.Equal("Libro de casamientos", Field(tomasaHit, "writtenInSourceTitle"));
        JsonElement pedroHit = spelling.GetProperty("results")[0];
        Assert.Null(Field(pedroHit, "writtenAs"));
        Assert.Null(Field(pedroHit, "writtenInSourceTitle"));

        JsonElement byName = await SearchAsync(treeId, "tomasa");
        Assert.Equal([tomasa], Ids(byName));
        Assert.Null(Field(byName.GetProperty("results")[0], "writtenAs"));
        Assert.Null(Field(byName.GetProperty("results")[0], "writtenInSourceTitle"));

        Assert.Empty(Ids(await SearchAsync(treeId, "molinsay")));
        Assert.Empty(Ids(await SearchAsync(otherTreeId, "molinsa")));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            db.CurrentTreeId = treeId;
            Citation citation = await db.Citations.SingleAsync(c => c.Id == citationId, ct);
            citation.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        Assert.Equal([pedro], Ids(await SearchAsync(treeId, "molinsa")));
    }
}