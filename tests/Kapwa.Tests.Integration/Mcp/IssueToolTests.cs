using System.Text.Json;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class IssueToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_editor_s_client_finds_issues_by_kind()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        // A burial before the birth, and a living person named on a citation. A new instance masks visitors.
        Guid pedro = await McpTestClient.CreatePersonAsync(client, "Pedro Reyes", ct);
        await McpTestClient.AddFactAsync(client, "birth", "child", pedro, "1892", ct);
        await McpTestClient.AddFactAsync(client, "death", "subject", pedro, "1950", ct);
        await McpTestClient.AddFactAsync(client, "burial", "subject", pedro, "1890", ct);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);
        await McpTestClient.CallOkAsync(
            client, "add_citation", $$$"""{"source": {"title": "Register"}, "citation": {}, "names": [{"ref": "a", "personId": "{{{ana}}}"}]}""", ct);

        async Task<string[]> KindsAsync(string arguments) =>
        [
            .. (await McpTestClient.CallOkAsync(client, "find_issues", arguments, ct)).GetProperty("results").EnumerateArray()
                .Select(i => i.GetProperty("kind").GetString()!),
        ];

        Assert.Equal(["fact_before_birth", "citation_about_living"], await KindsAsync("{}"));
        Assert.Equal(["citation_about_living"], await KindsAsync("""{"kinds": ["citation_about_living"]}"""));
        Assert.Equal(["fact_before_birth"], await KindsAsync("""{"query": "pedro"}"""));
        JsonElement second = await McpTestClient.CallOkAsync(client, "find_issues", """{"page": 2, "pageSize": 1}""", ct);
        Assert.Equal(2, second.GetProperty("total").GetInt32());
        Assert.Equal("citation_about_living", Assert.Single(second.GetProperty("results").EnumerateArray()).GetProperty("kind").GetString());
        Assert.Empty(await KindsAsync("""{"state": "dismissed"}"""));
        await McpTestClient.AssertRefusedAsync(client, "find_issues", """{"pageSize": 51}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "find_issues", """{"kinds": ["bad"]}""", "invalid_value", ct);
    }
}
