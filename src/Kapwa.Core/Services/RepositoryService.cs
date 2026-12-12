using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class RepositoryService(TreeWriter writer, TreeWrites writes, KapwaDbContext db, IReadProjection projection)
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
        WritePlan plan = new();
        plan.Add(async ct => plan.Ids[RepositoryRef] = await writes.CreateRepositoryAsync(name, notes, url, ct));
        await writer.RunAsync(actor, plan.RunAsync, ct);
        return plan.Ids[RepositoryRef];
    }

    public async Task UpdateAsync(Actor actor, Guid repositoryId, string name, string? notes, string? url, CancellationToken ct)
    {
        WritePlan plan = new();
        plan.Add(ct => writes.UpdateRepositoryAsync(repositoryId, name, notes, url, ct));
        await writer.RunAsync(actor, plan.RunAsync, ct);
    }

    public async Task DeleteAsync(Actor actor, Guid repositoryId, CancellationToken ct)
    {
        WritePlan plan = new();
        plan.Add(ct => writes.DeleteAsync(RecordTypes.Repository, repositoryId, ct));
        await writer.RunAsync(actor, plan.RunAsync, ct);
    }
}