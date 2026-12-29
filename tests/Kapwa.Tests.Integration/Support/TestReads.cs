using System.Text.Json;

namespace Kapwa.Tests.Integration.Support;

public static class TestReads
{
    // A text a read gives under a record's untrusted object; null when it is null or left out, as MCP leaves out an empty one.
    public static string? UntrustedText(JsonElement record, string name) =>
        record.GetProperty("untrusted").TryGetProperty(name, out JsonElement text) ? text.GetString() : null;
}
