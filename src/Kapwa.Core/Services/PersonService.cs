using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PersonService(KapwaDbContext db, IReadProjection projection, ReadAudience audience, TimeProvider clock)
{
    public const int MaxPeople = 10;

    // The person a merged person's ID leads to, or null when the ID is of no merged person.
    public Task<Guid?> MergedIntoAsync(Guid personId, CancellationToken ct) => ReadQueries.MergedPersonAsync(db, personId, ct);

    // Reads several people, each as GetAsync does, a merged person's ID giving the person kept; a person is read once
    // however many of the IDs lead to them.
    public async Task<PeopleView> GetManyAsync(Actor actor, IReadOnlyList<Guid> personIds, CancellationToken ct)
    {
        if (personIds is null || personIds.Count is 0 or > MaxPeople)
        {
            throw new WriteRejectedException("invalid_value", $"Give from 1 to {MaxPeople} person IDs.");
        }

        List<PersonView> people = [];
        List<Guid> notFound = [];
        HashSet<Guid> read = [];
        foreach (Guid personId in personIds.Distinct())
        {
            PersonView? person = await GetAsync(actor, personId, ct)
                ?? (await MergedIntoAsync(personId, ct) is { } keptId ? await GetAsync(actor, keptId, ct) : null);
            if (person is null)
            {
                notFound.Add(personId);
            }
            else if (read.Add(person.Id))
            {
                people.Add(person);
            }
        }

        return PeopleView.Of(people, notFound);
    }

    public async Task<PersonView?> GetAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        Person? person = await db.Persons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == personId, ct);
        if (person is null)
        {
            return null;
        }

        List<PersonName> nameRows = await db.PersonNames.AsNoTracking()
            .Where(n => n.PersonId == personId)
            .OrderBy(n => n.Order)
            .ToListAsync(ct);
        Guid[] nameIds = nameRows.Select(n => n.Id).ToArray();
        List<NamePart> nameParts = await db.NameParts.AsNoTracking()
            .Where(p => nameIds.Contains(p.PersonNameId))
            .OrderBy(p => p.Position)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);
        List<NameView> names = nameRows
            .Select(n => new NameView(
                n.Id,
                n.Order,
                n.Type,
                new UntrustedName(n.NameAsWritten),
                n.SortKey,
                nameParts.Where(p => p.PersonNameId == n.Id).Select(p => new NamePartView(p.Type, new UntrustedPartText(p.Value))).ToList()))
            .ToList();

        List<Fact> facts = await ReadQueries.FactsOf(db, [personId])
            .OrderBy(f => f.Type)
            .ThenBy(f => f.Order)
            .ThenBy(f => f.Id)
            .ToListAsync(ct);
        IReadOnlyList<FactView> factViews = await ReadQueries.FactViewsAsync(db, facts, ct);

        List<Relationship> relationships = await ReadQueries.RelationshipsOf(db, [personId])
            .OrderBy(r => r.Order)
            .ThenBy(r => r.Id)
            .ToListAsync(ct);
        Guid[] childIds = relationships.Where(r => r.FromPersonId == personId).Select(r => r.ToPersonId).Distinct().ToArray();
        List<Relationship> siblingParents = await ReadQueries.ParentRelationships(db, childIds)
            .Where(r => r.FromPersonId != personId)
            .ToListAsync(ct);
        Guid[] parentIds = relationships.Where(r => r.ToPersonId == personId && r.Status != Vocabulary.Disproven).Select(r => r.FromPersonId).Distinct().ToArray();
        List<Relationship> siblingTies = await ReadQueries.ChildRelationships(db, parentIds)
            .Where(r => r.ToPersonId != personId)
            .ToListAsync(ct);
        // The person's couples, from their own facts.
        List<CoupleGroup> coupleGroups = Couples.Of(
                personId,
                factViews
                    .Where(f => f.Participants.Any(p => p.PersonId == personId && p.Role != Vocabulary.Parent))
                    .Select(f => Couples.FactOf(personId, f.Id, f.Type, f.Untrusted.Value, f.Date, f.Order, f.Participants.Select(p => (p.PersonId, p.Role)))))
            .ToList();
        Guid[] spouseIds = coupleGroups.Select(c => c.OtherPersonId).Distinct().ToArray();
        // The person's association records, either way round.
        List<Association> associationRecords = await db.Associations.AsNoTracking()
            .Where(a => a.FromPersonId == personId || a.ToPersonId == personId)
            .OrderBy(a => a.Order)
            .ThenBy(a => a.Id)
            .ToListAsync(ct);
        // Whom the person may be, the open ones first.
        List<PossibleMatch> matchRecords = await db.PossibleMatches.AsNoTracking()
            .Where(m => m.FirstPersonId == personId || m.SecondPersonId == personId)
            .OrderBy(m => m.Status != null)
            .ThenBy(m => m.Id)
            .ToListAsync(ct);
        Guid[] otherIds = relationships.Select(r => r.FromPersonId == personId ? r.ToPersonId : r.FromPersonId)
            .Concat(siblingParents.Select(r => r.FromPersonId))
            .Concat(siblingTies.Select(r => r.ToPersonId))
            .Concat(spouseIds)
            .Concat(associationRecords.Select(a => a.FromPersonId == personId ? a.ToPersonId : a.FromPersonId))
            .Concat(matchRecords.Select(OtherOf))
            .Distinct()
            .ToArray();
        Dictionary<Guid, string?> otherNames = await ReadQueries.FirstNamesAsync(db, otherIds, ct);
        Dictionary<Guid, string> otherSexes = await ReadQueries.SexesAsync(db, otherIds, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(db, otherIds, ct);

        Guid[] relationshipIds = relationships.Select(r => r.Id).ToArray();
        Guid[] associationIds = associationRecords.Select(a => a.Id).ToArray();
        List<CitationLink> citationLinks = await db.CitationLinks.AsNoTracking()
            .Where(l => (l.RelationshipId != null && relationshipIds.Contains(l.RelationshipId.Value))
                || (l.AssociationId != null && associationIds.Contains(l.AssociationId.Value)))
            .ToListAsync(ct);
        Dictionary<Guid, (Citation Citation, Source Source)> cited = await ReadQueries.CitationsWithSourcesAsync(
            db, citationLinks.Select(l => l.CitationId).Distinct().ToArray(), ct);
        List<CitationName> citationNames = await db.CitationNames.AsNoTracking()
            .Where(n => n.PersonId == personId)
            .ToListAsync(ct);
        Dictionary<Guid, (Citation Citation, Source Source)> naming = await ReadQueries.CitationsWithSourcesAsync(
            db, citationNames.Select(n => n.CitationId).Distinct().ToArray(), ct);
        Guid[] citationIds = citationLinks.Select(l => l.CitationId).Concat(citationNames.Select(n => n.CitationId)).Distinct().ToArray();
        Dictionary<Guid, string> recordEvents = await ReadQueries.RecordEventsAsync(db, citationIds, ct);
        ILookup<Guid, CitationHoldingView> copies = await ReadQueries.CopiesAsync(db, citationIds, ct);
        CitedNames named = await ReadQueries.CitedNamesAsync(db, citationIds, ct);

        Guid OtherOf(PossibleMatch match) => match.FirstPersonId == personId ? match.SecondPersonId : match.FirstPersonId;
        RelatedPersonView RelatedPerson(Guid id) => ReadQueries.ViewRelated(id, otherNames, otherSexes, lives);

        List<RelationshipView> relationshipViews = relationships
            .Select(r =>
            {
                bool isParent = r.FromPersonId == personId;
                Guid otherId = isParent ? r.ToPersonId : r.FromPersonId;
                List<CitationLink> relationshipLinks = [.. citationLinks.Where(l => l.RelationshipId == r.Id)];
                return new RelationshipView(
                    r.Id,
                    r.RelationshipType,
                    r.Status,
                    isParent ? Vocabulary.Parent : Vocabulary.Child,
                    RelatedPerson(otherId),
                    isParent
                        ? siblingParents.Where(s => s.ToPersonId == r.ToPersonId).Select(s => s.FromPersonId).Distinct().Select(RelatedPerson).ToList()
                        : [],
                    r.Order,
                    // Any link counts, so one cited only by a citation the reader may not see is not called unsourced.
                    relationshipLinks.Count == 0,
                    ReadQueries.ViewCitationLinks(relationshipLinks, cited, recordEvents, copies, named),
                    new UntrustedRelationshipText(r.Notes));
            })
            .ToList();

        List<SiblingView> siblings = siblingTies
            .GroupBy(r => r.ToPersonId)
            .Select(g => new SiblingView(
                RelatedPerson(g.Key),
                g.Select(r => new SiblingTieView(RelatedPerson(r.FromPersonId), r.RelationshipType, r.Status)).ToList()))
            .ToList();
        siblings = [.. ReadQueries.OrderByBirth(siblings, s => s.Person.Life, s => s.Person.Untrusted.NameAsWritten, s => s.Person.PersonId)];

        // Each relative once, by the first relation that fits: child, then parent, then spouse or partner by their first couple.
        List<(Guid Id, string Relation)> relatives = [];
        foreach (Guid id in relationships.Where(r => r.FromPersonId == personId && r.Status != Vocabulary.Disproven).Select(r => r.ToPersonId))
        {
            relatives.Add((id, Vocabulary.Child));
        }

        foreach (Guid id in parentIds)
        {
            relatives.Add((id, Vocabulary.Parent));
        }

        foreach (CoupleGroup couple in coupleGroups)
        {
            relatives.Add((couple.OtherPersonId, couple.Relation));
        }

        List<FamilyEventView> familyEvents = relatives
            .GroupBy(r => r.Id)
            .Select(g => g.First())
            .Where(r => r.Id != personId)
            .Select(r =>
            {
                if (!lives.TryGetValue(r.Id, out (Fact? Birth, Fact? Death) found))
                {
                    return null;
                }

                Fact? fact = r.Relation == Vocabulary.Child ? found.Birth : found.Death;
                return fact is not null && ReadQueries.ViewDate(fact) is { } date
                    ? new FamilyEventView(fact.Id, fact.Type, r.Relation, RelatedPerson(r.Id), date)
                    : null;
            })
            .OfType<FamilyEventView>()
            .OrderBy(e => e.Date.SortDate)
            .ThenBy(e => e.FactId)
            .ToList();

        List<ExternalIdView> externalIds = await db.ExternalIds.AsNoTracking()
            .Where(e => e.PersonId == personId)
            .OrderBy(e => e.Id)
            .Select(e => new ExternalIdView(e.Id, e.System, new UntrustedExternalId(e.Value)))
            .ToListAsync(ct);

        List<CoupleView> couples = coupleGroups.Select(c => new CoupleView(RelatedPerson(c.OtherPersonId), c.Relation, c.Marks, c.FactIds)).ToList();

        List<NamedInCitationView> namedIn = citationNames
            .Where(n => naming.ContainsKey(n.CitationId))
            .Select(n => (Name: n, naming[n.CitationId].Citation, naming[n.CitationId].Source))
            .OrderBy(x => x.Source.Title, StringComparer.Ordinal)
            .ThenBy(x => x.Citation.Id)
            .ThenBy(x => x.Name.Position)
            .ThenBy(x => x.Name.Id)
            .Select(x => new NamedInCitationView(x.Name.Id, x.Citation.Id, x.Source.Id, new UntrustedCitationName(x.Name.NameAsWritten, x.Name.Notes, x.Source.Title), ReadQueries.RecordDate(x.Citation, x.Source), ReadQueries.ViewLocator(x.Citation, copies), recordEvents.GetValueOrDefault(x.Citation.Id), x.Name.Role))
            .ToList();

        // The lines drawn from citation roles, then the association records in their order.
        List<AssociationView> associations = [.. await CitationRoleAssociations.ReadAsync(db, rules, personId, ct)];
        associations.AddRange(associationRecords.Select(a =>
        {
            bool held = a.FromPersonId == personId;
            return new AssociationView(
                Vocabulary.Association,
                a.Role,
                held ? Vocabulary.HeldSide : Vocabulary.AboutSide,
                null,
                null,
                a.Id,
                null,
                [],
                [],
                RelatedPerson(held ? a.ToPersonId : a.FromPersonId),
                ReadQueries.ViewCitationLinks(citationLinks.Where(l => l.AssociationId == a.Id), cited, recordEvents, copies, named),
                null,
                new UntrustedAssociationText(null, a.Notes));
        }));

        Guid? followedId = matchRecords.Count == 0
            ? null
            : (await PossibleMatches.FollowedAsync(db, rules, ct)).GetValueOrDefault(personId)?.PossibleMatchId;
        List<PossibleMatchView> possibleMatches =
            [.. matchRecords.Select(m => new PossibleMatchView(m.Id, RelatedPerson(OtherOf(m)), m.Status, m.Id == followedId, new UntrustedPossibleMatchText(m.Notes)))];

        PersonPhotoView? photo = person.PhotoKey is null ? null : await PhotoAsync(person, ct);

        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        LifeStatusView? lifeStatus = (await ReadQueries.LifeStatusesAsync(db, [personId], today, ct)).GetValueOrDefault(personId);
        return projection.Project(rules, new PersonView(person.Id, person.Sex, person.Version, names, factViews, relationshipViews, externalIds, namedIn, siblings, familyEvents, couples, associations, possibleMatches, photo, new UntrustedPersonText(person.Notes), lifeStatus));
    }

    // The person's photo, naming the original it was taken from only when the reader may see what that sits on.
    private async Task<PersonPhotoView> PhotoAsync(Person person, CancellationToken ct)
    {
        Guid? fromMediaId = person.PhotoFromMediaId;
        Guid? fromImageId = person.PhotoFromCitationImageId;
        bool removed = false;
        // A removed original still names the photo, so the soft-delete filter is lifted to tell it from one that is there. The
        // lookups of its source and citation lift only that filter too, so a private one stays hidden.
        if (fromMediaId is { } mediaId)
        {
            var original = await db.Media.IgnoreQueryFilters()
                .Where(m => m.Id == mediaId)
                .Select(m => new { m.SourceId, m.DeletedAt })
                .FirstOrDefaultAsync(ct);
            if (original is not null
                && !await db.Sources.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).AnyAsync(s => s.Id == original.SourceId, ct))
            {
                fromMediaId = null;
            }
            else
            {
                removed = original?.DeletedAt is not null;
            }
        }
        else if (fromImageId is { } imageId)
        {
            var original = await db.CitationImages.IgnoreQueryFilters()
                .Where(i => i.Id == imageId)
                .Select(i => new { i.CitationId, i.DeletedAt })
                .FirstOrDefaultAsync(ct);
            if (original is not null
                && !await ReadQueries.ShownCitations(db).IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                    .AnyAsync(c => c.Id == original.CitationId, ct))
            {
                fromImageId = null;
            }
            else
            {
                removed = original?.DeletedAt is not null;
            }
        }

        return new PersonPhotoView(
            person.PhotoKey!,
            fromMediaId,
            fromImageId,
            removed,
            new PhotoFrameView(person.PhotoFrameLeft ?? 0, person.PhotoFrameTop ?? 0, person.PhotoFrameWidth ?? 0, person.PhotoFrameHeight ?? 0));
    }
}
