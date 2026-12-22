using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class RepositoryService(TreeWriter writer, TreeWrites writes, KapwaDbContext db, IReadProjection projection, ReadAudience audience)
{
    public async Task<RepositoryPageView?> GetAsync(Actor actor, Guid repositoryId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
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

        return projection.Project(rules, new RepositoryPageView(repository.Id, repository.Version, new UntrustedRepositoryText(repository.Name, repository.Notes, repository.Url), sources));
    }

    public async Task<Guid> CreateAsync(Actor actor, string name, string? notes, string? url, CancellationToken ct)
    {
        (_, Guid repositoryId) = await writer.RunAsync(actor, ct => writes.CreateRepositoryAsync(name, notes, url, ct), ct);
        return repositoryId;
    }

    public async Task UpdateAsync(Actor actor, Guid repositoryId, string name, string? notes, string? url, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => writes.UpdateRepositoryAsync(repositoryId, name, notes, url, ct), ct);

    public async Task DeleteAsync(Actor actor, Guid repositoryId, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => writes.DeleteAsync(RecordTypes.Repository, repositoryId, ct), ct);
}