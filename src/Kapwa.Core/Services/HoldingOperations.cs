using Kapwa.Core.Evidence;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// A repository as a copy or a holding names it: by its stored ID, or by the name of one that does not exist yet.
internal readonly record struct RepositoryKey(Guid? Id, string? Name);

// The writes that give a source its holdings, each given by the name of its repository.
internal static class HoldingOperations
{
    internal static void Check(IReadOnlyList<NewHolding>? holdings)
    {
        if (holdings is null)
        {
            return;
        }

        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (NewHolding? holding in holdings)
        {
            if (holding is null)
            {
                throw new WriteRejectedException("invalid_value", "A holding needs a repository name.");
            }

            TreeWrites.CheckRequiredText(holding.RepositoryName, TextLimits.Short, "A holding needs a repository name.");
            TreeWrites.ValidateHolding(holding.Note, holding.Url);
            if (!names.Add(holding.RepositoryName))
            {
                throw new WriteRejectedException("invalid_value", "A source lists a repository once.");
            }
        }
    }

    // Gives the source these holdings, writing as it goes, and says whether it wrote anything. A repository that does not
    // exist is made. When a map is given, it gets each holding's ID under its repository's ID, a repository made here
    // included, so a later lookup of the same name finds the same holding.
    internal static async Task<bool> AddAsync(
        KapwaDbContext db, Guid sourceId, IReadOnlyList<NewHolding>? holdings, bool removeMissing, TreeWrites writes, CancellationToken ct,
        Dictionary<RepositoryKey, Guid>? holdingsByRepository = null)
    {
        Check(holdings);
        if (holdings is null)
        {
            return false;
        }

        (List<StoredHolding> stored, List<HoldingDecision> decisions) = await DecideAsync(db, sourceId, holdings, ct);
        bool wrote = false;
        foreach (HoldingDecision decision in decisions)
        {
            NewHolding holding = decision.Holding;
            Guid repositoryId = decision.RepositoryId ?? await writes.CreateRepositoryAsync(holding.RepositoryName, null, null, ct);
            Guid holdingId;
            if (decision.Current is not { } current)
            {
                holdingId = await writes.CreateHoldingAsync(sourceId, repositoryId, holding.Note, holding.Url, ct);
                wrote = true;
            }
            else
            {
                holdingId = current.Id;
                if (decision.Changes)
                {
                    await writes.UpdateHoldingAsync(holdingId, holding.Note, holding.Url, ct);
                    wrote = true;
                }
            }

            if (holdingsByRepository is not null)
            {
                holdingsByRepository[new RepositoryKey(repositoryId, null)] = holdingId;
            }
        }

        if (removeMissing)
        {
            HashSet<Guid> named = decisions.Select(d => d.RepositoryId).OfType<Guid>().ToHashSet();
            foreach (StoredHolding holding in stored.Where(h => !named.Contains(h.RepositoryId)))
            {
                // The files stay; only their lists lose the holding.
                List<Guid> links = await db.SourceFileHoldings.AsNoTracking().Where(l => l.HoldingId == holding.Id).OrderBy(l => l.CreatedAt).ThenBy(l => l.Id).Select(l => l.Id).ToListAsync(ct);
                foreach (Guid linkId in links)
                {
                    await writes.DeleteAsync(RecordTypes.SourceFileHolding, linkId, ct);
                }

                await writes.DeleteAsync(RecordTypes.Holding, holding.Id, ct);
                wrote = true;
            }
        }

        return wrote;
    }

    // Whether giving the source these holdings would write anything, without removing any: a holding is written when its
    // repository does not exist, the source holds nothing at it, or its note or link differs. Writes nothing.
    internal static async Task<bool> WouldWriteAsync(KapwaDbContext db, Guid sourceId, IReadOnlyList<NewHolding>? holdings, CancellationToken ct)
    {
        Check(holdings);
        if (holdings is null)
        {
            return false;
        }

        (_, List<HoldingDecision> decisions) = await DecideAsync(db, sourceId, holdings, ct);
        return decisions.Any(d => d.Current is null || d.Changes);
    }

    // The source's stored holdings, and for each holding given the repository of its name, if one exists, and the stored
    // holding at that repository. A source names a repository once, so no holding given makes a repository another one finds.
    private static async Task<(List<StoredHolding> Stored, List<HoldingDecision> Decisions)> DecideAsync(
        KapwaDbContext db, Guid sourceId, IReadOnlyList<NewHolding> holdings, CancellationToken ct)
    {
        List<StoredHolding> stored = await db.Holdings.AsNoTracking().Where(h => h.SourceId == sourceId).OrderBy(h => h.CreatedAt).ThenBy(h => h.Id)
            .Select(h => new StoredHolding(h.Id, h.RepositoryId, h.Note, h.Url)).ToListAsync(ct);
        List<HoldingDecision> decisions = [];
        foreach (NewHolding holding in holdings)
        {
            Guid? repositoryId = await EvidenceService.FindRepositoryIdAsync(db, holding.RepositoryName, ct);
            StoredHolding? current = repositoryId is { } id ? stored.FirstOrDefault(h => h.RepositoryId == id) : null;
            decisions.Add(new HoldingDecision(holding, repositoryId, current));
        }

        return (stored, decisions);
    }

    private sealed record StoredHolding(Guid Id, Guid RepositoryId, string? Note, string? Url);

    // What giving one holding does: make its repository when RepositoryId is null, make the holding when Current is null,
    // and otherwise update the stored holding when its note or link differs.
    private sealed record HoldingDecision(NewHolding Holding, Guid? RepositoryId, StoredHolding? Current)
    {
        public bool Changes => Current is not null && (Current.Note != Holding.Note || Current.Url != Holding.Url);
    }
}
