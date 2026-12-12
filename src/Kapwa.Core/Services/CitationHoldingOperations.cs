using Kapwa.Core.Evidence;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The operations that give a citation its copies, each given by the repository it was read at.
internal static class CitationHoldingOperations
{
    // Checks the shape of the copies a citation is given: a repository by name or by ID, once, and texts within their limits.
    internal static void Check(IReadOnlyList<NewCitationRepository>? copies, bool allowId)
    {
        if (copies is null)
        {
            return;
        }

        foreach (NewCitationRepository? copy in copies)
        {
            if (copy is null)
            {
                throw new WriteRejectedException("invalid_value", "A repository of a citation must not be null.");
            }

            if ((copy.RepositoryName is null) == (copy.RepositoryId is null))
            {
                throw new WriteRejectedException("invalid_value", "A repository of a citation gives exactly one of repositoryName and repositoryId.");
            }

            if (copy.RepositoryName is not null)
            {
                TreeWrites.CheckRequiredText(copy.RepositoryName, TextLimits.Short, "A repository of a citation needs a name.");
            }

            if (copy.Id is not null && !allowId)
            {
                throw new WriteRejectedException("invalid_value", "A repository of a citation in a bundle takes no id.");
            }

            TreeWrites.ValidateCitationHolding(copy.Locator, copy.Url);
        }
    }

    // Gives the citation these copies, writing as it goes: a copy is made for a repository the citation lacks, and updated when its
    // text or link differs. None is removed. A repository the source does not hold gets a holding with no note and no link, and a
    // repository that does not exist is made. holdingsByRepository holds the holdings the write already made or updated for the source,
    // by repository ID; the source's stored holdings are read here. A stored copy named in removedCopies counts as gone, so a row at its
    // repository makes a new one. A bundle load passes its edits: a copy edited in the browser is left alone and listed, and when the
    // source was edited in the browser no holding is added, so the copy that needs one is left out and the source is listed. A browser
    // save passes none, and only updates a copy when the row names it by Id: a row with no Id always creates a copy, so an omitted
    // live copy at that repository is never overwritten.
    internal static async Task AddAsync(
        KapwaDbContext db,
        Guid sourceId,
        Guid citationId,
        Guid? storedCitationId,
        IReadOnlyList<NewCitationRepository>? copies,
        IReadOnlyDictionary<RepositoryKey, Guid> holdingsByRepository,
        HandEdits? bundleEdits,
        TreeWrites writes,
        CancellationToken ct,
        IReadOnlySet<Guid>? removedCopies = null)
    {
        Check(copies, allowId: bundleEdits is null);
        if (copies is null || copies.Count == 0)
        {
            return;
        }

        Dictionary<RepositoryKey, Guid> holdings = [];
        foreach (var stored in await db.Holdings.AsNoTracking().Where(h => h.SourceId == sourceId).Select(h => new { h.Id, h.RepositoryId }).ToListAsync(ct))
        {
            holdings[new RepositoryKey(stored.RepositoryId, null)] = stored.Id;
        }

        foreach ((RepositoryKey key, Guid given) in holdingsByRepository)
        {
            holdings[key] = given;
        }

        Dictionary<Guid, Model.CitationHolding> storedCopies = storedCitationId is { } storedId
            ? (await db.CitationHoldings.AsNoTracking().Where(c => c.CitationId == storedId).ToListAsync(ct))
                .Where(c => removedCopies?.Contains(c.Id) != true).ToDictionary(c => c.HoldingId)
            : [];

        // A repository made here is found by its name from then on, so it is keyed by its new ID as well as by the name.
        HashSet<RepositoryKey> seen = [];
        foreach (NewCitationRepository copy in copies)
        {
            Guid? repositoryId = await RepositoryIdAsync(db, copy, ct);
            RepositoryKey key = repositoryId is { } id ? new RepositoryKey(id, null) : new RepositoryKey(null, copy.RepositoryName);
            if (!seen.Add(key))
            {
                throw new WriteRejectedException("invalid_value", "A citation lists a repository once.");
            }

            if (!holdings.TryGetValue(key, out Guid holdingId))
            {
                if (bundleEdits is not null)
                {
                    await bundleEdits.LoadAsync(RecordTypes.Source, [sourceId], ct);
                    if (bundleEdits.Edited(RecordTypes.Source, sourceId))
                    {
                        bundleEdits.Skip(new SkippedRow(RecordTypes.Source, sourceId, HandEdits.EditedByHand));
                        continue;
                    }
                }

                Guid copyRepositoryId = repositoryId ?? await writes.CreateRepositoryAsync(copy.RepositoryName!, null, null, ct);
                RepositoryKey madeKey = new(copyRepositoryId, null);
                seen.Add(madeKey);
                holdingId = await writes.CreateHoldingAsync(sourceId, copyRepositoryId, null, null, ct);
                holdings[key] = holdingId;
                holdings[madeKey] = holdingId;
            }

            if ((bundleEdits is not null || copy.Id is not null) && storedCopies.TryGetValue(holdingId, out Model.CitationHolding? storedCopy))
            {
                if (storedCopy.Locator == copy.Locator && storedCopy.Url == copy.Url)
                {
                    continue;
                }

                if (bundleEdits is not null)
                {
                    await bundleEdits.LoadAsync(RecordTypes.CitationHolding, [storedCopy.Id], ct);
                    if (bundleEdits.Edited(RecordTypes.CitationHolding, storedCopy.Id))
                    {
                        bundleEdits.Skip(new SkippedRow(RecordTypes.CitationHolding, storedCopy.Id, HandEdits.EditedByHand));
                        continue;
                    }
                }

                await writes.UpdateCitationHoldingAsync(storedCopy.Id, copy.Locator, copy.Url, ct);
            }
            else
            {
                await writes.CreateCitationHoldingAsync(citationId, holdingId, copy.Locator, copy.Url, ct);
            }
        }
    }

    // Updates a stored citation's copies from the browser's list and explicit removals, writing as it goes. Each ID in removeCopyIds must be
    // a live copy of the citation and goes with its live images, each image before its copy; a live copy left out of listed stays as it is.
    // A listed ID must be a live copy of the citation not in removeCopyIds, at the repository it already has; the rest is AddAsync's:
    // a copy whose text or link differs is updated and a row with no ID is made. Does nothing when listed is null and removeCopyIds is null or empty.
    internal static async Task UpdateAsync(
        KapwaDbContext db,
        Model.Citation citation,
        IReadOnlyList<NewCitationRepository>? listed,
        IReadOnlyList<Guid>? removeCopyIds,
        TreeWrites writes,
        CancellationToken ct)
    {
        if (listed is null && (removeCopyIds is null || removeCopyIds.Count == 0))
        {
            return;
        }

        HashSet<Guid> removed = await CheckUpdateAsync(db, citation, listed, removeCopyIds, ct);
        foreach (Guid copyId in removed)
        {
            foreach (Guid mediaId in await db.Media.AsNoTracking().Where(m => m.CitationHoldingId == copyId).Select(m => m.Id).ToListAsync(ct))
            {
                await writes.DeleteAsync(RecordTypes.Media, mediaId, ct);
            }

            await writes.DeleteAsync(RecordTypes.CitationHolding, copyId, ct);
        }

        if (listed is not null)
        {
            await AddAsync(db, citation.SourceId, citation.Id, citation.Id, listed, new Dictionary<RepositoryKey, Guid>(), null, writes, ct, removed);
        }
    }

    // Checks the copies a browser save removes and keeps against the citation's live copies, and answers the copies removed.
    private static async Task<HashSet<Guid>> CheckUpdateAsync(
        KapwaDbContext db, Model.Citation citation, IReadOnlyList<NewCitationRepository>? listed, IReadOnlyList<Guid>? removeCopyIds, CancellationToken ct)
    {
        Dictionary<Guid, Guid> storedRepositories = await db.CitationHoldings.AsNoTracking()
            .Where(c => c.CitationId == citation.Id)
            .Join(db.Holdings, c => c.HoldingId, h => h.Id, (c, h) => new { c.Id, h.RepositoryId })
            .ToDictionaryAsync(c => c.Id, c => c.RepositoryId, ct);

        HashSet<Guid> removed = [];
        if (removeCopyIds is { Count: > 0 })
        {
            foreach (Guid copyId in removeCopyIds)
            {
                if (!storedRepositories.ContainsKey(copyId))
                {
                    throw new WriteRejectedException("record_not_found", "A repository to remove is not a repository of this citation.");
                }

                if (!removed.Add(copyId))
                {
                    throw new WriteRejectedException("invalid_value", "A repository is listed for removal more than once.");
                }
            }
        }

        if (listed is not null)
        {
            Check(listed, allowId: true);
            foreach (NewCitationRepository row in listed)
            {
                if (row.Id is not { } copyId)
                {
                    continue;
                }

                if (!storedRepositories.TryGetValue(copyId, out Guid storedRepository))
                {
                    throw new WriteRejectedException("record_not_found", "A repository to keep is not a repository of this citation.");
                }

                if (removed.Contains(copyId))
                {
                    throw new WriteRejectedException("invalid_value", "A repository cannot be both kept in the request and listed for removal.");
                }

                if (await RepositoryIdAsync(db, row, ct) != storedRepository)
                {
                    throw new WriteRejectedException("invalid_value", "A stored repository of a citation cannot be changed; remove it and add another.");
                }
            }
        }

        return removed;
    }

    private static async Task<Guid?> RepositoryIdAsync(KapwaDbContext db, NewCitationRepository copy, CancellationToken ct) =>
        copy.RepositoryId ?? await EvidenceService.FindRepositoryIdAsync(db, copy.RepositoryName!, ct);
}
