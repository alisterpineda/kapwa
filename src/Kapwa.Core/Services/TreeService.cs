using Kapwa.Core.Batches;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class TreeService(KapwaDbContext db, BatchExecutor executor, IReadProjection projection)
{
    public async Task<TreeView?> GetAsync(Actor actor, Guid treeId, CancellationToken ct)
    {
        db.CurrentTreeId = treeId;
        TreeView? view = await db.Trees
            .AsNoTracking()
            .Where(t => t.OwnerUserId == actor.UserId)
            .Select(t => new TreeView(t.Id, t.Name, t.Version))
            .FirstOrDefaultAsync(ct);
        return view is null ? null : projection.Project(actor, view);
    }

    public Task<BatchResult> CreateAsync(Actor actor, string name, string? idempotencyKey, CancellationToken ct) =>
        executor.ExecuteAsync(actor, new BatchRequest(null, [new CreateTreeOperation(null, name)], idempotencyKey), ct);
}