using Kapwa.Core.Batches;
using Kapwa.Core.Evidence;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// A repository as a copy or a holding names it: by its stored ID, or by the name of one that does not exist yet.
internal readonly record struct RepositoryKey(Guid? Id, string? Name);

// The operations that give a source its holdings, each given by the name of its repository.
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
                throw new BatchRejectedException("invalid_value", "A holding needs a repository name.");
            }

            BatchExecutor.CheckRequiredText(holding.RepositoryName, TextLimits.Short, "A holding needs a repository name.");
            BatchExecutor.ValidateHolding(holding.Note, holding.Url);
            if (!names.Add(holding.RepositoryName))
            {
                throw new BatchRejectedException("invalid_value", "A source lists a repository once.");
            }
        }
    }

    // Adds the operations that give the source these holdings, and says whether it added any. When a map is given, it gets each
    // holding's stored ID or ref under its repository's ID, or under its name when the repository is made in the batch.
    internal static async Task<bool> AddAsync(
        KapwaDbContext db, RecordRef source, IReadOnlyList<NewHolding>? holdings, bool removeMissing, List<BatchOperation> operations, CancellationToken ct,
        Dictionary<RepositoryKey, RecordRef>? holdingsByRepository = null)
    {
        Check(holdings);
        if (holdings is null)
        {
            return false;
        }

        int before = operations.Count;
        var stored = source.Id is { } sourceId
            ? await db.Holdings.AsNoTracking().Where(h => h.SourceId == sourceId).OrderBy(h => h.CreatedAt).ThenBy(h => h.Id)
                .Select(h => new { h.Id, h.RepositoryId, h.Note, h.Url }).ToListAsync(ct)
            : [];
        HashSet<Guid> named = [];
        for (int index = 0; index < holdings.Count; index++)
        {
            NewHolding holding = holdings[index];
            RecordRef repository;
            RepositoryKey key;
            if (await EvidenceService.FindRepositoryIdAsync(db, holding.RepositoryName, ct) is { } existingId)
            {
                repository = new RecordRef(existingId, null);
                key = new RepositoryKey(existingId, null);
                named.Add(existingId);
            }
            else
            {
                string repositoryRef = $"repository{index}";
                operations.Add(new CreateRepositoryOperation(repositoryRef, holding.RepositoryName));
                repository = new RecordRef(null, repositoryRef);
                key = new RepositoryKey(null, holding.RepositoryName);
            }

            var current = repository.Id is { } repositoryId ? stored.FirstOrDefault(h => h.RepositoryId == repositoryId) : null;
            if (current is null)
            {
                string holdingRef = $"holding{index}";
                operations.Add(new CreateHoldingOperation(holdingRef, source, repository, holding.Note, holding.Url));
                if (holdingsByRepository is not null)
                {
                    holdingsByRepository[key] = new RecordRef(null, holdingRef);
                }
            }
            else
            {
                if (holdingsByRepository is not null)
                {
                    holdingsByRepository[key] = new RecordRef(current.Id, null);
                }

                if (current.Note != holding.Note || current.Url != holding.Url)
                {
                    operations.Add(new UpdateHoldingOperation(null, new RecordRef(current.Id, null), holding.Note, holding.Url));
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
                    operations.Add(new DeleteRecordOperation(null, RecordTypes.Media, new RecordRef(fileId, null)));
                }

                operations.Add(new DeleteRecordOperation(null, RecordTypes.Holding, new RecordRef(holding.Id, null)));
            }
        }

        return operations.Count > before;
    }
}