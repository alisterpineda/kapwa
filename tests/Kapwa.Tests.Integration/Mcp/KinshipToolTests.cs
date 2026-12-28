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

        JsonElement read = await KinshipAsync(grandchild, grandmother);
        JsonElement connection = Assert.Single(read.GetProperty("connections").EnumerateArray());
        Assert.Equal("grandmother", connection.GetProperty("kin").GetString());
        // A place name comes from a record, so it is not given outside an untrusted object.
        Assert.All(read.GetProperty("people").EnumerateArray(), p => Assert.False(p.TryGetProperty("birthPlace", out _)));
        Assert.Equal(grandmother, Assert.Single(connection.GetProperty("ancestorIds").EnumerateArray()).GetGuid());
        Assert.Equal(2, connection.GetProperty("toPerson").GetArrayLength());
        Assert.Equal(0, connection.GetProperty("toOther").GetArrayLength());

        JsonElement back = await KinshipAsync(grandmother, grandchild);
        Assert.Equal("grandchild", Assert.Single(back.GetProperty("connections").EnumerateArray()).GetProperty("kin").GetString());

        Assert.Empty((await KinshipAsync(grandchild, stranger)).GetProperty("connections").EnumerateArray());

        await McpTestClient.AssertRefusedAsync(client, "get_kinship", Arguments(grandchild, Guid.NewGuid()), "person_not_found", ct);
        await McpTestClient.AssertRefusedAsync(client, "get_kinship", Arguments(grandchild, grandchild), "invalid_value", ct);

        static string Arguments(Guid personId, Guid otherPersonId) =>
            $$$"""{"personId": "{{{personId}}}", "otherPersonId": "{{{otherPersonId}}}"}""";

        Task<JsonElement> KinshipAsync(Guid personId, Guid otherPersonId) =>
            McpTestClient.CallOkAsync(client, "get_kinship", Arguments(personId, otherPersonId), ct);
    }
}
