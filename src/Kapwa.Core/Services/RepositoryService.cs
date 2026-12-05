using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class RepositoryService(BatchExecutor executor, KapwaDbContext db, IReadProjection projection)
{
    private const string RepositoryRef = "repository";

    public async Task<RepositoryPageView?> GetAsync(Actor actor, Guid repositoryId, CancellationToken ct)
    {
        Repository? repository = await db.Repositories.AsNoTracking().FirstOrDefaultAsync(r => r.Id == repositoryId, ct);
        if (repository is null)
        {
            return null;
        }

        var rows = await db.Holdings.AsNoTracking()
            .Where(h => h.RepositoryId == repositoryId)
            .Join(db.Sources.AsNoTracking(), h => h.SourceId, s => s.Id, (h, s) => new { SourceId = s.Id, HoldingId = h.Id, s.Title, h.Note, h.Url })
            .OrderBy(x => x.Title)
            .ThenBy(x => x.SourceId)
            .ToListAsync(ct);
        List<RepositorySourceView> sources = rows
            .Select(x => new RepositorySourceView(x.SourceId, x.HoldingId, new UntrustedRepositorySourceText(x.Title, x.Note, x.Url)))
            .ToList();

        return projection.Project(actor, new RepositoryPageView(repository.Id, repository.Version, new UntrustedRepositoryText(repository.Name, repository.Notes, repository.Url), sources));
    }

    public async Task<Guid> CreateAsync(Actor actor, string name, string? notes, string? url, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest([new CreateRepositoryOperation(RepositoryRef, name, notes, url)], null), ct);
        return batch.Results.First(r => r.Ref == RepositoryRef).RecordId;
    }

    public async Task UpdateAsync(Actor actor, Guid repositoryId, string name, string? notes, string? url, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, new BatchRequest([new UpdateRepositoryOperation(null, new RecordRef(repositoryId, null), name, notes, url)], null), ct);
    }

    public async Task DeleteAsync(Actor actor, Guid repositoryId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, new BatchRequest([new DeleteRecordOperation(null, BatchExecutor.RepositoryRecordType, new RecordRef(repositoryId, null))], null), ct);
    }
}
