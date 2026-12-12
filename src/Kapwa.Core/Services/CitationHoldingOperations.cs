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

    // Adds the steps that give the citation these copies: one made for a repository the citation lacks, and an update for one
    // whose text or link differs. None is removed. A repository the source does not hold gets a holding with no note and no link, and
    // a repository that does not exist is made. holdingsByRepository holds the holdings the write already makes or updates for the source;
    // the source's stored holdings are read here. A stored copy named in removedCopies counts as gone, so a row at its repository makes a new one.
    // A bundle load passes its edits: a copy edited in the browser is left alone and listed, and when the source was edited in the
    // browser no holding is added, so the copy that needs one is left out and the source is listed. A browser save passes none, and only updates
    // a copy when the row names it by Id: a row with no Id always creates a copy, so an omitted live copy at that repository is never overwritten.
    internal static async Task AddAsync(
        KapwaDbContext db,
        PlanId source,
        PlanId citation,
        Guid? storedCitationId,
        IReadOnlyList<NewCitationRepository>? copies,
        IReadOnlyDictionary<RepositoryKey, PlanId> holdingsByRepository,
        HandEdits? bundleEdits,
        WritePlan plan,
        TreeWrites writes,
        CancellationToken ct,
        IReadOnlySet<Guid>? removedCopies = null)
    {
        Check(copies, allowId: bundleEdits is null);
        if (copies is null || copies.Count == 0)
        {
            return;
        }

        Dictionary<RepositoryKey, PlanId> holdings = [];
        if (source.Id is { } sourceId)
        {
            foreach (var stored in await db.Holdings.AsNoTracking().Where(h => h.SourceId == sourceId).Select(h => new { h.Id, h.RepositoryId }).ToListAsync(ct))
            {
                holdings[new RepositoryKey(stored.RepositoryId, null)] = new PlanId(stored.Id, null);
            }
        }

        foreach ((RepositoryKey key, PlanId given) in holdingsByRepository)
        {
            holdings[key] = given;
        }

        Dictionary<Guid, Model.CitationHolding> storedCopies = storedCitationId is { } citationId
            ? (await db.CitationHoldings.AsNoTracking().Where(c => c.CitationId == citationId).ToListAsync(ct))
                .Where(c => removedCopies?.Contains(c.Id) != true).ToDictionary(c => c.HoldingId)
            : [];

        HashSet<RepositoryKey> seen = [];
        for (int index = 0; index < copies.Count; index++)
        {
            NewCitationRepository copy = copies[index];
            Guid? repositoryId = await RepositoryIdAsync(db, copy, ct);
            RepositoryKey key = repositoryId is { } id ? new RepositoryKey(id, null) : new RepositoryKey(null, copy.RepositoryName);
            if (!seen.Add(key))
            {
                throw new WriteRejectedException("invalid_value", "A citation lists a repository once.");
            }

            if (!holdings.TryGetValue(key, out PlanId holding))
            {
                if (bundleEdits is not null && source.Id is { } heldSource)
                {
                    await bundleEdits.LoadAsync(RecordTypes.Source, [heldSource], ct);
                    if (bundleEdits.Edited(RecordTypes.Source, heldSource))
                    {
                        bundleEdits.Skip(new SkippedRow(RecordTypes.Source, heldSource, HandEdits.EditedByHand));
                        continue;
                    }
                }

                PlanId repository;
                if (repositoryId is { } existingId)
                {
                    repository = new PlanId(existingId, null);
                }
                else
                {
                    string repositoryRef = $"copyRepository{index}";
                    string repositoryName = copy.RepositoryName!;
                    plan.Add(async ct => plan.Ids[repositoryRef] = await writes.CreateRepositoryAsync(repositoryName, null, null, ct));
                    repository = new PlanId(null, repositoryRef);
                }

                string holdingRef = $"copyHolding{index}";
                plan.Add(async ct => plan.Ids[holdingRef] = await writes.CreateHoldingAsync(source.Resolve(plan), repository.Resolve(plan), null, null, ct));
                holding = new PlanId(null, holdingRef);
                holdings[key] = holding;
            }

            if ((bundleEdits is not null || copy.Id is not null) && holding.Id is { } holdingId && storedCopies.TryGetValue(holdingId, out Model.CitationHolding? storedCopy))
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

                Guid storedCopyId = storedCopy.Id;
                plan.Add(ct => writes.UpdateCitationHoldingAsync(storedCopyId, copy.Locator, copy.Url, ct));
            }
            else
            {
                PlanId copyHolding = holding;
                plan.Add(ct => writes.CreateCitationHoldingAsync(citation.Resolve(plan), copyHolding.Resolve(plan), copy.Locator, copy.Url, ct));
            }
        }
    }
    // Updates a stored citation's copies from the browser's list and explicit removals. Each ID in removeCopyIds must be a live copy of the
    // citation and goes with its live images, each image before its copy; a live copy left out of listed stays as it is. A listed ID must be a
    // live copy of the citation not in removeCopyIds, at the repository it already has; the rest is AddAsync's: a copy whose text or link differs
    // is updated and a row with no ID is made. Does nothing when listed is null and removeCopyIds is null or empty.
    internal static async Task UpdateAsync(
        KapwaDbContext db,
        Model.Citation citation,
        IReadOnlyList<NewCitationRepository>? listed,
        IReadOnlyList<Guid>? removeCopyIds,
        WritePlan plan,
        TreeWrites writes,
        CancellationToken ct)
    {
        if (listed is null && (removeCopyIds is null || removeCopyIds.Count == 0))
        {
            return;
        }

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

        foreach (Guid copyId in removed)
        {
            foreach (Guid mediaId in await db.Media.AsNoTracking().Where(m => m.CitationHoldingId == copyId).Select(m => m.Id).ToListAsync(ct))
            {
                plan.Add(ct => writes.DeleteAsync(RecordTypes.Media, mediaId, ct));
            }

            plan.Add(ct => writes.DeleteAsync(RecordTypes.CitationHolding, copyId, ct));
        }

        if (listed is not null)
        {
            await AddAsync(
                db, new PlanId(citation.SourceId, null), new PlanId(citation.Id, null), citation.Id, listed, new Dictionary<RepositoryKey, PlanId>(), null, plan, writes, ct, removed);
        }
    }

    private static async Task<Guid?> RepositoryIdAsync(KapwaDbContext db, NewCitationRepository copy, CancellationToken ct) =>
        copy.RepositoryId ?? await EvidenceService.FindRepositoryIdAsync(db, copy.RepositoryName!, ct);
}
