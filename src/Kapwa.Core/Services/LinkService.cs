using System.Text.Json;

using Kapwa.Core.Links;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class LinkService(KapwaDbContext db, TreeWriter writer, TreeWrites writes)
{
    public async Task<LinkCitationNamesResult> LinkCitationNamesAsync(Actor actor, IReadOnlyList<NewCitationNameLink> links, CancellationToken ct)
    {
        if (links is null || links.Count == 0)
        {
            throw new WriteRejectedException("empty_batch", "A batch needs at least one operation.");
        }

        if (links.Contains(null!))
        {
            throw new WriteRejectedException("invalid_value", "A link must not be null.");
        }

        LinkCitationNamesResult Result(Guid? batchId) => new(batchId, links.Select(l => l.CitationNameId).ToList());

        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                // A link to the person the name is already linked to is skipped, whether the link stood before this call
                // or is an earlier item of it; a link to another person is refused.
                List<Guid> ids = links.Select(l => l.CitationNameId).Distinct().ToList();
                Dictionary<Guid, Guid?> standing = await db.CitationNames
                    .Where(n => ids.Contains(n.Id))
                    .ToDictionaryAsync(n => n.Id, n => n.PersonId, ct);
                Dictionary<Guid, Guid> requested = [];
                WritePlan plan = new();
                foreach (NewCitationNameLink link in links)
                {
                    if (requested.TryGetValue(link.CitationNameId, out Guid earlier))
                    {
                        if (earlier != link.PersonId)
                        {
                            throw new WriteRejectedException("already_linked", "The call links one citation name to two different persons.");
                        }
                    }
                    else if (standing.TryGetValue(link.CitationNameId, out Guid? existing) && existing is not null)
                    {
                        if (existing != link.PersonId)
                        {
                            throw new WriteRejectedException("already_linked", "The citation name is already linked to another person.");
                        }
                    }
                    else
                    {
                        requested[link.CitationNameId] = link.PersonId;
                        plan.Add(ct => writes.LinkCitationNameAsync(link.CitationNameId, link.PersonId, ct));
                    }
                }

                await plan.RunAsync(ct);
            },
            ct);

        return Result(batchId);
    }
}