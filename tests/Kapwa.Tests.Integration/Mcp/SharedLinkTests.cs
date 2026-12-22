using System.Text.Json;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

// Several records on one register image share the image's link.
public class SharedLinkTests(PostgresFixture postgres)
{
    private const string Image = "https://records.example/image/7";

    [Fact]
    public async Task Another_record_on_the_same_image_is_loaded_once_every_citation_there_is_listed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement ana = await McpTestClient.CallOkAsync(client, "add_citation", Burial("no. 1", "Ana", Image), ct);
        Guid anaId = ana.GetProperty("citationId").GetGuid();
        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);

        JsonElement listed = Assert.Single(await RefusedAsync(client, "add_citation", Burial("no. 2", "Luis", $" {Image} "), ct));
        Assert.Equal(anaId, listed.GetProperty("citationId").GetGuid());
        Assert.Equal(ana.GetProperty("sourceId").GetGuid(), listed.GetProperty("sourceId").GetGuid());
        JsonElement untrusted = listed.GetProperty("untrusted");
        Assert.Equal("Burials", untrusted.GetProperty("sourceTitle").GetString());
        Assert.Equal("no. 1", untrusted.GetProperty("locator").GetString());
        Assert.Equal(["Ana"], untrusted.GetProperty("names").EnumerateArray().Select(n => n.GetString()));
        Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));

        string luisLoad = Burial("no. 2", "Luis", Image, anaId);
        Guid luisId = (await McpTestClient.CallOkAsync(client, "add_citation", luisLoad, ct)).GetProperty("citationId").GetGuid();

        // The same load again is refused, since the citation it made is not listed, and so is a third record that lists only one.
        Assert.Equal([anaId, luisId], Ids(await RefusedAsync(client, "add_citation", luisLoad, ct)));
        Assert.Equal([anaId, luisId], Ids(await RefusedAsync(client, "add_citation", Burial("no. 3", "Eva", Image, luisId), ct)));
        await McpTestClient.CallOkAsync(client, "add_citation", Burial("no. 3", "Eva", Image, luisId, anaId), ct);

        JsonElement found = await McpTestClient.SearchAsync(client, $$$"""{"kind": "citation", "url": "{{{Image}}}"}""", ct);
        Assert.Equal(
            ["Ana", "Eva", "Luis"],
            found.GetProperty("results").EnumerateArray()
                .Select(h => Assert.Single(h.GetProperty("untrusted").GetProperty("names").EnumerateArray()).GetString())
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Update_citation_refuses_a_link_new_to_it_that_another_citation_has_unless_that_one_is_listed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid anaId = (await McpTestClient.CallOkAsync(client, "add_citation", Burial("no. 1", "Ana", Image), ct)).GetProperty("citationId").GetGuid();
        Guid luisId = (await McpTestClient.CallOkAsync(client, "add_citation", Burial("no. 2", "Luis", "https://records.example/luis"), ct)).GetProperty("citationId").GetGuid();
        JsonElement before = await McpTestClient.CallOkAsync(client, "get_citation", JsonSerializer.Serialize(new { citationId = luisId }), ct);
        Guid copyId = Assert.Single(before.GetProperty("repositories").EnumerateArray()).GetProperty("id").GetGuid();

        object[] changed = [new { id = copyId, url = Image }];
        object[] added = [new { repositoryName = "Parish office", url = Image }];
        Assert.Equal([anaId], Ids(await RefusedAsync(client, "update_citation", JsonSerializer.Serialize(new { citationId = luisId, changeCopies = changed }), ct)));
        Assert.Equal([anaId], Ids(await RefusedAsync(client, "update_citation", JsonSerializer.Serialize(new { citationId = luisId, addCopies = added }), ct)));
        JsonElement after = await McpTestClient.CallOkAsync(client, "get_citation", JsonSerializer.Serialize(new { citationId = luisId }), ct);
        Assert.Equal(before.GetRawText(), after.GetRawText());

        await McpTestClient.CallOkAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId = luisId, changeCopies = changed, otherCitationIdsAtLink = new[] { anaId } }), ct);

        // A link the citation already has is not asked about again.
        await McpTestClient.CallOkAsync(
            client, "update_citation", JsonSerializer.Serialize(new { citationId = luisId, changeCopies = new[] { new { id = copyId, locator = "image 7", url = Image } } }), ct);
    }

    private static string Burial(string locator, string name, string url, params Guid[] others) =>
        JsonSerializer.Serialize(new
        {
            source = new { title = "Burials" },
            citation = new { locator, repositories = new[] { new { repositoryName = "Archive", url } } },
            names = new[] { new { @ref = "a", nameAsWritten = name } },
            otherCitationIdsAtLink = others,
        });

    private static Guid[] Ids(JsonElement[] citations) => [.. citations.Select(c => c.GetProperty("citationId").GetGuid())];

    // The citations a citation_exists refusal lists, on the line under its message.
    private static async Task<JsonElement[]> RefusedAsync(McpClient client, string tool, string arguments, CancellationToken ct)
    {
        CallToolResult refused = await McpTestClient.CallJsonAsync(client, tool, arguments, ct);
        Assert.True(refused.IsError);
        string[] lines = McpTestClient.Text(refused).Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("citation_exists: ", lines[0]);
        return [.. JsonSerializer.Deserialize<JsonElement>(lines[1]).GetProperty("citations").EnumerateArray()];
    }
}
