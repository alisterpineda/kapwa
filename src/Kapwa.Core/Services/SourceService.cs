using Kapwa.Core.Evidence;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class SourceService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    // Makes a source on its own, with no citation, and returns its ID.
    public async Task<Guid> CreateAsync(Actor actor, NewSource source, CancellationToken ct)
    {
        RequireBody(source);
        (_, Guid sourceId) = await writer.RunAsync(
            actor,
            async ct =>
            {
                Guid sourceId = await writes.CreateSourceAsync(source.Title, source.Notes, source.Date, ct);
                await HoldingOperations.AddAsync(db, sourceId, source.Holdings, false, writes, ct);
                return sourceId;
            },
            ct);
        return sourceId;
    }

    // Saves the source's title, date and notes, and, when the source gives holdings, makes its holdings match them.
    public async Task UpdateAsync(Actor actor, Guid sourceId, NewSource source, CancellationToken ct)
    {
        RequireBody(source);
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Sources.AsNoTracking().AnyAsync(s => s.Id == sourceId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The source does not exist.");
                }

                await writes.UpdateSourceAsync(sourceId, source.Title, source.Notes, source.Date, ct);
                await HoldingOperations.AddAsync(db, sourceId, source.Holdings, true, writes, ct);
            },
            ct);
    }

    // Changes the source's title, notes and date when the patch gives them and empties the notes or date that Clear lists; every
    // value the patch leaves out keeps what is stored. Then it changes the holdings the patch names by ID, removes the ones it lists
    // and adds the ones it gives, all in one batch. A holding that is not this source's is refused before anything is written.
    public async Task<UpdateResult> PatchAsync(Actor actor, Guid sourceId, SourcePatch patch, CancellationToken ct)
    {
        if (patch is null)
        {
            throw new WriteRejectedException("invalid_value", "The change is required.");
        }

        HashSet<string> clear = PatchValues.Cleared(patch.Clear, ["notes", "date"]);
        IReadOnlyList<HoldingChange> changes = patch.ChangeHoldings ?? [];
        IReadOnlyList<Guid> removals = patch.RemoveHoldingIds ?? [];
        if (changes.Any(c => c is null))
        {
            throw new WriteRejectedException("invalid_value", "A holding to change needs its ID.");
        }

        HoldingOperations.Check(patch.AddHoldings);
        if (changes.Select(c => c.Id).Distinct().Count() != changes.Count
            || removals.Distinct().Count() != removals.Count
            || changes.Select(c => c.Id).Intersect(removals).Any())
        {
            throw new WriteRejectedException("invalid_value", "A holding is named once in a call.");
        }

        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Source stored = await db.Sources.AsNoTracking().SingleOrDefaultAsync(s => s.Id == sourceId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The source does not exist.");
                Dictionary<Guid, Holding> byId = await db.Holdings.AsNoTracking().Where(h => h.SourceId == sourceId).ToDictionaryAsync(h => h.Id, ct);
                if (changes.Any(c => !byId.ContainsKey(c.Id)))
                {
                    throw new WriteRejectedException("record_not_found", "A holding to change is not a holding of this source.");
                }

                if (removals.Any(id => !byId.ContainsKey(id)))
                {
                    throw new WriteRejectedException("record_not_found", "A holding to remove is not a holding of this source.");
                }

                if (patch.Title is not null || patch.Notes is not null || patch.Date is not null || clear.Count > 0)
                {
                    await writes.UpdateSourceAsync(
                        sourceId,
                        patch.Title ?? stored.Title,
                        PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear),
                        PatchValues.Overlay("date", patch.Date, stored.Date, clear),
                        ct);
                }

                foreach (HoldingChange change in changes)
                {
                    HashSet<string> clearHolding = PatchValues.Cleared(change.Clear, ["note", "url"]);
                    Holding current = byId[change.Id];
                    await writes.UpdateHoldingAsync(
                        change.Id,
                        PatchValues.Overlay("note", change.Note, current.Note, clearHolding),
                        PatchValues.Overlay("url", change.Url, current.Url, clearHolding),
                        ct);
                }

                foreach (Guid holdingId in removals)
                {
                    await HoldingOperations.RemoveAsync(db, holdingId, writes, ct);
                }

                foreach (NewHolding holding in patch.AddHoldings ?? [])
                {
                    await AddHoldingAsync(actor, sourceId, holding, ct);
                }
            },
            ct);
        return new UpdateResult(batchId, sourceId);
    }

    // Deletes a source together with its holdings in one batch. A source that still has a live citation or a live file is refused
    // before anything is written.
    public async Task<DeleteResult> DeleteAsync(Actor actor, Guid sourceId, CancellationToken ct) =>
        new(await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Sources.AnyAsync(s => s.Id == sourceId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The source does not exist.");
                }

                if (await writes.SourceHasCitationsOrFilesAsync(sourceId, ct))
                {
                    throw new WriteRejectedException("record_in_use", "The source still has citations or files. Delete them first.");
                }

                List<Guid> holdings = await db.Holdings.Where(h => h.SourceId == sourceId).OrderBy(h => h.CreatedAt).ThenBy(h => h.Id).Select(h => h.Id).ToListAsync(ct);
                foreach (Guid holdingId in holdings)
                {
                    await writes.DeleteAsync(RecordTypes.Holding, holdingId, ct);
                }

                await writes.DeleteAsync(RecordTypes.Source, sourceId, ct);
            },
            ct));

    // Adds a holding to the source and returns its ID. A repository that does not exist is made; one the source already lists is refused.
    public async Task<Guid> AddHoldingAsync(Actor actor, Guid sourceId, NewHolding holding, CancellationToken ct)
    {
        HoldingOperations.Check(holding is null ? null : [holding]);
        if (holding is null)
        {
            throw new WriteRejectedException("invalid_value", "Give the holding.");
        }

        (_, Guid holdingId) = await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Sources.AsNoTracking().AnyAsync(s => s.Id == sourceId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The source does not exist.");
                }

                Guid repositoryId = await EvidenceService.FindRepositoryIdAsync(db, holding.RepositoryName, ct)
                    ?? await writes.CreateRepositoryAsync(holding.RepositoryName, null, null, ct);
                return await writes.CreateHoldingAsync(sourceId, repositoryId, holding.Note, holding.Url, ct);
            },
            ct);
        return holdingId;
    }

    // Saves a holding's note and link. Its repository stays: a copy at another repository is another holding.
    public async Task UpdateHoldingAsync(Actor actor, Guid holdingId, HoldingDetails details, CancellationToken ct)
    {
        if (details is null)
        {
            throw new WriteRejectedException("invalid_value", "Give the holding.");
        }

        await writer.RunAsync(actor, ct => writes.UpdateHoldingAsync(holdingId, details.Note, details.Url, ct), ct);
    }

    // Removes a holding, leaving the source's files, which only lose it from their lists.
    public async Task RemoveHoldingAsync(Actor actor, Guid holdingId, CancellationToken ct)
    {
        await writer.RunAsync(actor, ct => HoldingOperations.RemoveAsync(db, holdingId, writes, ct), ct);
    }

    private static void RequireBody(NewSource? source)
    {
        if (source is null)
        {
            throw new WriteRejectedException("invalid_value", "Give the source.");
        }
    }
}