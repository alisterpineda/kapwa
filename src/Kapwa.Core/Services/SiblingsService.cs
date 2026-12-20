using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// A person's siblings as the tree shows them beside the person: the other people it draws the same parents for.
public class SiblingsService(KapwaDbContext db, IReadProjection projection, ReadAudience audience, TreePeopleReader people, DrawnParentsReader parents)
{
    public async Task<TreeSiblingsView?> GetAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (rules.IsHidden(personId) || !await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            return null;
        }

        Dictionary<Guid, DrawnParents> drawn = await parents.ReadAsync([personId], rules, ct);
        drawn.TryAdd(personId, DrawnParents.None);
        Dictionary<Guid, List<Guid>> siblings = (await parents.SiblingsAsync(drawn, rules, ct)).Siblings;
        Dictionary<Guid, TreePersonView> summaries = await people.ReadAsync([personId, .. siblings[personId]], ct);
        List<TreePersonView> children = [.. ReadQueries.OrderByBirth(summaries.Values, p => p.Life, p => p.Untrusted.NameAsWritten, p => p.PersonId)];
        return projection.Project(rules, new TreeSiblingsView(personId, children));
    }
}
