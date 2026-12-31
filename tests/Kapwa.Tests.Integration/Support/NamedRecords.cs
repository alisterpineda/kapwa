using System.Text.Json;

namespace Kapwa.Tests.Integration.Support;

// Reads a record as the lists that lead to it name it.
public static class NamedRecords
{
    public static Guid IdOf(JsonElement record) => record.GetProperty("id").GetGuid();

    public static string? TitleOf(JsonElement record) => record.GetProperty("untrusted").GetProperty("title").GetString();
}
