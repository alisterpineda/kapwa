using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Api.Mcp;

using ModelContextProtocol.Server;

using Xunit;

namespace Kapwa.Tests.Unit;

public class ToolSchemasTests
{
    [Fact]
    public void An_argument_allows_null_only_where_it_may_be_left_out()
    {
        // The list may be left out, since only inside such an argument does the SDK allow null where the code does not.
        McpServerTool tool = McpServerTool.Create((string title, Item[]? items = null) => "", new McpServerToolCreateOptions { Name = "take" });

        ToolSchemas.Correct([tool]);

        AssertSchema("""
            {
              "type": "object",
              "properties": {
                "title": { "type": "string" },
                "items": {
                  "type": ["array", "null"],
                  "items": {
                    "type": "object",
                    "properties": {
                      "name": { "type": "string" },
                      "tags": { "type": ["array", "null"], "items": { "type": "string" }, "default": null }
                    },
                    "required": ["name"]
                  },
                  "default": null
                }
              },
              "required": ["title"]
            }
            """, tool.ProtocolTool.InputSchema.GetRawText());
    }

    // The server leaves a null out of its answer, so what can be null may be missing and is never null.
    [Fact]
    public void An_answer_may_lack_what_can_be_null_and_never_gives_it_as_null()
    {
        McpServerTool tool = McpServerTool.Create(() => "", new McpServerToolCreateOptions { Name = "give" });
        tool.ProtocolTool.OutputSchema = JsonElement.Parse("""
            {
              "type": "object",
              "properties": {
                "birth": {
                  "type": ["object", "null"],
                  "properties": { "year": { "type": "integer" }, "place": { "type": ["string", "null"] } },
                  "required": ["year", "place"]
                },
                "death": { "$ref": "#/properties/birth", "default": null },
                "only": { "type": "object", "properties": { "note": { "type": ["string", "null"], "default": null } }, "required": ["note"] }
              },
              "required": ["birth", "death", "only"]
            }
            """);

        ToolSchemas.Correct([tool]);

        // Death is a reference to birth, which can be null, so neither is required.
        AssertSchema("""
            {
              "type": "object",
              "properties": {
                "birth": {
                  "type": "object",
                  "properties": { "year": { "type": "integer" }, "place": { "type": "string" } },
                  "required": ["year"]
                },
                "death": { "$ref": "#/properties/birth" },
                "only": { "type": "object", "properties": { "note": { "type": "string" } } }
              },
              "required": ["only"]
            }
            """, tool.ProtocolTool.OutputSchema!.Value.GetRawText());
    }

    private static void AssertSchema(string expected, string actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)), actual);

    private sealed record Item(string Name, IReadOnlyList<string>? Tags = null);
}
