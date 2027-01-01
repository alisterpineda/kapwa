using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Server;

namespace Kapwa.Api.Mcp;

// Makes the schemas each tool publishes agree with what it takes and answers. Inside an argument that may be left out, the SDK lets every
// reference type be null, even one the code says never is. It also writes no property that is null, yet its output schemas require every
// one a record's constructor takes, so a client that checks answers against them would refuse some.
public static class ToolSchemas
{
    // Called once, before the app serves anything: every request reads these same tools.
    public static void Correct(IEnumerable<McpServerTool> tools)
    {
        foreach (McpServerTool tool in tools)
        {
            tool.ProtocolTool.InputSchema = Rewrite(tool.ProtocolTool.InputSchema, RefuseNullUnlessOptional);
            if (tool.ProtocolTool.OutputSchema is { } output)
            {
                // In this order: which properties may be missing is read from which may be null.
                tool.ProtocolTool.OutputSchema = Rewrite(output, root =>
                {
                    LeaveNullsOptional(root, root);
                    RefuseNull(root);
                });
            }
        }
    }

    private static JsonElement Rewrite(JsonElement schema, Action<JsonObject> change)
    {
        JsonObject root = JsonSerializer.SerializeToNode(schema)!.AsObject();
        change(root);
        return JsonSerializer.SerializeToElement(root);
    }

    // An argument may be null only where leaving it out means the same. One that is required, or an item of a list, never is.
    private static void RefuseNullUnlessOptional(JsonObject schema)
    {
        foreach (string name in Required(schema))
        {
            DropNull(schema["properties"]![name]!.AsObject());
        }

        if (schema["items"] is JsonObject items)
        {
            DropNull(items);
        }

        foreach (JsonObject child in Children(schema))
        {
            RefuseNullUnlessOptional(child);
        }
    }

    private static void LeaveNullsOptional(JsonObject schema, JsonObject root)
    {
        if (schema["required"] is JsonArray required)
        {
            required.RemoveAll(name => AllowsNull(schema["properties"]![name!.GetValue<string>()], root));
            if (required.Count == 0)
            {
                schema.Remove("required");
            }
        }

        foreach (JsonObject child in Children(schema))
        {
            LeaveNullsOptional(child, root);
        }
    }

    private static void RefuseNull(JsonObject schema)
    {
        DropNull(schema);
        foreach (JsonObject child in Children(schema))
        {
            RefuseNull(child);
        }
    }

    private static void DropNull(JsonObject schema)
    {
        if (schema["type"] is JsonArray types)
        {
            types.RemoveAll(type => type!.GetValue<string>() == "null");
            if (types.Count == 1)
            {
                schema["type"] = types[0]!.GetValue<string>();
            }
        }

        // Apart from the type, since a reference has a default beside it and no type of its own.
        if (schema.TryGetPropertyValue("default", out JsonNode? value) && value is null)
        {
            schema.Remove("default");
        }
    }

    private static bool AllowsNull(JsonNode? schema, JsonObject root)
    {
        // The generator writes a type it has already described as a reference to that first place, such as #/properties/life.
        while (schema?["$ref"] is { } reference)
        {
            schema = reference.GetValue<string>().Split('/').Skip(1)
                .Aggregate((JsonNode?)root, (node, name) => node?[name]);
        }

        return schema?["type"] is JsonArray types && types.Any(type => type!.GetValue<string>() == "null");
    }

    private static IEnumerable<string> Required(JsonObject schema) =>
        schema["required"] is JsonArray required ? required.Select(name => name!.GetValue<string>()) : [];

    // The schemas inside one: of its properties, of a list's items and of a map's values.
    private static IEnumerable<JsonObject> Children(JsonObject schema) =>
        (schema["properties"]?.AsObject().Select(property => property.Value) ?? [])
            .Append(schema["items"])
            .Append(schema["additionalProperties"])
            .OfType<JsonObject>();
}
