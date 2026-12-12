using Kapwa.Core.Evidence;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// A repository as a copy or a holding names it: by its stored ID, or by the name of one that does not exist yet.
internal readonly record struct RepositoryKey(Guid? Id, string? Name);

// The steps that give a source its holdings, each given by the name of its repository.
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

    // Adds the steps that give the source these holdings, and says whether it added any. When a map is given, it gets each
    // holding's stored ID or key under its repository's ID, or under its name when the repository is made in the write.
    internal static async Task<bool> AddAsync(
        KapwaDbContext db, PlanId source, IReadOnlyList<NewHolding>? holdings, bool removeMissing, WritePlan plan, TreeWrites writes, CancellationToken ct,
        Dictionary<RepositoryKey, PlanId>? holdingsByRepository = null)
    {
        Check(holdings);
        if (holdings is null)
        {
            return false;
        }

        bool added = false;
        void Add(Func<CancellationToken, Task> step)
        {
            plan.Add(step);
            added = true;
        }

        var stored = source.Id is { } sourceId
            ? await db.Holdings.AsNoTracking().Where(h => h.SourceId == sourceId).OrderBy(h => h.CreatedAt).ThenBy(h => h.Id)
                .Select(h => new { h.Id, h.RepositoryId, h.Note, h.Url }).ToListAsync(ct)
            : [];
        HashSet<Guid> named = [];
        for (int index = 0; index < holdings.Count; index++)
        {
            NewHolding holding = holdings[index];
            PlanId repository;
            RepositoryKey key;
            if (await EvidenceService.FindRepositoryIdAsync(db, holding.RepositoryName, ct) is { } existingId)
            {
                repository = new PlanId(existingId, null);
                key = new RepositoryKey(existingId, null);
                named.Add(existingId);
            }
            else
            {
                string repositoryRef = $"repository{index}";
                Add(async ct => plan.Ids[repositoryRef] = await writes.CreateRepositoryAsync(holding.RepositoryName, null, null, ct));
                repository = new PlanId(null, repositoryRef);
                key = new RepositoryKey(null, holding.RepositoryName);
            }

            var current = repository.Id is { } repositoryId ? stored.FirstOrDefault(h => h.RepositoryId == repositoryId) : null;
            if (current is null)
            {
                string holdingRef = $"holding{index}";
                Add(async ct => plan.Ids[holdingRef] = await writes.CreateHoldingAsync(
                    source.Resolve(plan), repository.Resolve(plan), holding.Note, holding.Url, ct));
                if (holdingsByRepository is not null)
                {
                    holdingsByRepository[key] = new PlanId(null, holdingRef);
                }
            }
            else
            {
                if (holdingsByRepository is not null)
                {
                    holdingsByRepository[key] = new PlanId(current.Id, null);
                }

                if (current.Note != holding.Note || current.Url != holding.Url)
                {
                    Guid holdingId = current.Id;
                    Add(ct => writes.UpdateHoldingAsync(holdingId, holding.Note, holding.Url, ct));
                }
            }
        }

        if (removeMissing)
        {
            foreach (var holding in stored.Where(h => !named.Contains(h.RepositoryId)))
            {
                List<Guid> files = await db.Media.AsNoTracking().Where(m => m.HoldingId == holding.Id).OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).Select(m => m.Id).ToListAsync(ct);
                foreach (Guid fileId in files)
                {
                    Add(ct => writes.DeleteAsync(RecordTypes.Media, fileId, ct));
                }

                Guid holdingToRemove = holding.Id;
                Add(ct => writes.DeleteAsync(RecordTypes.Holding, holdingToRemove, ct));
            }
        }

        return added;
    }
}
