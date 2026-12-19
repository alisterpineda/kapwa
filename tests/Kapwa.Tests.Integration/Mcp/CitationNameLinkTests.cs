using System.Text.Json;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class CitationNameLinkTests(PostgresFixture postgres)
{
    private const string CitationJson = """
        {
          "source": {"title": "Register L"},
          "citation": {"locator": "no. 1", "repositories": [{"repositoryName": "FamilySearch", "url": "https://records.example/L"}]},
          "names": [{"ref": "first", "nameAsWritten": "Ana"}, {"ref": "second", "nameAsWritten": "Luis"}]
        }
        """;

    private static string LinkJson(Guid citationId, Guid citationNameId, Guid personId) =>
        JsonSerializer.Serialize(new { citationId, changeNames = new[] { new { id = citationNameId, linkPersonId = personId } } });

    [Fact]
    public async Task A_name_linked_through_update_citation_shows_on_the_person_and_a_second_person_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string writeToken, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, writeToken);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, "Rosa", ct);

        JsonElement loaded = await McpTestClient.CallOkAsync(client, "add_citation", CitationJson, ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();
        Guid first = loaded.GetProperty("names")[0].GetProperty("id").GetGuid();

        await McpTestClient.CallOkAsync(client, "update_citation", LinkJson(citationId, first, ana), ct);

        JsonElement person = await McpTestClient.CallOkAsync(client, "get_person", JsonSerializer.Serialize(new { personId = ana }), ct);
        JsonElement namedIn = Assert.Single(person.GetProperty("namedIn").EnumerateArray());
        Assert.Equal(first, namedIn.GetProperty("citationNameId").GetGuid());
        Assert.Equal(citationId, namedIn.GetProperty("citationId").GetGuid());

        await McpTestClient.AssertRefusedAsync(client, "update_citation", LinkJson(citationId, first, rosa), "already_linked", ct);
        JsonElement other = await McpTestClient.CallOkAsync(client, "get_person", JsonSerializer.Serialize(new { personId = rosa }), ct);
        Assert.Empty(other.GetProperty("namedIn").EnumerateArray());
    }
}
