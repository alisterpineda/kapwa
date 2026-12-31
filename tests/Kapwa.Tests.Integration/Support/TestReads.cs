using System.Text.Json;

namespace Kapwa.Tests.Integration.Support;

public static class TestReads
{
    // A text a read gives under a record's untrusted object; null when it is null or left out, as MCP leaves out an empty one.
    public static string? UntrustedText(JsonElement record, string name) =>
        record.GetProperty("untrusted").TryGetProperty(name, out JsonElement text) ? text.GetString() : null;

    // A place's coordinates; null when they are null or left out, as MCP leaves out empty ones.
    public static (decimal? Latitude, decimal? Longitude) Coordinates(JsonElement place)
    {
        decimal? Read(string name) => place.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : null;
        return (Read("latitude"), Read("longitude"));
    }
}
