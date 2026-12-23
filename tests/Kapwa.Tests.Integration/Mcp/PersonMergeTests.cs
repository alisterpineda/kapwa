using System.Net;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class PersonMergeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Tools_lead_a_merged_person_to_the_one_kept()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = await McpTestClient.CreatePersonAsync(client, "Maria Santos", ct);
        Guid b = await McpTestClient.CreatePersonAsync(client, "Maria Santos", ct);
        Guid other = await McpTestClient.CreatePersonAsync(client, "Jose Cruz", ct);
        JsonElement loaded = await McpTestClient.CallOkAsync(
            client,
            "add_citation",
            JsonSerializer.Serialize(new { source = new { title = "Register" }, citation = new { locator = "no. 1" }, names = new[] { new { @ref = "maria", nameAsWritten = "Maria", personId = b } } }),
            ct);
        Guid citationId = loaded.GetProperty("citationId").GetGuid();
        JsonElement citation = await McpTestClient.CallOkAsync(client, "get_citation", JsonSerializer.Serialize(new { citationId }), ct);
        Guid name = Assert.Single(citation.GetProperty("names").EnumerateArray()).GetProperty("id").GetGuid();

        JsonElement preview = await WebTestClient.GetOkAsync(web, $"/api/persons/{a}/merge-preview?into={b}", ct);
        HttpResponseMessage merged = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/persons/{a}/merge", new { intoPersonId = b, fingerprint = preview.GetProperty("fingerprint").GetString() }, ct);
        Assert.Equal(HttpStatusCode.NoContent, merged.StatusCode);

        JsonElement read = await McpTestClient.CallOkAsync(client, "get_people", JsonSerializer.Serialize(new { personIds = new[] { a, b } }), ct);
        Assert.Equal(b, Assert.Single(read.GetProperty("people").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Empty(read.GetProperty("notFound").EnumerateArray());

        async Task Refused(string tool, object arguments)
        {
            CallToolResult result = await McpTestClient.CallJsonAsync(client, tool, JsonSerializer.Serialize(arguments), ct);
            Assert.True(result.IsError);
            Assert.StartsWith("person_merged", McpTestClient.Text(result));
            Assert.Contains(b.ToString(), McpTestClient.Text(result));
        }

        await Refused("update_person", new { personId = a, sex = "female" });
        await Refused("create_fact", new { type = "birth", participants = new[] { new { personId = a, role = "child" } } });
        await Refused("create_relationship", new { parentPersonId = other, childPersonId = a });
        await Refused("update_citation", new { citationId, changeNames = new[] { new { id = name, linkPersonId = a } } });
    }
}
