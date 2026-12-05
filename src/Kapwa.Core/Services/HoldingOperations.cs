using Kapwa.Core.Batches;
using Kapwa.Core.Evidence;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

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

    // Adds the operations that give the source these holdings, and says whether it added any.
    internal static async Task<bool> AddAsync(
        KapwaDbContext db, RecordRef source, IReadOnlyList<NewHolding>? holdings, bool removeMissing, List<BatchOperation> operations, CancellationToken ct)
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
            if (await EvidenceService.FindRepositoryIdAsync(db, holding.RepositoryName, ct) is { } existingId)
            {
                repository = new RecordRef(existingId, null);
                named.Add(existingId);
            }
            else
            {
                string repositoryRef = $"repository{index}";
                operations.Add(new CreateRepositoryOperation(repositoryRef, holding.RepositoryName));
                repository = new RecordRef(null, repositoryRef);
            }

            var current = repository.Id is { } repositoryId ? stored.FirstOrDefault(h => h.RepositoryId == repositoryId) : null;
            if (current is null)
            {
                operations.Add(new CreateHoldingOperation(null, source, repository, holding.Note, holding.Url));
            }
            else if (current.Note != holding.Note || current.Url != holding.Url)
            {
                operations.Add(new UpdateHoldingOperation(null, new RecordRef(current.Id, null), holding.Note, holding.Url));
            }
        }

        if (removeMissing)
        {
            foreach (var holding in stored.Where(h => !named.Contains(h.RepositoryId)))
            {
                operations.Add(new DeleteRecordOperation(null, BatchExecutor.HoldingRecordType, new RecordRef(holding.Id, null)));
            }
        }

        return operations.Count > before;
    }
}
