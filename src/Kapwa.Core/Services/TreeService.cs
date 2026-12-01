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

    public async Task<IReadOnlyList<TreeView>> ListAsync(Actor actor, CancellationToken ct)
    {
        Guid? previousTreeId = db.CurrentTreeId;
        Guid? previousOwnerId = db.CurrentOwnerId;
        db.CurrentTreeId = null;
        db.CurrentOwnerId = actor.UserId;
        try
        {
            List<TreeView> views = await db.Trees
                .AsNoTracking()
                .OrderBy(t => t.Name)
                .ThenBy(t => t.Id)
                .Select(t => new TreeView(t.Id, t.Name, t.Version))
                .ToListAsync(ct);
            return [.. views.Select(v => projection.Project(actor, v))];
        }
        finally
        {
            db.CurrentTreeId = previousTreeId;
            db.CurrentOwnerId = previousOwnerId;
        }
    }

    public async Task RequireAsync(Actor actor, Guid treeId, CancellationToken ct)
    {
        if (await GetAsync(actor, treeId, ct) is null)
        {
            throw new BatchRejectedException("tree_not_found", "The tree does not exist.");
        }
    }

    public Task<BatchResult> CreateAsync(Actor actor, string name, string? idempotencyKey, CancellationToken ct) =>
        executor.ExecuteAsync(actor, new BatchRequest(null, [new CreateTreeOperation(null, name)], idempotencyKey), ct);
}