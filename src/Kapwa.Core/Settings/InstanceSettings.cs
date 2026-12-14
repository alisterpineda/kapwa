using System.Text.Json;

using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Settings;

// Reads and writes the instance's settings, one area at a time.
public sealed class InstanceSettings(KapwaDbContext db, TreeWriter writer, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // An area with no row reads as its defaults; a stored field the area no longer has is ignored.
    public async Task<T> GetAsync<T>(CancellationToken ct)
        where T : ISettingsArea, new()
    {
        string key = T.Key;
        string? value = await db.InstanceSettingRows.AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .SingleOrDefaultAsync(ct);
        return value is null ? new T() : JsonSerializer.Deserialize<T>(value, Json) ?? new T();
    }

    public async Task SetAsync<T>(Actor actor, T value, CancellationToken ct)
        where T : ISettingsArea, new()
    {
        string key = T.Key;
        string json = JsonSerializer.Serialize(value, Json);
        await writer.RunAsync(actor, async ct =>
        {
            InstanceSetting? row = await db.InstanceSettingRows.SingleOrDefaultAsync(s => s.Key == key, ct);
            if (row is null)
            {
                db.InstanceSettingRows.Add(new InstanceSetting { Key = key, Value = json, CreatedAt = clock.GetUtcNow() });
            }
            else
            {
                row.Value = json;
            }
        }, ct);
    }
}
