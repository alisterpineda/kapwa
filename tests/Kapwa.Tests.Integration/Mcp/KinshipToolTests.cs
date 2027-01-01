using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class KinshipToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Get_kinship_says_how_two_people_are_related()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);

        // An admin first, so no token check below makes its user admin.
        await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string token, _) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid grandmother = await McpTestClient.CreatePersonAsync(client, "Rosa Cruz", ct);
        await McpTestClient.CallOkAsync(client, "update_person", $$$"""{"personId": "{{{grandmother}}}", "sex": "female"}""", ct);
        Guid parent = await McpTestClient.CreatePersonAsync(client, "Luis Cruz", ct);
        Guid grandchild = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);
        Guid stranger = await McpTestClient.CreatePersonAsync(client, "Pedro Reyes", ct);
        await McpTestClient.RelateAsync(client, grandmother, parent, ct);
        await McpTestClient.RelateAsync(client, parent, grandchild, ct);

        JsonElement read = await KinshipAsync(client, grandchild, grandmother, ct);
        JsonElement connection = Assert.Single(read.GetProperty("connections").EnumerateArray());
        Assert.Equal("grandmother", connection.GetProperty("kin").GetString());
        // A place name comes from a record, so it is not given outside an untrusted object.
        Assert.All(read.GetProperty("people").EnumerateArray(), p => Assert.False(p.TryGetProperty("birthPlace", out _)));
        Assert.Equal(grandmother, Assert.Single(connection.GetProperty("ancestorIds").EnumerateArray()).GetGuid());
        Assert.Equal(2, connection.GetProperty("toPerson").GetArrayLength());
        Assert.Equal(0, connection.GetProperty("toOther").GetArrayLength());

        JsonElement back = await KinshipAsync(client, grandmother, grandchild, ct);
        Assert.Equal("grandchild", Assert.Single(back.GetProperty("connections").EnumerateArray()).GetProperty("kin").GetString());

        Assert.Empty((await KinshipAsync(client, grandchild, stranger, ct)).GetProperty("connections").EnumerateArray());

        await McpTestClient.AssertRefusedAsync(client, "get_kinship", Arguments(grandchild, Guid.NewGuid()), "person_not_found", ct);
        await McpTestClient.AssertRefusedAsync(client, "get_kinship", Arguments(grandchild, grandchild), "invalid_value", ct);
    }

    [Fact]
    public async Task Get_kinship_names_the_possible_match_a_connection_rests_on()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid child = await McpTestClient.CreatePersonAsync(client, "Ana Cruz", ct);
        Guid parent = await McpTestClient.CreatePersonAsync(client, "Luis Cruz", ct);
        Guid recorded = await McpTestClient.CreatePersonAsync(client, "Luis de la Cruz", ct);
        Guid grandparent = await McpTestClient.CreatePersonAsync(client, "Rosa Cruz", ct);
        await McpTestClient.RelateAsync(client, parent, child, ct);
        await McpTestClient.RelateAsync(client, grandparent, recorded, ct);
        Guid match = (await McpTestClient.CallOkAsync(
            client, "create_possible_match", $$$"""{"personId": "{{{parent}}}", "otherPersonId": "{{{recorded}}}"}""", ct)).GetProperty("possibleMatchId").GetGuid();

        JsonElement read = await KinshipAsync(client, child, grandparent, ct);

        JsonElement connection = Assert.Single(read.GetProperty("connections").EnumerateArray());
        Assert.Equal("grandparent", connection.GetProperty("kin").GetString());
        Assert.Equal(match, Assert.Single(connection.GetProperty("possibleMatchIds").EnumerateArray()).GetGuid());
        JsonElement[] steps = [.. connection.GetProperty("toPerson").EnumerateArray()];
        Assert.Equal([parent, child], steps.Select(s => s.GetProperty("personId").GetGuid()));
        Assert.Equal([1, 0], steps.Select(s => Assert.Single(s.GetProperty("links").EnumerateArray()).GetProperty("possibleMatchIds").GetArrayLength()));
        AssertMatch(read, parent, recorded);

        JsonElement same = await KinshipAsync(client, recorded, parent, ct);
        Assert.Empty(same.GetProperty("connections").EnumerateArray());
        AssertMatch(same, recorded, parent);

        void AssertMatch(JsonElement answer, Guid personId, Guid otherPersonId)
        {
            JsonElement named = Assert.Single(answer.GetProperty("possibleMatches").EnumerateArray());
            Assert.Equal(match, named.GetProperty("possibleMatchId").GetGuid());
            Assert.Equal(personId, named.GetProperty("personId").GetGuid());
            Assert.Equal(otherPersonId, named.GetProperty("otherPersonId").GetGuid());
        }
    }

    private static string Arguments(Guid personId, Guid otherPersonId) =>
        $$$"""{"personId": "{{{personId}}}", "otherPersonId": "{{{otherPersonId}}}"}""";

    private static Task<JsonElement> KinshipAsync(McpClient client, Guid personId, Guid otherPersonId, CancellationToken ct) =>
        McpTestClient.CallOkAsync(client, "get_kinship", Arguments(personId, otherPersonId), ct);
}
