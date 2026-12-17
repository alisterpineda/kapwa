using Kapwa.Core.Evidence;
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