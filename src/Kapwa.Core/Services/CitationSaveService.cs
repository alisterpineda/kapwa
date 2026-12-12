using Kapwa.Core.Conclusions;
using Kapwa.Core.Evidence;
using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// Saves a whole citation from the browser as one batch: nothing is written unless every part of it is accepted.
public class CitationSaveService(TreeWriter writer, TreeWrites writes, ConclusionService conclusions, KapwaDbContext db)
{
    public async Task<SavedCitation> CreateAsync(Actor actor, CitationSave save, CancellationToken ct)
    {
        if (save is null)
        {
            throw new WriteRejectedException("invalid_value", "The citation is required.");
        }

        if (save.Remove is not null)
        {
            throw new WriteRejectedException("invalid_value", "A new citation has nothing to remove.");
        }

        (IReadOnlyList<CitationSaveName> names, IReadOnlyList<CitationSaveFact> facts, IReadOnlyList<CitationSaveRelationship> relationships) = ItemsOf(save);
        Dictionary<string, PlanId?> namePeople = CheckNames(names, null);
        CheckFacts(facts, namePeople, null);
        CheckRelationships(relationships, namePeople);

        SavedCitation? saved = null;
        await writer.RunAsync(
            actor,
            async ct =>
            {
                WritePlan plan = new();
                PlanId citationReference = await CitationEditService.AddCitationAsync(db, writes, save.SourceId, save.Source, save.Citation, plan, ct);
                AddNames(names, citationReference, namePeople, null, 0, plan);
                await AddFactsAsync(facts, citationReference, namePeople, 0, plan, ct);
                await AddRelationshipsAsync(relationships, citationReference, namePeople, 0, [], plan, ct);

                await plan.RunAsync(ct);
                (Guid citationId, Guid sourceId) = await CitationEditService.CreatedCitationAsync(db, plan, ct);
                saved = new SavedCitation(citationId, sourceId);
            },
            ct);
        return saved!;
    }

    // Saves the changes to an existing citation as one batch. A stored copy, name or line the request does not mention is left as it is;
    // a row goes only when the request lists it under Remove.
    public async Task UpdateAsync(Actor actor, Guid citationId, CitationSave save, CancellationToken ct)
    {
        if (save is null || save.Citation is null || save.SourceId is not null || save.Source is not null)
        {
            throw new WriteRejectedException("invalid_value", "An existing citation keeps its source; give its locators, not a source.");
        }

        await writer.RunAsync(
            actor,
            async ct =>
            {
                Citation citation = await db.Citations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == citationId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The citation does not exist.");
                (IReadOnlyList<CitationSaveName> names, IReadOnlyList<CitationSaveFact> facts, IReadOnlyList<CitationSaveRelationship> relationships) = ItemsOf(save);
                StoredCitation stored = await LoadStoredAsync(citationId, ct);
                Dictionary<string, PlanId?> namePeople = CheckNames(names, stored);
                CheckFacts(facts, namePeople, stored);
                CheckRelationships(relationships, namePeople);
                Removals removals = await CheckRemovalsAsync(citationId, save.Remove, names, facts, relationships, stored, ct);

                WritePlan plan = new();
                PlanId citationReference = new(citationId, null);
                NewCitation given = save.Citation;
                if (citation.Locator != given.Locator || citation.Notes != given.Notes || citation.Date != given.Date)
                {
                    plan.Add(ct => writes.UpdateCitationAsync(citationId, given.Locator, given.Notes, given.Date, ct));
                }

                await CitationHoldingOperations.UpdateAsync(db, citation, given.Repositories, save.Remove?.CitationHoldingIds, plan, writes, ct);

                int nextName = await EvidenceService.NextNamePositionAsync(db, citationId, ct);
                AddNames(names, citationReference, namePeople, stored, nextName, plan);
                AddStoredLines(facts, stored, plan);

                // Links removed on their own go before new lines, so a new line may cite what a removed one cited.
                foreach (Guid linkId in removals.LinkIds)
                {
                    plan.Add(ct => writes.DeleteAsync(RecordTypes.CitationLink, linkId, ct));
                }

                int nextFact = await EvidenceService.NextLinkPositionAsync(db, citationId, fact: true, ct);
                int nextRelationship = await EvidenceService.NextLinkPositionAsync(db, citationId, fact: false, ct);
                await AddFactsAsync(facts, citationReference, namePeople, nextFact, plan, ct);
                await AddRelationshipsAsync(relationships, citationReference, namePeople, nextRelationship, removals.Relationships, plan, ct);

                foreach (Guid nameId in removals.NameIds)
                {
                    plan.Add(ct => writes.DeleteAsync(RecordTypes.CitationName, nameId, ct));
                }

                foreach (Guid factId in removals.Facts)
                {
                    await ConclusionEditService.AddFactDeleteAsync(plan, writes, db, factId, ct);
                }

                foreach (Guid relationshipId in removals.Relationships)
                {
                    await ConclusionEditService.AddRelationshipDeleteAsync(plan, writes, db, relationshipId, ct);
                }

                await plan.RunAsync(ct);
            },
            ct);
    }

    // Deletes a citation with its names, citation links, copies and images in one batch; its source and the people it names stay.
    // The facts and relationships it cited stay uncited, or go too when only this citation cited them and removeConclusions is set.
    public async Task DeleteAsync(Actor actor, Guid citationId, bool removeConclusions, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The citation does not exist.");
                }

                List<CitationLink> links = await db.CitationLinks.AsNoTracking().Where(l => l.CitationId == citationId).ToListAsync(ct);
                WritePlan plan = new();
                HashSet<Guid> covered = [];
                if (removeConclusions)
                {
                    foreach (Guid factId in links.Where(l => l.FactId is not null).Select(l => l.FactId!.Value).Distinct())
                    {
                        if (!await CitedElsewhereAsync(db.CitationLinks.Where(l => l.FactId == factId), citationId, ct))
                        {
                            await ConclusionEditService.AddFactDeleteAsync(plan, writes, db, factId, ct);
                            covered.UnionWith(links.Where(l => l.FactId == factId).Select(l => l.Id));
                        }
                    }

                    foreach (Guid relationshipId in links.Where(l => l.RelationshipId is not null).Select(l => l.RelationshipId!.Value).Distinct())
                    {
                        if (!await CitedElsewhereAsync(db.CitationLinks.Where(l => l.RelationshipId == relationshipId), citationId, ct))
                        {
                            await ConclusionEditService.AddRelationshipDeleteAsync(plan, writes, db, relationshipId, ct);
                            covered.UnionWith(links.Where(l => l.RelationshipId == relationshipId).Select(l => l.Id));
                        }
                    }
                }

                foreach ((string recordType, Func<KapwaDbContext, Guid, IQueryable<Guid>> ids) in TreeWrites.CitationDependents)
                {
                    // The links of a fact or relationship removed above go with it.
                    AddDeletes(recordType, (await ids(db, citationId).ToListAsync(ct)).Where(id => !covered.Contains(id)));
                }

                AddDeletes(RecordTypes.Citation, [citationId]);

                await plan.RunAsync(ct);

                void AddDeletes(string recordType, IEnumerable<Guid> ids)
                {
                    foreach (Guid id in ids)
                    {
                        plan.Add(ct => writes.DeleteAsync(recordType, id, ct));
                    }
                }
            },
            ct);
    }

    private static (IReadOnlyList<CitationSaveName> Names, IReadOnlyList<CitationSaveFact> Facts, IReadOnlyList<CitationSaveRelationship> Relationships) ItemsOf(CitationSave save)
    {
        IReadOnlyList<CitationSaveName> names = save.Names ?? [];
        IReadOnlyList<CitationSaveFact> facts = save.Facts ?? [];
        IReadOnlyList<CitationSaveRelationship> relationships = save.Relationships ?? [];
        if (names.Contains(null!) || facts.Contains(null!) || relationships.Contains(null!))
        {
            throw new WriteRejectedException("invalid_value", "A name, fact or relationship must not be null.");
        }

        return (names, facts, relationships);
    }

    // The live names and citation links of the citation, and the live facts those links cite.
    private async Task<StoredCitation> LoadStoredAsync(Guid citationId, CancellationToken ct)
    {
        Dictionary<Guid, CitationName> names = await db.CitationNames.AsNoTracking().Where(e => e.CitationId == citationId).ToDictionaryAsync(e => e.Id, ct);
        Dictionary<Guid, CitationLink> links = await db.CitationLinks.AsNoTracking().Where(l => l.CitationId == citationId).ToDictionaryAsync(l => l.Id, ct);
        List<Guid> factIds = [.. links.Values.Where(l => l.FactId is not null).Select(l => l.FactId!.Value).Distinct()];
        Dictionary<Guid, Fact> facts = await db.Facts.AsNoTracking().Where(f => factIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        return new StoredCitation(names, links, facts);
    }

    // Checks what the request removes against the citation's live rows, and works out what goes: the names, the facts and relationships
    // taken out of the tree with their citations, and the other citation links. A fact or relationship goes only when this citation holds
    // every live citation of it and the request lists every line of this citation that cites it.
    private async Task<Removals> CheckRemovalsAsync(
        Guid citationId,
        CitationSaveRemovals? remove,
        IReadOnlyList<CitationSaveName> names,
        IReadOnlyList<CitationSaveFact> facts,
        IReadOnlyList<CitationSaveRelationship> relationships,
        StoredCitation stored,
        CancellationToken ct)
    {
        IReadOnlyList<Guid> nameIds = remove?.NameIds ?? [];
        IReadOnlyList<Guid> linkIds = remove?.CitationLinkIds ?? [];
        IReadOnlyList<Guid> conclusionLinkIds = remove?.CitationLinkIdsWithConclusion ?? [];
        foreach (Guid nameId in nameIds)
        {
            if (!stored.Names.ContainsKey(nameId))
            {
                throw new WriteRejectedException("record_not_found", "A name to remove is not a name of this citation.");
            }
        }

        foreach (Guid linkId in linkIds.Concat(conclusionLinkIds))
        {
            if (!stored.Links.ContainsKey(linkId))
            {
                throw new WriteRejectedException("record_not_found", "A line to remove is not a line of this citation.");
            }
        }

        List<Guid> allLinkIds = [.. linkIds, .. conclusionLinkIds];
        if (nameIds.Distinct().Count() != nameIds.Count || allLinkIds.Distinct().Count() != allLinkIds.Count)
        {
            throw new WriteRejectedException("invalid_value", "A row is listed for removal more than once.");
        }

        if (names.Any(n => n.Id is { } id && nameIds.Contains(id))
            || facts.Any(f => f.CitationLinkId is { } id && allLinkIds.Contains(id)))
        {
            throw new WriteRejectedException("invalid_value", "A row cannot be both kept in the request and listed for removal.");
        }

        HashSet<Guid> factTargets = [.. conclusionLinkIds.Select(id => stored.Links[id].FactId).OfType<Guid>()];
        HashSet<Guid> relationshipTargets = [.. conclusionLinkIds.Select(id => stored.Links[id].RelationshipId).OfType<Guid>()];
        foreach (Guid factId in factTargets)
        {
            await CheckTargetRemovableAsync(citationId, db.CitationLinks.Where(l => l.FactId == factId), allLinkIds, ct);
        }

        foreach (Guid relationshipId in relationshipTargets)
        {
            await CheckTargetRemovableAsync(citationId, db.CitationLinks.Where(l => l.RelationshipId == relationshipId), allLinkIds, ct);
        }

        if (facts.Any(f => f.FactId is { } id && factTargets.Contains(id)))
        {
            throw new WriteRejectedException("invalid_value", "A new line cannot cite a fact the request removes from the tree.");
        }

        // The links of a removed fact or relationship go with it, so they are not removed on their own.
        List<Guid> aloneIds = [.. linkIds.Where(id => !Covered(stored.Links[id]))];
        return new Removals(nameIds, factTargets, relationshipTargets, aloneIds);

        bool Covered(CitationLink link) =>
            (link.FactId is { } fact && factTargets.Contains(fact)) || (link.RelationshipId is { } relationship && relationshipTargets.Contains(relationship));
    }

    private static async Task CheckTargetRemovableAsync(Guid citationId, IQueryable<CitationLink> targetLinks, IReadOnlyList<Guid> removedLinkIds, CancellationToken ct)
    {
        if (await CitedElsewhereAsync(targetLinks, citationId, ct))
        {
            throw new WriteRejectedException("cited_elsewhere", "Another citation also cites this, so it stays in the tree.");
        }

        if (await targetLinks.AnyAsync(l => !removedLinkIds.Contains(l.Id), ct))
        {
            throw new WriteRejectedException("invalid_value", "Another line of this citation still cites this.");
        }
    }

    // Whether a citation other than this one holds a live citation of the fact or relationship the links cite: such a one stays in the tree.
    private static Task<bool> CitedElsewhereAsync(IQueryable<CitationLink> targetLinks, Guid citationId, CancellationToken ct) =>
        targetLinks.AnyAsync(l => l.CitationId != citationId, ct);

    // A changed value, date or place on the fact a stored fact line cites.
    private void AddStoredLines(IReadOnlyList<CitationSaveFact> facts, StoredCitation stored, WritePlan plan)
    {
        foreach (CitationSaveFact item in facts.Where(f => f.CitationLinkId is not null))
        {
            CitationLink link = stored.Links[item.CitationLinkId!.Value];
            if (stored.Facts.TryGetValue(link.FactId!.Value, out Fact? fact)
                && (fact.Value != item.Value || fact.Date != item.Date || fact.PlaceId != item.PlaceId))
            {
                Guid factId = fact.Id;
                plan.Add(ct => writes.UpdateFactAsync(factId, item.Value, item.Date, item.PlaceId, fact.Notes, ct));
            }
        }
    }

    // Checks each name's shape and returns the person each ref stands for: a stored one by ID, a new one by the key of its steps, null for a name only.
    private static Dictionary<string, PlanId?> CheckNames(IReadOnlyList<CitationSaveName> names, StoredCitation? stored)
    {
        Dictionary<string, PlanId?> people = new(StringComparer.Ordinal);
        HashSet<Guid> seen = [];
        for (int index = 0; index < names.Count; index++)
        {
            CitationSaveName name = names[index];
            if (string.IsNullOrWhiteSpace(name.Ref))
            {
                throw new WriteRejectedException("duplicate_ref", "A name ref must not be blank.");
            }

            TreeWrites.CheckText(name.Ref, TextLimits.Short);
            if (people.ContainsKey(name.Ref))
            {
                throw new WriteRejectedException("duplicate_ref", $"The name ref {name.Ref} is used more than once.");
            }

            if (name.Id is { } storedId)
            {
                if (stored is null)
                {
                    throw new WriteRejectedException("invalid_value", "A new citation has no stored names.");
                }

                if (!stored.Names.ContainsKey(storedId))
                {
                    throw new WriteRejectedException("record_not_found", $"The name {name.Ref} is not a name of this citation.");
                }

                if (!seen.Add(storedId))
                {
                    throw new WriteRejectedException("invalid_value", "A stored name is given more than once.");
                }
            }

            if (name.PersonId is not null && name.Person is not null)
            {
                throw new WriteRejectedException("invalid_value", $"The name {name.Ref} gives both personId and person; give one or neither.");
            }

            if (name.Id is null && string.IsNullOrWhiteSpace(name.NameAsWritten))
            {
                throw new WriteRejectedException("invalid_value", "Type the name, or clear this row.");
            }

            people[name.Ref] = name.PersonId is { } personId
                ? new PlanId(personId, null)
                : name.Person is not null ? new PlanId(null, PersonRef(index)) : null;
        }

        return people;
    }

    private static void CheckFacts(IReadOnlyList<CitationSaveFact> facts, Dictionary<string, PlanId?> namePeople, StoredCitation? stored)
    {
        HashSet<Guid> seen = [];
        for (int index = 0; index < facts.Count; index++)
        {
            CitationSaveFact fact = facts[index];
            if (fact.CitationLinkId is { } linkId)
            {
                if (stored is null)
                {
                    throw new WriteRejectedException("invalid_value", "A new citation has no stored facts.");
                }

                if (!stored.Links.TryGetValue(linkId, out CitationLink? link) || link.FactId is null)
                {
                    throw new WriteRejectedException("record_not_found", $"Fact {index} is not a fact line of this citation.");
                }

                if (!seen.Add(linkId))
                {
                    throw new WriteRejectedException("invalid_value", "A stored line is given more than once.");
                }

                if (fact.Participants is { Count: > 0 })
                {
                    throw new WriteRejectedException("invalid_value", $"Fact {index} is a stored line, which carries no people.");
                }

                continue;
            }

            if ((fact.Type is null) == (fact.FactId is null))
            {
                throw new WriteRejectedException(
                    "invalid_value", $"Fact {index} must either describe a new fact with a type or cite an existing one by its ID, not both and not neither.");
            }

            if (fact.Type is null)
            {
                continue;
            }

            TreeWrites.CheckMember(fact.Type, Vocabulary.FactTypes, "unknown_type", "The fact type");
            ParticipantRules.RequireList(fact.Participants, $"Fact {index}");
            foreach (CitationSaveParticipant participant in fact.Participants!)
            {
                PersonOf(participant.Name, namePeople);
                TreeWrites.CheckMember(participant.Role ?? string.Empty, Vocabulary.Roles, "unknown_role", "The role");
            }

            ParticipantRules.RequireParticipants(fact.Participants, p => p.Role, p => PersonOf(p.Name, namePeople), fact.Type, $"Fact {index}");
        }
    }

    private static void CheckRelationships(IReadOnlyList<CitationSaveRelationship> relationships, Dictionary<string, PlanId?> namePeople)
    {
        foreach (CitationSaveRelationship relationship in relationships)
        {
            EvidenceService.CheckRelationshipKind(relationship.Kind);
            if (PersonOf(relationship.From, namePeople) == PersonOf(relationship.To, namePeople))
            {
                throw new WriteRejectedException("invalid_participants", "A relationship joins two different people.");
            }
        }
    }

    // The person a name of the request stands for; a ref that is no name of the request, or a name with no person, is refused.
    private static PlanId PersonOf(string? name, Dictionary<string, PlanId?> namePeople)
    {
        if (name is null || !namePeople.TryGetValue(name, out PlanId? person))
        {
            throw new WriteRejectedException("unknown_ref", $"The name {name} is not a name of this citation.");
        }

        return person ?? throw new WriteRejectedException("participant_not_linked", $"The name {name} is not linked to a person.");
    }

    // A stored name is updated when its text differs and its person becomes what the request gives; a new name goes after the highest position.
    private void AddNames(
        IReadOnlyList<CitationSaveName> names, PlanId citation, Dictionary<string, PlanId?> namePeople, StoredCitation? stored, int firstPosition, WritePlan plan)
    {
        int position = firstPosition;
        for (int index = 0; index < names.Count; index++)
        {
            CitationSaveName name = names[index];
            if (name.Person is { } newPerson)
            {
                conclusions.AddPerson(plan, newPerson, PersonRef(index), $"person-name:{index}");
            }

            if (name.Id is not { } id)
            {
                int namePosition = position++;
                PlanId? namedPerson = namePeople[name.Ref];
                plan.Add(ct => writes.CreateCitationNameAsync(citation.Resolve(plan), namePosition, name.NameAsWritten, name.Notes, namedPerson?.Resolve(plan), ct));
                continue;
            }

            CitationName row = stored!.Names[id];
            if (row.NameAsWritten != name.NameAsWritten || row.Notes != name.Notes)
            {
                plan.Add(ct => writes.UpdateCitationNameAsync(id, name.NameAsWritten, name.Notes, ct));
            }

            if (name.Person is null && name.PersonId == row.PersonId)
            {
                continue;
            }

            if (row.PersonId is not null)
            {
                plan.Add(ct => writes.UnlinkCitationNameAsync(id, ct));
            }

            if (namePeople[name.Ref] is { } person)
            {
                plan.Add(ct => writes.LinkCitationNameAsync(id, person.Resolve(plan), ct));
            }
        }
    }

    private async Task AddFactsAsync(
        IReadOnlyList<CitationSaveFact> facts, PlanId citation, Dictionary<string, PlanId?> namePeople, int firstPosition, WritePlan plan, CancellationToken ct)
    {
        Dictionary<(PlanId Person, string Type), int> highestOrder = [];
        int position = firstPosition;
        for (int index = 0; index < facts.Count; index++)
        {
            CitationSaveFact fact = facts[index];
            if (fact.CitationLinkId is not null)
            {
                continue;
            }

            PlanId target;
            bool created = fact.Type is not null;
            if (fact.Type is { } type)
            {
                List<PlanId> people = fact.Participants!.Select(p => PersonOf(p.Name, namePeople)).ToList();
                int order = await EvidenceService.NextOrderAsync(db, people[0], type, highestOrder, ct);
                highestOrder[(people[0], type)] = order;
                string factRef = $"fact:{index}";
                target = new PlanId(null, factRef);
                plan.Add(async ct => plan.Ids[factRef] = await writes.CreateFactAsync(type, fact.Value, fact.Date, fact.PlaceId, order, null, ct));
                for (int participant = 0; participant < fact.Participants!.Count; participant++)
                {
                    PlanId person = people[participant];
                    string role = fact.Participants[participant].Role;
                    plan.Add(ct => writes.CreateFactParticipantAsync(plan.Ids[factRef], person.Resolve(plan), role, null, ct));
                }
            }
            else
            {
                target = new PlanId(fact.FactId, null);
            }

            int linkPosition = position++;
            plan.Add(ct => writes.CreateCitationLinkAsync(citation.Resolve(plan), linkPosition, target.Resolve(plan), null, created, ct));
        }
    }

    private async Task AddRelationshipsAsync(
        IReadOnlyList<CitationSaveRelationship> relationships, PlanId citation, Dictionary<string, PlanId?> namePeople, int firstPosition, HashSet<Guid> removedRelationships, WritePlan plan, CancellationToken ct)
    {
        List<(PlanId From, PlanId To, PlanId Target)> made = [];
        int position = firstPosition;
        for (int index = 0; index < relationships.Count; index++)
        {
            CitationSaveRelationship item = relationships[index];
            PlanId from = PersonOf(item.From, namePeople);
            PlanId to = PersonOf(item.To, namePeople);
            PlanId? target = made
                .Where(r => EvidenceService.SamePair(r.From, r.To, from, to))
                .Select(r => (PlanId?)r.Target)
                .FirstOrDefault();
            target ??= await EvidenceService.ExistingRelationshipAsync(db, from, to, ct);
            if (target is { Id: { } existingId } && removedRelationships.Contains(existingId))
            {
                // The request takes this relationship out of the tree, so a new line makes its own.
                target = null;
            }

            bool created = target is null;
            if (created)
            {
                string relationshipRef = $"relationship:{index}";
                target = new PlanId(null, relationshipRef);
                plan.Add(async ct => plan.Ids[relationshipRef] = await writes.CreateRelationshipAsync(
                    from.Resolve(plan), to.Resolve(plan),
                    item.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                    Vocabulary.DefaultRelationshipStatus,
                    0,
                    null,
                    ct));
                made.Add((from, to, target.Value));
            }

            PlanId linked = target!.Value;
            int linkPosition = position++;
            plan.Add(ct => writes.CreateCitationLinkAsync(citation.Resolve(plan), linkPosition, null, linked.Resolve(plan), created, ct));
        }
    }

    private static string PersonRef(int index) => $"person:{index}";

    // The live rows of a citation a save can name.
    private sealed record StoredCitation(Dictionary<Guid, CitationName> Names, Dictionary<Guid, CitationLink> Links, Dictionary<Guid, Fact> Facts);

    // What a save removes: names, facts and relationships taken out of the tree, and citation links removed on their own.
    private sealed record Removals(IReadOnlyList<Guid> NameIds, HashSet<Guid> Facts, HashSet<Guid> Relationships, IReadOnlyList<Guid> LinkIds);
}