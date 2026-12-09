using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// What a load of a citation has found out about rows changed in the browser, and the rows it left alone because of it.
// A row is edited by hand when its latest audit row came from the web client, and made by hand when its first did.
internal sealed class HandEdits(KapwaDbContext db)
{
    public const string EditedByHand = "edited_by_hand";
    public const string DeletedByHand = "deleted_by_hand";

    private readonly Dictionary<(string RecordType, Guid Id), (bool Edited, bool Made)> known = [];
    private readonly HashSet<(string RecordType, Guid Id)> listed = [];

    public List<SkippedRow> Skipped { get; } = [];

    // The positions of the fact items and the relationship items this load skipped whole.
    public HashSet<int> SkippedFacts { get; } = [];

    public HashSet<int> SkippedRelationships { get; } = [];

    // The refs of names that stand for nobody because their row was edited, made or deleted by hand, each with the row that says why.
    public Dictionary<string, SkippedRow> NamesForNobody { get; } = new(StringComparer.Ordinal);

    // The refs of names edited by hand that still hold a person, who may not be the one the bundle linked, each with the name's row.
    public Dictionary<string, SkippedRow> NamesKeptAsEdited { get; } = new(StringComparer.Ordinal);

    public async Task LoadAsync(string recordType, IEnumerable<Guid> ids, CancellationToken ct)
    {
        List<Guid> wanted = ids.Distinct().Where(id => !known.ContainsKey((recordType, id))).ToList();
        if (wanted.Count == 0)
        {
            return;
        }

        var rows = await db.AuditEntries.AsNoTracking()
            .Where(a => a.RecordType == recordType && wanted.Contains(a.RecordId))
            .Select(a => new { a.RecordId, a.ClientId, a.Timestamp, a.Id })
            .ToListAsync(ct);
        ILookup<Guid, (string ClientId, DateTimeOffset Timestamp, Guid Id)> byRecord =
            rows.ToLookup(r => r.RecordId, r => (r.ClientId, r.Timestamp, r.Id));
        foreach (Guid id in wanted)
        {
            List<(string ClientId, DateTimeOffset Timestamp, Guid Id)> history = byRecord[id].OrderBy(r => r.Timestamp).ThenBy(r => r.Id).ToList();
            known[(recordType, id)] = history.Count == 0
                ? (false, false)
                : (Actor.IsReservedClientId(history[^1].ClientId), Actor.IsReservedClientId(history[0].ClientId));
        }
    }

    public bool Edited(string recordType, Guid id) => known.TryGetValue((recordType, id), out var state) && state.Edited;

    public bool Made(string recordType, Guid id) => known.TryGetValue((recordType, id), out var state) && state.Made;

    // Lists a row once, however many items give a reason to.
    public void Skip(SkippedRow row)
    {
        if (listed.Add((row.RecordType, row.Id)))
        {
            Skipped.Add(row);
        }
    }
}