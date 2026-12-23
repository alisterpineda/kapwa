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
    public async Task Another_record_at_a_link_is_saved_and_only_a_repeat_is_listed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync()) { ChecksIssues = true };
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid anaId = await LoadAsync(client, Burial("no. 1", "Ana", Image), ct);
        await LoadAsync(client, Burial("no. 2", "Luis", $" {Image} "), ct);
        Assert.Empty(await IssuesAsync(client, ct));

        Guid againId = await LoadAsync(client, Burial("no. 1", "Ana", Image), ct);

        JsonElement issue = Assert.Single(await IssuesAsync(client, ct));
        Assert.Equal("duplicate_citation", issue.GetProperty("kind").GetString());
        Assert.Equal(
            new[] { anaId, againId }.Order(),
            issue.GetProperty("records").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).Order());
    }

    [Fact]
    public async Task Update_citation_saves_a_link_another_citation_has()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        await LoadAsync(client, Burial("no. 1", "Ana", Image), ct);
        Guid luisId = await LoadAsync(client, Burial("no. 2", "Luis", "https://records.example/luis"), ct);
        Guid evaId = await LoadAsync(client, Burial("no. 3", "Eva", "https://records.example/eva"), ct);
        Guid copyId = Assert.Single(await CopiesAsync(client, luisId, ct)).GetProperty("id").GetGuid();

        object[] changed = [new { id = copyId, url = Image }];
        object[] added = [new { repositoryName = "Parish office", url = Image }];
        await McpTestClient.CallOkAsync(client, "update_citation", JsonSerializer.Serialize(new { citationId = luisId, changeCopies = changed }), ct);
        await McpTestClient.CallOkAsync(client, "update_citation", JsonSerializer.Serialize(new { citationId = evaId, addCopies = added }), ct);

        Assert.Equal([Image], (await CopiesAsync(client, luisId, ct)).Select(Url));
        Assert.Contains(Image, (await CopiesAsync(client, evaId, ct)).Select(Url));
    }

    [Fact]
    public async Task No_tool_takes_the_citations_at_a_link_or_names_the_refusals_that_are_gone()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);
        string text = client.ServerInstructions + string.Join(' ', tools.Select(t => t.Description + JsonSerializer.Serialize(t.ProtocolTool.InputSchema)));
        foreach (string gone in new[] { "otherCitationIdsAtLink", "citation_exists", "relationship_exists" })
        {
            Assert.DoesNotContain(gone, text, StringComparison.Ordinal);
        }

        Guid anaId = await LoadAsync(client, Burial("no. 1", "Ana", Image), ct);
        string load = JsonSerializer.Serialize(new { source = new { title = "Burials" }, citation = new { }, names = Array.Empty<object>(), otherCitationIdsAtLink = new[] { anaId } });
        await McpTestClient.AssertRefusedAsync(client, "add_citation", load, "invalid_value", ct);
        string change = JsonSerializer.Serialize(new { citationId = anaId, otherCitationIdsAtLink = new[] { anaId } });
        await McpTestClient.AssertRefusedAsync(client, "update_citation", change, "invalid_value", ct);
    }

    private static string Burial(string locator, string name, string url) =>
        JsonSerializer.Serialize(new
        {
            source = new { title = "Burials" },
            citation = new { locator, repositories = new[] { new { repositoryName = "Archive", url } } },
            names = new[] { new { @ref = "a", nameAsWritten = name } },
        });

    private static async Task<Guid> LoadAsync(McpClient client, string arguments, CancellationToken ct) =>
        (await McpTestClient.CallOkAsync(client, "add_citation", arguments, ct)).GetProperty("citationId").GetGuid();

    private static async Task<JsonElement[]> IssuesAsync(McpClient client, CancellationToken ct) =>
        [.. (await McpTestClient.CallOkAsync(client, "find_issues", "{}", ct)).GetProperty("results").EnumerateArray()];

    private static async Task<JsonElement[]> CopiesAsync(McpClient client, Guid citationId, CancellationToken ct) =>
    [
        .. (await McpTestClient.CallOkAsync(client, "get_citation", JsonSerializer.Serialize(new { citationId }), ct))
            .GetProperty("repositories").EnumerateArray(),
    ];

    private static string? Url(JsonElement copy) => copy.GetProperty("untrusted").GetProperty("url").GetString();
}
