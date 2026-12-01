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