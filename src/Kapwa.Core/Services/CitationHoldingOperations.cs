using Kapwa.Core.Evidence;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The operations that give a citation its copies, each given by the repository it was read at.
internal static class CitationHoldingOperations
{
    // A copy's link as two links are compared: two copies are at one link when their trimmed links are equal.
    internal static string LinkKey(string url) => url.Trim();

    // The copies at one of the links, each given as LinkKey gives it.
    internal static IQueryable<CitationHolding> AtLinks(IQueryable<CitationHolding> holdings, IReadOnlyCollection<string> links) =>
        holdings.Where(h => h.Url != null && links.Contains(h.Url.Trim()));

    // The links of the copies, each once and as LinkKey gives it; a copy with no link or a blank one has none.
    internal static List<string> LinksOf(IReadOnlyList<NewCitationRepository>? copies) =>
        [.. (copies ?? []).Where(c => c.Url is not null).Select(c => LinkKey(c.Url!)).Where(link => link.Length > 0).Distinct()];

    // Refuses links that live citations already have a copy at, unless the caller lists every one of those citations as of another record.
    // A link names a page, and a register page often holds several records, so a shared link may be a record loaded again or its neighbour,
    // and only the caller can tell. The refusal lists each citation with what tells records of one page apart. An ID that is not at a link
    // changes nothing, so a citation deleted since the caller looked does not refuse the call.
    internal static async Task RefuseSharedLinksAsync(
        KapwaDbContext db, IReadOnlyCollection<string> links, IReadOnlyList<Guid>? otherCitationIds, CancellationToken ct)
    {
        if (links.Count == 0)
        {
            return;
        }

        List<Guid> holders = await AtLinks(db.CitationHoldings.AsNoTracking(), links)
            .Join(db.Citations, h => h.CitationId, c => c.Id, (h, c) => c.Id)
            .Distinct()
            .OrderBy(id => id)
            .ToListAsync(ct);
        if (holders.All(id => otherCitationIds?.Contains(id) == true))
        {
            return;
        }

        var citations = await db.Citations.AsNoTracking()
            .Where(c => holders.Contains(c.Id))
            .Join(db.Sources, c => c.SourceId, s => s.Id, (c, s) => new { c.Id, c.SourceId, s.Title, c.Locator })
            .OrderBy(c => c.Id)
            .ToListAsync(ct);
        ILookup<Guid, string> names = (await db.CitationNames.AsNoTracking()
                .Where(n => holders.Contains(n.CitationId) && n.NameAsWritten != null)
                .OrderBy(n => n.Position)
                .Select(n => new { n.CitationId, n.NameAsWritten })
                .ToListAsync(ct))
            .ToLookup(n => n.CitationId, n => n.NameAsWritten!);
        throw new WriteRejectedException(
            "citation_exists",
            "Citations with a copy at this link are already loaded. If one of them is of this record, correct it with update_citation instead. "
                + "If all of them are of other records on the same page, send the call again with otherCitationIdsAtLink listing every citationId below.",
            new CitationsAtLink([.. citations.Select(c => new CitationAtLink(c.Id, c.SourceId, new UntrustedCitationAtLink(c.Title, c.Locator, [.. names[c.Id]])))]));
    }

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
    // repository makes a new one. A copy is only updated when the row names it by Id: a row with no Id always creates a copy, so an
    // omitted live copy at that repository is never overwritten.
    internal static async Task AddAsync(
        KapwaDbContext db,
        Guid sourceId,
        Guid citationId,
        Guid? storedCitationId,
        IReadOnlyList<NewCitationRepository>? copies,
        IReadOnlyDictionary<RepositoryKey, Guid> holdingsByRepository,
        TreeWrites writes,
        CancellationToken ct,
        IReadOnlySet<Guid>? removedCopies = null)
    {
        Check(copies, allowId: true);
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
                Guid copyRepositoryId = repositoryId ?? await writes.CreateRepositoryAsync(copy.RepositoryName!, null, null, ct);
                RepositoryKey madeKey = new(copyRepositoryId, null);
                seen.Add(madeKey);
                holdingId = await writes.HoldingAtAsync(sourceId, copyRepositoryId, ct);
                holdings[key] = holdingId;
                holdings[madeKey] = holdingId;
            }

            if (copy.Id is not null && storedCopies.TryGetValue(holdingId, out Model.CitationHolding? storedCopy))
            {
                if (storedCopy.Locator == copy.Locator && storedCopy.Url == copy.Url)
                {
                    continue;
                }

                await writes.UpdateCitationHoldingAsync(storedCopy.Id, copy.Locator, copy.Url, ct);
            }
            else
            {
                await writes.CreateCitationHoldingAsync(citationId, holdingId, copy.Locator, copy.Url, ct);
            }
        }
    }

    // Updates a stored citation's copies from the browser's list and explicit removals, writing as it goes, and moves the citation to
    // sourceId when that is not its source; holdingsByRepository holds the holdings of a source the write has just made. Each ID in
    // removeCopyIds must be a live copy of the citation and is deleted, its live images staying on the citation naming no copy; a live copy
    // left out of listed stays as it is. The removals come before the move, so a removed copy adds no holding to the new source, and the
    // listed copies are written after it, so a new copy lands on the new source.
    // A listed ID must be a live copy of the citation not in removeCopyIds, at the repository it already has; the rest is AddAsync's:
    // a copy whose text or link differs is updated and a row with no ID is made. Does nothing when listed is null, removeCopyIds is null or
    // empty and the citation is already under sourceId.
    internal static async Task UpdateAsync(
        KapwaDbContext db,
        Model.Citation citation,
        Guid sourceId,
        IReadOnlyList<NewCitationRepository>? listed,
        IReadOnlyList<Guid>? removeCopyIds,
        IReadOnlyDictionary<RepositoryKey, Guid> holdingsByRepository,
        TreeWrites writes,
        CancellationToken ct)
    {
        if (listed is null && (removeCopyIds is null || removeCopyIds.Count == 0) && sourceId == citation.SourceId)
        {
            return;
        }

        HashSet<Guid> removed = await CheckUpdateAsync(db, citation, listed, removeCopyIds, ct);
        foreach (Guid copyId in removed)
        {
            await writes.DeleteAsync(RecordTypes.CitationHolding, copyId, ct);
        }

        if (sourceId != citation.SourceId)
        {
            await writes.MoveCitationAsync(citation.Id, sourceId, ct);
        }

        if (listed is not null)
        {
            await AddAsync(db, sourceId, citation.Id, citation.Id, listed, holdingsByRepository, writes, ct, removed);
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
