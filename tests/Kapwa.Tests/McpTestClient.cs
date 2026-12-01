using System.Text.Json;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public static class McpTestClient
{
    public static async Task<McpClient> ConnectAsync(KapwaApiFactory factory, string? token)
    {
        Dictionary<string, string>? headers = token is null
            ? null
            : new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" };
        HttpClientTransport transport = new(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = headers,
            },
            factory.CreateClient(),
            null,
            true);
        return await McpClient.CreateAsync(transport, cancellationToken: TestContext.Current.CancellationToken);
    }

    public static async Task<CallToolResult> CallJsonAsync(McpClient client, string tool, string argumentsJson, CancellationToken ct)
    {
        using JsonDocument document = JsonDocument.Parse(argumentsJson);
        Dictionary<string, object?> arguments = [];
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            arguments[property.Name] = property.Value.Clone();
        }

        return await client.CallToolAsync(tool, arguments, cancellationToken: ct);
    }

    public static async Task<JsonElement> CallOkAsync(McpClient client, string tool, string argumentsJson, CancellationToken ct)
    {
        CallToolResult result = await CallJsonAsync(client, tool, argumentsJson, ct);
        Assert.NotEqual(true, result.IsError);
        return result.StructuredContent!.Value;
    }

    public static async Task AssertRefusedAsync(McpClient client, string tool, string argumentsJson, string code, CancellationToken ct)
    {
        CallToolResult refused = await CallJsonAsync(client, tool, argumentsJson, ct);
        Assert.True(refused.IsError);
        Assert.StartsWith(code, Text(refused));
    }

    public static async Task<Guid> CreatePersonAsync(McpClient client, Guid treeId, string name, CancellationToken ct) =>
        (await CallOkAsync(client, "create_conclusion", $$$"""{"treeId": "{{{treeId}}}", "kind": "person", "person": {"nameAsWritten": "{{{name}}}"}}""", ct))
            .GetProperty("id").GetGuid();

    public static async Task<Guid> CreatePlaceAsync(McpClient client, Guid treeId, string name, Guid? parentPlaceId, CancellationToken ct)
    {
        string parentJson = parentPlaceId is null ? "" : $$$""", "parentPlaceId": "{{{parentPlaceId}}}" """;
        JsonElement created = await CallOkAsync(
            client, "create_conclusion", $$$"""{"treeId": "{{{treeId}}}", "kind": "place", "place": {"name": "{{{name}}}"{{{parentJson}}}}}""", ct);
        Assert.Equal("place", created.GetProperty("kind").GetString());
        return created.GetProperty("id").GetGuid();
    }

    public static async Task LinkAsync(McpClient client, Guid treeId, Guid recordPersonId, Guid personId, CancellationToken ct) =>
        await CallOkAsync(
            client,
            "link_record_persons",
            $$$"""{"treeId": "{{{treeId}}}", "links": [{"recordPersonId": "{{{recordPersonId}}}", "personId": "{{{personId}}}", "confidence": "high"}]}""",
            ct);

    public static string Text(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    public static async Task<Guid> CreateTreeAsync(McpClient client, CancellationToken ct)
    {
        CallToolResult created = await client.CallToolAsync(
            "create_tree",
            new Dictionary<string, object?> { ["name"] = $"tree-{Guid.NewGuid()}" },
            cancellationToken: ct);
        Assert.NotEqual(true, created.IsError);
        return created.StructuredContent!.Value.GetProperty("treeId").GetGuid();
    }
}