using System.Text.Json;

namespace Kapwa.Core.Settings;

// How one area of settings or preferences is stored as JSON.
internal static class AreaJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    // An area with nothing stored reads as its defaults; a stored field the area no longer has is ignored.
    public static T Read<T>(string? json)
        where T : new() =>
        json is null ? new T() : JsonSerializer.Deserialize<T>(json, Options) ?? new T();

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    // The stored area with the change applied.
    public static async Task<string> ChangeAsync<T>(string? json, Func<T, Task> change)
        where T : new()
    {
        T value = Read<T>(json);
        await change(value);
        return Write(value);
    }

    // The same for a change with nothing to wait for.
    public static string Change<T>(string? json, Action<T> change)
        where T : new()
    {
        T value = Read<T>(json);
        change(value);
        return Write(value);
    }
}
