using System.Collections.Concurrent;
using System.Text.Json;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using NJsonSchema;
using NJsonSchema.Validation;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

// Holds a tool's answer to the output schema the server lists for it, as a strict MCP client does.
public static class ToolOutputSchemas
{
    // Every test runs the same server code, so a tool's schema is read once for the whole run.
    private static readonly ConcurrentDictionary<string, JsonSchema> Schemas = new();

    public static async Task AssertMatchesAsync(McpClient client, string tool, CallToolResult result, CancellationToken ct)
    {
        if (result.IsError == true)
        {
            return;
        }

        if (!Schemas.TryGetValue(tool, out JsonSchema? schema))
        {
            McpClientTool listed = Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == tool);
            JsonElement published = Assert.NotNull(listed.ProtocolTool.OutputSchema);
            schema = Schemas.GetOrAdd(tool, await JsonSchema.FromJsonAsync(published.GetRawText(), ct));
        }

        JsonElement answer = Assert.NotNull(result.StructuredContent);
        ICollection<ValidationError> errors = schema.Validate(answer.GetRawText());
        Assert.True(errors.Count == 0, $"{tool} answered outside its output schema: {string.Join("; ", errors.Take(5))}");
    }
}
