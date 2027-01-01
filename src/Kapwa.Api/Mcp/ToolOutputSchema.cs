using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Server;

namespace Kapwa.Api.Mcp;

// Makes the output schema each tool publishes agree with what it answers. The SDK writes no property that is null, yet its schemas
// require every one a record's constructor takes, so a client that checks answers against the schema would refuse them.
public static class ToolOutputSchema
{
    // Called once, before the app serves anything: every request reads these same tools.
    public static void LeaveNullsOptional(IEnumerable<McpServerTool> tools)
    {
        foreach (McpServerTool tool in tools)
        {
            if (tool.ProtocolTool.OutputSchema is { } schema)
            {
                JsonNode node = JsonSerializer.SerializeToNode(schema)!;
                LeaveNullsOptional(node, node);
                tool.ProtocolTool.OutputSchema = JsonSerializer.SerializeToElement(node);
            }
        }
    }

    private static void LeaveNullsOptional(JsonNode? node, JsonNode root)
    {
        if (node is JsonArray items)
        {
            foreach (JsonNode? item in items)
            {
                LeaveNullsOptional(item, root);
            }
        }
        else if (node is JsonObject schema)
        {
            if (schema["required"] is JsonArray required && schema["properties"] is JsonObject properties)
            {
                required.RemoveAll(name => AllowsNull(properties[name!.GetValue<string>()], root));
                if (required.Count == 0)
                {
                    schema.Remove("required");
                }
            }

            foreach ((_, JsonNode? child) in schema)
            {
                LeaveNullsOptional(child, root);
            }
        }
    }

    private static bool AllowsNull(JsonNode? schema, JsonNode root)
    {
        // The generator writes a type it has already described as a reference to that first place, such as #/properties/life.
        while (schema?["$ref"] is { } reference)
        {
            schema = reference.GetValue<string>().Split('/').Skip(1)
                .Aggregate((JsonNode?)root, (node, name) => node?[name]);
        }

        return schema?["type"] is JsonArray types && types.Any(type => type!.GetValue<string>() == "null");
    }
}
