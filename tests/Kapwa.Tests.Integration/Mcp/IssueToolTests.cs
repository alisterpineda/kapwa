using System.Diagnostics;
using System.Text.Json;

using ModelContextProtocol.Client;

using Npgsql;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class IssueToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_editor_s_client_finds_issues_by_category_and_kind()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync()) { ChecksIssues = true };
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

        Assert.Equal(["citation_about_living", "fact_before_birth"], await KindsAsync("{}"));
        Assert.Equal(["fact_before_birth"], await KindsAsync("""{"categories": ["data"]}"""));
        Assert.Equal(["citation_about_living"], await KindsAsync("""{"kinds": ["citation_about_living"]}"""));
        Assert.Equal(["fact_before_birth"], await KindsAsync("""{"query": "pedro"}"""));
        JsonElement second = await McpTestClient.CallOkAsync(client, "find_issues", """{"page": 2, "pageSize": 1}""", ct);
        Assert.Equal(2, second.GetProperty("total").GetInt32());
        Assert.Equal("fact_before_birth", Assert.Single(second.GetProperty("results").EnumerateArray()).GetProperty("kind").GetString());
        Assert.Empty(await KindsAsync("""{"state": "dismissed"}"""));
        await McpTestClient.AssertRefusedAsync(client, "find_issues", """{"pageSize": 51}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "find_issues", """{"kinds": ["bad"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "find_issues", """{"categories": ["bad"]}""", "invalid_value", ct);
    }

    [Fact]
    public async Task Find_issues_gives_possible_duplicate_people()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync()) { ChecksIssues = true };
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        // Two people of one name with one mother, beside a contradiction that the kind leaves out.
        await ContradictionAsync(client, "Pedro Reyes", ct);
        Guid mother = await McpTestClient.CreatePersonAsync(client, "Maria Santos", ct);
        Guid[] twice =
        [
            await McpTestClient.CreatePersonAsync(client, "José Cruz", ct),
            await McpTestClient.CreatePersonAsync(client, "Jose Cruz", ct),
        ];
        foreach (Guid child in twice)
        {
            await McpTestClient.CallOkAsync(client, "create_relationship", $$"""{"parentPersonId": "{{mother}}", "childPersonId": "{{child}}"}""", ct);
        }

        JsonElement found = await McpTestClient.CallOkAsync(client, "find_issues", """{"kinds": ["possible_duplicate_people"]}""", ct);

        JsonElement issue = Assert.Single(found.GetProperty("results").EnumerateArray());
        Assert.Equal("possible_duplicate_people", issue.GetProperty("kind").GetString());
        Assert.Equal("data", issue.GetProperty("category").GetString());
        (string?, Guid)[] records =
        [
            .. issue.GetProperty("records").EnumerateArray().Select(r => (r.GetProperty("type").GetString(), r.GetProperty("id").GetGuid())),
        ];
        Assert.Equal([.. twice.Order().Select(id => ((string?)"person", id))], records);
    }

    [Fact]
    public async Task Find_issues_answers_with_the_issues_of_the_write_just_made()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync()) { ChecksIssues = true };
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        // The check made at startup is over before anything is written, so only the writes can bring another.
        await factory.IssuesCoveredAsync(ct);
        await ContradictionAsync(client, "Pedro Reyes", ct);
        JsonElement found = await McpTestClient.CallOkAsync(client, "find_issues", "{}", ct);

        Assert.Equal("fact_before_birth", Assert.Single(found.GetProperty("results").EnumerateArray()).GetProperty("kind").GetString());
        Assert.False(found.GetProperty("mayBeOutOfDate").GetBoolean());
        Assert.Equal(JsonValueKind.String, found.GetProperty("checkedAt").ValueKind);
    }

    [Fact]
    public async Task Find_issues_says_when_its_list_may_be_out_of_date()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString) { ChecksIssues = true };
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await ContradictionAsync(client, "Pedro Reyes", ct);
        await factory.IssuesCoveredAsync(ct);
        JsonElement before = await McpTestClient.CallOkAsync(client, "find_issues", "{}", ct);

        await using NpgsqlConnection holder = new(connectionString);
        await holder.OpenAsync(ct);

        // The check reads this table and the writes below do not, so they finish while the check waits. Disposing the
        // transaction releases the lock, also when an assertion below fails.
        await using NpgsqlTransaction transaction = await holder.BeginTransactionAsync(ct);
        await using NpgsqlCommand hold = new("""LOCK TABLE "CitationHoldings" IN ACCESS EXCLUSIVE MODE""", holder, transaction);
        await hold.ExecuteNonQueryAsync(ct);
        await ContradictionAsync(client, "Juan Cruz", ct).WaitAsync(TimeSpan.FromSeconds(10), ct);

        Stopwatch waited = Stopwatch.StartNew();
        JsonElement found = await McpTestClient.CallOkAsync(client, "find_issues", "{}", ct).WaitAsync(TimeSpan.FromSeconds(20), ct);

        Assert.True(waited.Elapsed >= TimeSpan.FromSeconds(9.5), $"The call answered after {waited.Elapsed}.");
        Assert.Single(found.GetProperty("results").EnumerateArray());
        Assert.True(found.GetProperty("mayBeOutOfDate").GetBoolean());
        Assert.Equal(before.GetProperty("checkedAt").GetString(), found.GetProperty("checkedAt").GetString());
    }

    // A person with a burial dated before their birth.
    private static async Task ContradictionAsync(McpClient client, string name, CancellationToken ct)
    {
        Guid person = await McpTestClient.CreatePersonAsync(client, name, ct);
        await McpTestClient.AddFactAsync(client, "birth", "child", person, "1892", ct);
        await McpTestClient.AddFactAsync(client, "death", "subject", person, "1950", ct);
        await McpTestClient.AddFactAsync(client, "burial", "subject", person, "1890", ct);
    }
}
