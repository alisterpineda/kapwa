using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// A person's associations drawn from the roles on citation names, in both directions: a line for each name with a role that is
// linked to the person, and a line for each role among the names of a citation whose event is about the person.
internal static class CitationRoleAssociations
{
    public static async Task<IReadOnlyList<AssociationView>> ReadAsync(KapwaDbContext db, AudienceRules rules, Guid personId, CancellationToken ct)
    {
        List<CitationName> heldNames = await db.CitationNames.AsNoTracking()
            .Where(n => n.PersonId == personId && n.Role != null)
            .ToListAsync(ct);

        // The citations that cite a fact the person is a participant of, other than as a parent, may be about them.
        Guid[] ownFactIds = await db.FactParticipants.AsNoTracking()
            .Where(p => p.PersonId == personId && p.Role != Vocabulary.Parent)
            .Select(p => p.FactId)
            .ToArrayAsync(ct);
        Guid[] aboutCandidates = await db.CitationLinks.AsNoTracking()
            .Where(l => l.FactId != null && ownFactIds.Contains(l.FactId.Value))
            .Select(l => l.CitationId)
            .Distinct()
            .ToArrayAsync(ct);
        Guid[] citationIds = [.. heldNames.Select(n => n.CitationId).Concat(aboutCandidates).Distinct()];
        if (citationIds.Length == 0)
        {
            return [];
        }

        List<CitationName> roleNames = await db.CitationNames.AsNoTracking()
            .Where(n => citationIds.Contains(n.CitationId) && n.Role != null)
            .OrderBy(n => n.Position)
            .ThenBy(n => n.Id)
            .ToListAsync(ct);
        Dictionary<Guid, (Citation Citation, Source Source)> cited = await ReadQueries.CitationsWithSourcesAsync(db, citationIds, ct);
        Dictionary<Guid, RecordEventPeople> events = await ReadQueries.RecordEventPeopleAsync(db, citationIds, ct);

        // A person on a line is shown unless the audience may not see them; one whose facts are protected is not named as the event's.
        bool ShownAsAbout(Guid id) => id != personId && !rules.IsHidden(id) && !rules.FactsProtected(id);

        // A masked citation's date is left out here, before the lines are ordered, so a line's place does not give it away.
        DateView? DateOf(Citation citation, Source source) => rules.CitationMasked(citation.Id) ? null : ReadQueries.RecordDate(citation, source);

        Guid[] aboutIds = [.. events.Values.SelectMany(e => e.PersonIds).Distinct().Where(ShownAsAbout)];
        Guid[] namedIds = [.. roleNames.Where(n => n.PersonId is not null).Select(n => n.PersonId!.Value).Where(id => !rules.IsHidden(id))];
        Guid[] relatedIds = [.. aboutIds.Concat(namedIds).Append(personId).Distinct()];
        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, relatedIds, ct);
        Dictionary<Guid, string> sexes = await ReadQueries.SexesAsync(db, relatedIds, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(db, relatedIds, ct);

        RelatedPersonView Related(Guid id) => ReadQueries.ViewRelated(id, firstNames, sexes, lives);

        List<(AssociationView Line, Sort Key)> lines = [];
        foreach (CitationName name in heldNames)
        {
            if (!cited.TryGetValue(name.CitationId, out (Citation Citation, Source Source) found))
            {
                continue;
            }

            events.TryGetValue(name.CitationId, out RecordEventPeople? @event);
            List<RelatedPersonView> about = [.. (@event?.PersonIds ?? []).Where(ShownAsAbout).Select(Related)];
            // An event whose people are all out of sight is not named, and nor is its date: the line reads by its source.
            bool eventShown = @event is not null && about.Count > 0;
            DateView? date = @event is null || eventShown ? DateOf(found.Citation, found.Source) : null;
            lines.Add((
                new AssociationView(
                    Vocabulary.CitationRoleAssociation, name.Role!, Vocabulary.HeldSide, name.CitationId, name.Id, null,
                    eventShown ? @event!.Type : null, about, [], null, [], date, new UntrustedAssociationText(found.Source.Title, null)),
                new Sort(date, found.Source.Title, name.CitationId, 0, RoleIndex(name.Role!), name.Position)));
        }

        foreach (Guid citationId in aboutCandidates)
        {
            if (!cited.TryGetValue(citationId, out (Citation Citation, Source Source) found)
                || !events.TryGetValue(citationId, out RecordEventPeople? @event)
                || !@event.PersonIds.Contains(personId))
            {
                continue;
            }

            List<RelatedPersonView> about = [.. @event.PersonIds.Where(id => id == personId || ShownAsAbout(id)).Select(Related)];
            // On a page whose own facts the audience may not see, the event and its date would give them away.
            bool eventShown = !rules.FactsProtected(personId);
            DateView? date = eventShown ? DateOf(found.Citation, found.Source) : null;
            foreach (IGrouping<string, CitationName> group in roleNames
                .Where(n => n.CitationId == citationId && n.PersonId != personId && (n.PersonId is not { } named || !rules.IsHidden(named)))
                .GroupBy(n => n.Role!))
            {
                List<AssociationNameView> names = [.. group.Select(n => new AssociationNameView(
                    n.Id,
                    n.PersonId is { } linked ? Related(linked) : null,
                    new UntrustedName(n.NameAsWritten)))];
                lines.Add((
                    new AssociationView(
                        Vocabulary.CitationRoleAssociation, group.Key, Vocabulary.AboutSide, citationId, null, null,
                        eventShown ? @event.Type : null, about, names, null, [], date, new UntrustedAssociationText(found.Source.Title, null)),
                    new Sort(date, found.Source.Title, citationId, 1, RoleIndex(group.Key), group.First().Position)));
            }
        }

        return [.. lines
            .OrderBy(l => l.Key.Date is null)
            .ThenBy(l => l.Key.Date?.SortDate)
            .ThenBy(l => l.Key.SourceTitle, StringComparer.Ordinal)
            .ThenBy(l => l.Key.CitationId)
            .ThenBy(l => l.Key.Side)
            .ThenBy(l => l.Key.RoleIndex)
            .ThenBy(l => l.Key.Position)
            .Select(l => l.Line)];
    }

    private static int RoleIndex(string role)
    {
        int index = Vocabulary.CitationNameRoles.ToList().IndexOf(role);
        return index < 0 ? int.MaxValue : index;
    }

    private sealed record Sort(DateView? Date, string SourceTitle, Guid CitationId, int Side, int RoleIndex, int Position);
}
