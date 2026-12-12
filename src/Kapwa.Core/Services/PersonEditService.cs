using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PersonEditService(TreeWriter writer, TreeWrites writes, ConclusionService conclusions, KapwaDbContext db)
{
    private const string NameRef = "name";
    private const string RelativeRef = "relative";
    private const string RelativeNameRef = "relativeName";
    private const string RelationshipRef = "relationship";
    private const string FactRef = "fact";
    private const string LinkRef = "link";

    public async Task UpdateAsync(Actor actor, Guid personId, string sex, string livingStatus, Guid? portraitMediaId, CancellationToken ct)
    {
        WritePlan plan = new();
        plan.Add(ct => writes.UpdatePersonAsync(personId, sex, livingStatus, portraitMediaId, ct));
        await writer.RunAsync(actor, plan.RunAsync, ct);
    }

    public async Task<Guid> AddNameAsync(Actor actor, Guid personId, NewPersonName name, CancellationToken ct)
    {
        IReadOnlyList<NewNamePart> parts = ConclusionService.CheckedParts(name.NameParts);
        WritePlan plan = new();
        await writer.RunAsync(
            actor,
            async ct =>
            {
                int order = (await db.PersonNames.Where(n => n.PersonId == personId).Select(n => (int?)n.Order).MaxAsync(ct)) + 1 ?? 0;
                string? sortKey = ConclusionService.SortKey(parts);
                plan.Add(async ct => plan.Ids[NameRef] = await writes.CreatePersonNameAsync(personId, name.NameAsWritten, order, sortKey, ct));
                ConclusionService.AddParts(plan, writes, parts, new PlanId(null, NameRef));
                await plan.RunAsync(ct);
            },
            ct);
        return plan.Ids[NameRef];
    }

    public async Task UpdateNameAsync(Actor actor, Guid nameId, NewPersonName name, CancellationToken ct)
    {
        IReadOnlyList<NewNamePart> parts = ConclusionService.CheckedParts(name.NameParts);
        await writer.RunAsync(
            actor,
            async ct =>
            {
                PersonName stored = await db.PersonNames.FirstOrDefaultAsync(n => n.Id == nameId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The name does not exist.");
                List<NamePart> old = await db.NameParts.Where(p => p.PersonNameId == nameId).OrderBy(p => p.Position).ToListAsync(ct);

                WritePlan plan = new();
                string? sortKey = ConclusionService.SortKey(parts);
                plan.Add(ct => writes.UpdatePersonNameAsync(nameId, name.NameAsWritten, stored.Order, sortKey, ct));
                bool same = old.Count == parts.Count
                    && old.Select((p, i) => p.Type == parts[i].Type && p.Value == parts[i].Value).All(x => x);
                if (!same)
                {
                    foreach (NamePart part in old)
                    {
                        Guid partId = part.Id;
                        plan.Add(ct => writes.DeleteAsync(RecordTypes.NamePart, partId, ct));
                    }

                    ConclusionService.AddParts(plan, writes, parts, new PlanId(nameId, null));
                }

                await plan.RunAsync(ct);
            },
            ct);
    }

    public async Task DeleteNameAsync(Actor actor, Guid nameId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                PersonName stored = await db.PersonNames.FirstOrDefaultAsync(n => n.Id == nameId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The name does not exist.");
                WritePlan plan = new();
                await AddNameDeleteAsync(plan, nameId, ct);
                await plan.RunAsync(ct);
            },
            ct);
    }

    public async Task DeleteAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                WritePlan plan = new();
                foreach (Guid citationNameId in await db.CitationNames.Where(e => e.PersonId == personId).Select(e => e.Id).ToListAsync(ct))
                {
                    plan.Add(ct => writes.UnlinkCitationNameAsync(citationNameId, ct));
                }

                List<Guid> factIds = await db.FactParticipants.Where(p => p.PersonId == personId).Select(p => p.FactId).Distinct().ToListAsync(ct);
                foreach (Guid factId in factIds)
                {
                    await ConclusionEditService.AddFactDeleteAsync(plan, writes, db, factId, ct);
                }

                foreach (Guid relationshipId in await db.Relationships.Where(r => r.FromPersonId == personId || r.ToPersonId == personId).Select(r => r.Id).ToListAsync(ct))
                {
                    await ConclusionEditService.AddRelationshipDeleteAsync(plan, writes, db, relationshipId, ct);
                }

                foreach (Guid externalIdId in await db.ExternalIds.Where(e => e.RecordType == RecordTypes.Person && e.RecordId == personId).Select(e => e.Id).ToListAsync(ct))
                {
                    plan.Add(ct => writes.DeleteAsync(RecordTypes.ExternalId, externalIdId, ct));
                }

                foreach (Guid nameId in await db.PersonNames.Where(n => n.PersonId == personId).Select(n => n.Id).ToListAsync(ct))
                {
                    await AddNameDeleteAsync(plan, nameId, ct);
                }

                plan.Add(ct => writes.DeleteAsync(RecordTypes.Person, personId, ct));

                await plan.RunAsync(ct);
            },
            ct);
    }

    // A fact about one person, in the role its type gives them, cited in the same batch by each existing citation given.
    public async Task<AddedPersonFact> AddFactAsync(Actor actor, Guid personId, NewPersonFact fact, CancellationToken ct)
    {
        if (fact is null)
        {
            throw new WriteRejectedException("invalid_value", "The fact is missing.");
        }

        WritePlan plan = new();
        List<string> linkRefs = [];
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                TreeWrites.CheckMember(fact.Type, Vocabulary.FactTypes, "unknown_type", "The fact type");
                FactTypeDefinition definition = Vocabulary.FactTypeDefinitionOf(fact.Type)!;
                if (definition.People == Vocabulary.Pair)
                {
                    throw new WriteRejectedException("invalid_value", "A marriage is added with Add spouse.");
                }

                int order = await EvidenceService.NextOrderAsync(db, new PlanId(personId, null), fact.Type, [], ct);
                ConclusionService.AddFact(
                    plan, writes, new NewFact(fact.Type, [new NewFactParticipant(personId, definition.Role)], fact.Value, fact.Date, fact.PlaceId, null, fact.Notes), FactRef, order);
                linkRefs = await CiteAsync(plan, fact.Citations, fact: true, ct);

                await plan.RunAsync(ct);
            },
            ct);
        return new AddedPersonFact(plan.Ids[FactRef], LinkIds(plan, linkRefs));
    }

    public async Task<AddedRelative> AddRelativeAsync(Actor actor, Guid personId, NewRelative relative, CancellationToken ct)
    {
        AddedRelative? result = null;
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (relative.Relation is not (Vocabulary.Parent or Vocabulary.Spouse or Vocabulary.Child))
                {
                    throw new WriteRejectedException("invalid_value", "The relation must be parent, spouse or child.");
                }

                if ((relative.PersonId is null) == (relative.Person is null))
                {
                    throw new WriteRejectedException("invalid_value", "Give either an existing person or a new person, not both and not neither.");
                }

                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                if (relative.PersonId is { } existingId && !await db.Persons.AnyAsync(p => p.Id == existingId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The relative does not exist.");
                }

                result = relative.Relation == Vocabulary.Spouse
                    ? await AddSpouseAsync(actor, personId, relative, ct)
                    : await AddParentOrChildAsync(actor, personId, relative, ct);
    
            },
            ct);
        return result!;
    }

    // A spouse is added as an undated marriage fact that cites nothing, with the two people as its spouses.
    private async Task<AddedRelative> AddSpouseAsync(Actor actor, Guid personId, NewRelative relative, CancellationToken ct)
    {
        if (relative.RelationshipType is not null || relative.Status is not null)
        {
            throw new WriteRejectedException("invalid_value", "A marriage has no relationship type or status.");
        }

        if (relative.Citations is { Count: > 0 })
        {
            throw new WriteRejectedException("invalid_value", "A marriage added here cites nothing; cite it from the citation's page.");
        }

        if (relative.PersonId is { } existingId)
        {
            if (existingId == personId)
            {
                throw new WriteRejectedException("invalid_participants", "A marriage needs two different people.");
            }

            if (await db.Facts.AnyAsync(f => f.Type == Vocabulary.Marriage
                && db.FactParticipants.Any(p => p.FactId == f.Id && p.PersonId == personId)
                && db.FactParticipants.Any(p => p.FactId == f.Id && p.PersonId == existingId), ct))
            {
                throw AlreadyRelated();
            }
        }

        WritePlan plan = new();
        await writer.RunAsync(
            actor,
            async ct =>
            {
                PlanId other = AddRelative(plan, relative);
                PlanId page = new(personId, null);
                int order = await EvidenceService.NextOrderAsync(db, page, Vocabulary.Marriage, [], ct);
                ConclusionService.AddFact(
                    plan, writes, FactRef, Vocabulary.Marriage, null, null, null, order, null,
                    [(page, Vocabulary.Spouse, null), (other, Vocabulary.Spouse, null)]);

                await plan.RunAsync(ct);
            },
            ct);
        return new AddedRelative(null, plan.Ids[FactRef], RelativeId(relative, plan));
    }

    private async Task<AddedRelative> AddParentOrChildAsync(Actor actor, Guid personId, NewRelative relative, CancellationToken ct)
    {
        bool isParent = relative.Relation == Vocabulary.Parent;
        if (relative.PersonId is { } existingId)
        {
            (Guid fromId, Guid toId) = isParent ? (existingId, personId) : (personId, existingId);
            if (await db.Relationships.AnyAsync(r => r.FromPersonId == fromId && r.ToPersonId == toId, ct))
            {
                throw AlreadyRelated();
            }
        }

        WritePlan plan = new();
        await writer.RunAsync(
            actor,
            async ct =>
            {
                PlanId other = AddRelative(plan, relative);
                PlanId page = new(personId, null);
                (PlanId from, PlanId to) = isParent ? (other, page) : (page, other);
                plan.Add(async ct => plan.Ids[RelationshipRef] = await writes.CreateRelationshipAsync(
                    from.Resolve(plan),
                    to.Resolve(plan),
                    relative.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                    relative.Status ?? Vocabulary.DefaultRelationshipStatus,
                    0,
                    null,
                    ct));

                await CiteAsync(plan, relative.Citations, fact: false, ct);

                await plan.RunAsync(ct);
            },
            ct);
        return new AddedRelative(plan.Ids[RelationshipRef], null, RelativeId(relative, plan));
    }

    // Adds the steps that create the relative when they are new, and returns the reference the rest of the write names them by.
    private PlanId AddRelative(WritePlan plan, NewRelative relative)
    {
        if (relative.Person is not { } person)
        {
            return new PlanId(relative.PersonId, null);
        }

        conclusions.AddPerson(plan, person, RelativeRef, RelativeNameRef);
        return new PlanId(null, RelativeRef);
    }

    private static Guid RelativeId(NewRelative relative, WritePlan plan) =>
        relative.PersonId ?? plan.Ids[RelativeRef];

    private static WriteRejectedException AlreadyRelated() =>
        new("relationship_exists", "That person already has this relationship with them.");

    public async Task OrderNamesAsync(Actor actor, Guid personId, IReadOnlyList<Guid> nameIds, CancellationToken ct)
    {
        if (nameIds is null)
        {
            throw new WriteRejectedException("invalid_value", "The order must list the person's names.");
        }

        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                Dictionary<Guid, PersonName> names = await db.PersonNames.Where(n => n.PersonId == personId).ToDictionaryAsync(n => n.Id, ct);
                List<(Guid Id, int Order)> moved = MovedPositions(nameIds, names.Values.Select(n => (n.Id, n.Order)).ToList())
                    ?? throw new WriteRejectedException("invalid_value", "The order must list each of the person's names exactly once.");

                WritePlan plan = new();
                foreach ((Guid id, int order) in moved)
                {
                    PersonName stored = names[id];
                    plan.Add(ct => writes.UpdatePersonNameAsync(id, stored.NameAsWritten, order, stored.SortKey, ct));
                }

                await plan.RunAsync(ct);
            },
            ct);
    }

    public async Task OrderFactsAsync(Actor actor, Guid personId, IReadOnlyList<Guid> factIds, CancellationToken ct)
    {
        if (factIds is null || factIds.Count == 0)
        {
            throw new WriteRejectedException("invalid_value", "The order must list the person's facts of one type.");
        }

        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                List<Fact> facts = await ReadQueries.OwnFactParticipants(db, [personId])
                    .Join(db.Facts.AsNoTracking(), p => p.FactId, f => f.Id, (p, f) => f)
                    .Distinct()
                    .ToListAsync(ct);
                string? type = facts.FirstOrDefault(f => f.Id == factIds[0])?.Type;
                List<(Guid Id, int Order)> moved = MovedPositions(factIds, facts.Where(f => f.Type == type).Select(f => (f.Id, f.Order)).ToList())
                    ?? throw new WriteRejectedException("invalid_value", "The order must list each of the person's facts of one type exactly once.");

                WritePlan plan = new();
                foreach ((Guid id, int order) in moved)
                {
                    plan.Add(ct => writes.UpdateFactOrderAsync(id, order, ct));
                }

                await plan.RunAsync(ct);
            },
            ct);
    }

    // The items whose position in a requested order differs from their order now, each with its new position; null unless
    // the requested order lists each item exactly once and nothing else.
    private static List<(Guid Id, int Order)>? MovedPositions(IReadOnlyList<Guid> requested, IReadOnlyList<(Guid Id, int Order)> items)
    {
        if (requested.Count != items.Count || requested.Distinct().Count() != requested.Count || !items.All(i => requested.Contains(i.Id)))
        {
            return null;
        }

        return requested
            .Select((id, index) => (Id: id, Order: index))
            .Where(m => items.First(i => i.Id == m.Id).Order != m.Order)
            .ToList();
    }

    // Cites the fact or relationship the batch creates by each existing citation given, once each, after that citation's
    // last link of its kind; answers the plan keys of the links, in the order the citations were given.
    private Task<List<string>> CiteAsync(WritePlan plan, IReadOnlyList<ExistingCitation>? citations, bool fact, CancellationToken ct) =>
        citations is null
            ? Task.FromResult<List<string>>([])
            : CitingLinks.AddLinksAsync(
                db, plan, writes, CitingLinks.CitationIds(citations), new PlanId(null, fact ? FactRef : RelationshipRef), fact, createdTarget: true, LinkRef, ct);

    // Deletes a name and its parts, the parts first.
    private async Task AddNameDeleteAsync(WritePlan plan, Guid nameId, CancellationToken ct)
    {
        foreach (Guid partId in await db.NameParts.Where(p => p.PersonNameId == nameId).Select(p => p.Id).ToListAsync(ct))
        {
            plan.Add(ct => writes.DeleteAsync(RecordTypes.NamePart, partId, ct));
        }

        plan.Add(ct => writes.DeleteAsync(RecordTypes.PersonName, nameId, ct));
    }

    private static List<Guid> LinkIds(WritePlan plan, List<string> linkRefs) =>
        linkRefs.Select(linkRef => plan.Ids[linkRef]).ToList();
}

public sealed record AddedRelative(Guid? RelationshipId, Guid? FactId, Guid PersonId);

public sealed record AddedPersonFact(Guid FactId, IReadOnlyList<Guid> CitationLinkIds);