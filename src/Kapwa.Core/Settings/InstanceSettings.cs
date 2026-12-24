using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Settings;

// Reads and writes the instance's settings, one area at a time.
public sealed class InstanceSettings(KapwaDbContext db, TreeWriter writer, TimeProvider clock)
{
    // An area with no row reads as its defaults.
    public async Task<T> GetAsync<T>(CancellationToken ct)
        where T : ISettingsArea, new()
    {
        string key = T.Key;
        string? value = await db.InstanceSettingRows.AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .SingleOrDefaultAsync(ct);
        return AreaJson.Read<T>(value);
    }

    // Reads the area and applies the change under the write lock, so two changes to different parts of one area at
    // once both stay.
    public async Task UpdateAsync<T>(Actor actor, Action<T> change, CancellationToken ct)
        where T : ISettingsArea, new()
    {
        string key = T.Key;
        await writer.RunAsync(actor, async ct =>
        {
            InstanceSetting? row = await db.InstanceSettingRows.SingleOrDefaultAsync(s => s.Key == key, ct);
            string json = AreaJson.Change(row?.Value, change);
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

    public async Task SetAsync<T>(Actor actor, T value, CancellationToken ct)
        where T : ISettingsArea, new()
    {
        string key = T.Key;
        string json = AreaJson.Write(value);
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
