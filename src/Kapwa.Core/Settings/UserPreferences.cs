using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Core.Settings;

// Reads and writes a user's preferences, one area at a time. They are not part of the tree, so no write of them runs in a write run.
public sealed class UserPreferences(KapwaDbContext db)
{
    // An area with no row reads as its defaults.
    public async Task<T> GetAsync<T>(Guid userId, CancellationToken ct)
        where T : IPreferencesArea, new()
    {
        string key = T.Key;
        string? value = await db.UserPreferenceRows.AsNoTracking()
            .Where(p => p.UserId == userId && p.Key == key)
            .Select(p => p.Value)
            .SingleOrDefaultAsync(ct);
        return AreaJson.Read<T>(value);
    }

    // One area for several users, by user ID. A user with no row is left out.
    public async Task<Dictionary<Guid, T>> GetManyAsync<T>(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
        where T : IPreferencesArea, new()
    {
        string key = T.Key;
        Dictionary<Guid, string> values = await db.UserPreferenceRows.AsNoTracking()
            .Where(p => userIds.Contains(p.UserId) && p.Key == key)
            .ToDictionaryAsync(p => p.UserId, p => p.Value, ct);
        return values.ToDictionary(v => v.Key, v => AreaJson.Read<T>(v.Value));
    }

    // Reads the area and applies the change under a lock, so two changes to different parts of one area at once both stay.
    public Task UpdateAsync<T>(Guid userId, Action<T> change, CancellationToken ct)
        where T : IPreferencesArea, new() =>
        UpdateAsync<T>(
            userId,
            (area, _) =>
            {
                change(area);
                return Task.CompletedTask;
            },
            ct);

    // The same for a change that reads the tree to be made. One that throws leaves the area as it was.
    public async Task UpdateAsync<T>(Guid userId, Func<T, CancellationToken, Task> change, CancellationToken ct)
        where T : IPreferencesArea, new()
    {
        string key = T.Key;
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        await RecordLocks.LockPreferencesAsync(db, ct);
        UserPreference? row = await db.UserPreferenceRows.SingleOrDefaultAsync(p => p.UserId == userId && p.Key == key, ct);
        string json = await AreaJson.ChangeAsync<T>(row?.Value, area => change(area, ct));
        if (row is null)
        {
            db.UserPreferenceRows.Add(new UserPreference { UserId = userId, Key = key, Value = json });
        }
        else
        {
            row.Value = json;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
