using Kapwa.Core.Evidence;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// Saves a whole citation from the browser as one batch: nothing is written unless every part of it is accepted.
public class CitationSaveService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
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
        CheckTexts(save.Citation, null);
        Dictionary<string, NamePerson?> namePeople = CheckNames(names, null);
        CheckFacts(facts, namePeople, null);
        CheckRelationships(relationships, namePeople);

        (_, SavedCitation saved) = await writer.RunAsync(
            actor,
            async ct =>
            {
                (Guid citationId, Guid sourceId) = await CitationEditService.AddCitationAsync(db, writes, save.SourceId, save.Source, save.Citation, ct);
                Dictionary<string, Guid> people = await AddNamesAsync(names, citationId, namePeople, null, 0, ct);
                await AddFactsAsync(facts, citationId, people, 0, ct);
                await AddRelationshipsAsync(relationships, citationId, people, 0, [], ct);
                return new SavedCitation(citationId, sourceId);
            },
            ct);
        return saved;
    }

    // Saves the changes to an existing citation as one batch. A stored copy, name or line the request does not mention is left as it is;
    // a row goes only when the request lists it under Remove. A source the request names moves the citation to it, its copies moving too.
    public async Task UpdateAsync(Actor actor, Guid citationId, CitationSave save, CancellationToken ct)
    {
        if (save is null || save.Citation is null)
        {
            throw new WriteRejectedException("invalid_value", "The citation is required.");
        }

        if (save.SourceId is not null && save.Source is not null)
        {
            throw new WriteRejectedException("invalid_value", "Give an existing source or a new source to move the citation to, not both.");
        }

        CheckTexts(save.Citation, save.Remove?.TranslationLanguages);

        await writer.RunAsync(
            actor,
            async ct =>
            {
                Citation citation = await db.Citations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == citationId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The citation does not exist.");
                (IReadOnlyList<CitationSaveName> names, IReadOnlyList<CitationSaveFact> facts, IReadOnlyList<CitationSaveRelationship> relationships) = ItemsOf(save);
                StoredCitation stored = await LoadStoredAsync(citationId, ct);
                Dictionary<string, NamePerson?> namePeople = CheckNames(names, stored);
                CheckFacts(facts, namePeople, stored);
                CheckRelationships(relationships, namePeople);
                Removals removals = await CheckRemovalsAsync(citationId, save.Remove, names, facts, relationships, stored, ct);

                foreach (string language in RemovedLanguages(save.Remove?.TranslationLanguages))
                {
                    Guid translationId = await db.CitationTranslations.AsNoTracking()
                        .Where(t => t.CitationId == citationId && t.Language == language)
                        .Select(t => t.Id)
                        .SingleOrDefaultAsync(ct);
                    if (translationId == Guid.Empty)
                    {
                        throw new WriteRejectedException("record_not_found", "The citation has no translation in that language.");
                    }

                    await writes.DeleteAsync(RecordTypes.CitationTranslation, translationId, ct);
                }

                NewCitation given = save.Citation;
                CitationValues values = ValuesOf(given, citation.IsPrivate);
                if (values != ValuesOf(citation))
                {
                    await writes.UpdateCitationAsync(citationId, values, ct);
                }

                await writes.SetCitationTranslationsAsync(citationId, TranslationsOf(given), ct);

                Guid sourceId = save.SourceId ?? citation.SourceId;
                IReadOnlyDictionary<RepositoryKey, Guid> holdingsByRepository = new Dictionary<RepositoryKey, Guid>();
                if (save.Source is not null)
                {
                    (sourceId, holdingsByRepository) = await CitationEditService.AddSourceAsync(db, writes, save.Source, ct);
                }

                await CitationHoldingOperations.UpdateAsync(db, citation, sourceId, given.Repositories, save.Remove?.CitationHoldingIds, holdingsByRepository, writes, ct);

                int nextName = await EvidenceService.NextNamePositionAsync(db, citationId, ct);
                Dictionary<string, Guid> people = await AddNamesAsync(names, citationId, namePeople, stored, nextName, ct);
                await UpdateStoredLinesAsync(facts, stored, ct);

                // Links removed on their own go before new lines, so a new line may cite what a removed one cited.
                foreach (Guid linkId in removals.LinkIds)
                {
                    await writes.DeleteAsync(RecordTypes.CitationLink, linkId, ct);
                }

                int nextFact = await EvidenceService.NextLinkPositionAsync(db, citationId, LinkTarget.Fact, ct);
                int nextRelationship = await EvidenceService.NextLinkPositionAsync(db, citationId, LinkTarget.Relationship, ct);
                await AddFactsAsync(facts, citationId, people, nextFact, ct);
                await AddRelationshipsAsync(relationships, citationId, people, nextRelationship, removals.Relationships, ct);

                foreach (Guid nameId in removals.NameIds)
                {
                    await writes.DeleteAsync(RecordTypes.CitationName, nameId, ct);
                }

                foreach (Guid factId in removals.Facts)
                {
                    await FactService.DeleteFactRecordsAsync(writes, db, factId, ct);
                }

                foreach (Guid relationshipId in removals.Relationships)
                {
                    await RelationshipService.DeleteRelationshipRecordsAsync(writes, db, relationshipId, ct);
                }
            },
            ct);
    }

    // Deletes a citation with its names, citation links, copies and images in one batch; its source and the people it names stay.
    // The facts, relationships and associations it cited stay uncited, or go too when only this citation cited them and removeFactsAndRelationships is set.
    // Answers the batch and the IDs of the facts, relationships and associations it cited that no live citation cites any more.
    public async Task<DeleteCitationResult> DeleteAsync(Actor actor, Guid citationId, bool removeFactsAndRelationships, CancellationToken ct)
    {
        (Guid? batchId, Dictionary<LinkTarget, List<Guid>> unsourced) = await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The citation does not exist.");
                }

                List<CitationLink> links = await db.CitationLinks.AsNoTracking().Where(l => l.CitationId == citationId).ToListAsync(ct);
                HashSet<Guid> covered = [];
                HashSet<(LinkTarget, Guid)> removed = [];
                if (removeFactsAndRelationships)
                {
                    foreach (LinkTarget target in Enum.GetValues<LinkTarget>())
                    {
                        foreach (Guid targetId in links.Select(l => CitingLinks.TargetOf(l, target)).OfType<Guid>().Distinct())
                        {
                            if (!await CitedElsewhereAsync(db.CitationLinks.Where(CitingLinks.Citing(target, targetId)), citationId, ct))
                            {
                                await CitingLinks.DeleteTargetAsync(writes, db, target, targetId, ct);
                                removed.Add((target, targetId));
                                covered.UnionWith(links.Where(l => CitingLinks.TargetOf(l, target) == targetId).Select(l => l.Id));
                            }
                        }
                    }
                }

                foreach ((string recordType, Func<KapwaDbContext, Guid, IQueryable<Guid>> ids) in TreeWrites.CitationDependents)
                {
                    // The links of a fact, relationship or association removed above went with it.
                    foreach (Guid id in (await ids(db, citationId).ToListAsync(ct)).Where(id => !covered.Contains(id)))
                    {
                        await writes.DeleteAsync(recordType, id, ct);
                    }
                }

                await writes.DeleteAsync(RecordTypes.Citation, citationId, ct);

                // What the citation cited and the run did not delete, and that no citation cites now.
                Dictionary<LinkTarget, List<Guid>> left = [];
                foreach (LinkTarget target in Enum.GetValues<LinkTarget>())
                {
                    List<Guid> ids = [];
                    foreach (Guid targetId in links.Select(l => CitingLinks.TargetOf(l, target)).OfType<Guid>().Distinct().Order())
                    {
                        if (!removed.Contains((target, targetId)) && !await db.CitationLinks.AnyAsync(CitingLinks.Citing(target, targetId), ct))
                        {
                            ids.Add(targetId);
                        }
                    }

                    left[target] = ids;
                }

                return left;
            },
            ct);
        return new DeleteCitationResult(
            batchId,
            unsourced[LinkTarget.Fact],
            unsourced[LinkTarget.Relationship],
            unsourced[LinkTarget.Association]);
    }

    // Refuses translations a save cannot write: a null one, a language given twice or both written and removed, and a written language
    // that is not accepted. A removed language is lower-cased and not checked against the registry, so a stored translation whose tag
    // the registry no longer accepts can still be removed.
    internal static void CheckTexts(NewCitation given, IReadOnlyList<string>? removeLanguages)
    {
        IReadOnlyList<NewCitationTranslation> translations = given?.Translations ?? [];
        if (translations.Contains(null!) || (removeLanguages?.Contains(null!) ?? false))
        {
            throw new WriteRejectedException("invalid_value", "A translation must not be null.");
        }

        HashSet<string> written = [];
        foreach (NewCitationTranslation translation in translations)
        {
            if (!written.Add(TreeWrites.CanonicalLanguage(translation.Language)))
            {
                throw new WriteRejectedException("invalid_value", "A translation is given once for each language.");
            }
        }

        HashSet<string> removed = [];
        foreach (string language in RemovedLanguages(removeLanguages))
        {
            if (!removed.Add(language))
            {
                throw new WriteRejectedException("invalid_value", "A translation is removed once for each language.");
            }

            if (written.Contains(language))
            {
                throw new WriteRejectedException("invalid_value", "A translation is written or removed, not both.");
            }
        }
    }

    // What a citation is given of its own, as the write takes it.
    internal static CitationValues ValuesOf(NewCitation given, bool storedIsPrivate = false) =>
        new(given.Locator, given.Notes, given.Date, given.Transcription, given.IsPrivate ?? storedIsPrivate);

    // What a stored citation holds of its own, to tell whether a save changes it.
    private static CitationValues ValuesOf(Citation stored) => new(stored.Locator, stored.Notes, stored.Date, stored.Transcription, stored.IsPrivate);

    // The translations a citation is given, as the write takes them.
    internal static IEnumerable<(string Language, string Text)> TranslationsOf(NewCitation given) =>
        (given.Translations ?? []).Select(t => (t.Language, t.Text));

    private static IEnumerable<string> RemovedLanguages(IReadOnlyList<string>? removeLanguages) =>
        (removeLanguages ?? []).Select(l => l.ToLowerInvariant());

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
        IReadOnlyList<Guid> withFactOrRelationshipLinkIds = remove?.CitationLinkIdsWithFactOrRelationship ?? [];
        foreach (Guid nameId in nameIds)
        {
            if (!stored.Names.ContainsKey(nameId))
            {
                throw new WriteRejectedException("record_not_found", "A name to remove is not a name of this citation.");
            }
        }

        foreach (Guid linkId in linkIds.Concat(withFactOrRelationshipLinkIds))
        {
            if (!stored.Links.ContainsKey(linkId))
            {
                throw new WriteRejectedException("record_not_found", "A line to remove is not a line of this citation.");
            }
        }

        List<Guid> allLinkIds = [.. linkIds, .. withFactOrRelationshipLinkIds];
        if (nameIds.Distinct().Count() != nameIds.Count || allLinkIds.Distinct().Count() != allLinkIds.Count)
        {
            throw new WriteRejectedException("invalid_value", "A row is listed for removal more than once.");
        }

        if (names.Any(n => n.Id is { } id && nameIds.Contains(id))
            || facts.Any(f => f.CitationLinkId is { } id && allLinkIds.Contains(id)))
        {
            throw new WriteRejectedException("invalid_value", "A row cannot be both kept in the request and listed for removal.");
        }

        // An association is removed through its own edit, so a link to one goes only on its own.
        if (withFactOrRelationshipLinkIds.Any(id => stored.Links[id].AssociationId is not null))
        {
            throw new WriteRejectedException("invalid_value", "A link to an association is removed on its own; the association is changed or deleted through its own edit.");
        }

        HashSet<Guid> factTargets = [.. withFactOrRelationshipLinkIds.Select(id => stored.Links[id].FactId).OfType<Guid>()];
        HashSet<Guid> relationshipTargets = [.. withFactOrRelationshipLinkIds.Select(id => stored.Links[id].RelationshipId).OfType<Guid>()];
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

        if (relationships.Any(r => r.RelationshipId is { } id && relationshipTargets.Contains(id)))
        {
            throw new WriteRejectedException("invalid_value", "A new line cannot cite a relationship the request removes from the tree.");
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

    // Writes a changed value, military force, unit, rank, date or place on the fact a stored fact line cites.
    private async Task UpdateStoredLinesAsync(IReadOnlyList<CitationSaveFact> facts, StoredCitation stored, CancellationToken ct)
    {
        foreach (CitationSaveFact item in facts.Where(f => f.CitationLinkId is not null))
        {
            CitationLink link = stored.Links[item.CitationLinkId!.Value];
            FactTypeFields? fields = FactTypeFields.Of(item.MilitaryForce, item.Unit, item.Rank);
            if (stored.Facts.TryGetValue(link.FactId!.Value, out Fact? fact)
                && (fact.Value != item.Value || fact.Fields != fields || fact.Date != item.Date || fact.PlaceId != item.PlaceId))
            {
                await writes.UpdateFactAsync(fact.Id, item.Value, fields, item.Date, item.PlaceId, fact.Notes, ct);
            }
        }
    }

    // Checks each name's shape and returns the person each ref stands for: a stored one by ID, a new one by its name's ref, null for a name only.
    private static Dictionary<string, NamePerson?> CheckNames(IReadOnlyList<CitationSaveName> names, StoredCitation? stored)
    {
        Dictionary<string, NamePerson?> people = new(StringComparer.Ordinal);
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
                ? new NamePerson(personId, null)
                : name.Person is not null ? new NamePerson(null, name.Ref) : null;
        }

        return people;
    }

    private static void CheckFacts(IReadOnlyList<CitationSaveFact> facts, Dictionary<string, NamePerson?> namePeople, StoredCitation? stored)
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

    private static void CheckRelationships(IReadOnlyList<CitationSaveRelationship> relationships, Dictionary<string, NamePerson?> namePeople)
    {
        for (int index = 0; index < relationships.Count; index++)
        {
            CitationSaveRelationship relationship = relationships[index];
            if (relationship.RelationshipId is not null)
            {
                if (relationship.From is not null || relationship.To is not null)
                {
                    throw new WriteRejectedException(
                        "invalid_value", $"Relationship {index} must either name two people or cite an existing one by its ID, not both.");
                }

                continue;
            }

            EvidenceService.CheckRelationshipKind(relationship.Kind);
            if (PersonOf(relationship.From, namePeople) == PersonOf(relationship.To, namePeople))
            {
                throw new WriteRejectedException("invalid_participants", "A relationship joins two different people.");
            }
        }
    }

    // The person a name of the request stands for; a ref that is no name of the request, or a name with no person, is refused.
    private static NamePerson PersonOf(string? name, Dictionary<string, NamePerson?> namePeople)
    {
        if (name is null || !namePeople.TryGetValue(name, out NamePerson? person))
        {
            throw new WriteRejectedException("unknown_ref", $"The name {name} is not a name of this citation.");
        }

        return person ?? throw new WriteRejectedException("participant_not_linked", $"The name {name} is not linked to a person.");
    }

    // Writes the names: a stored name is updated when its text differs and its person becomes what the request gives; a new name goes
    // after the highest position. A new person a name gives is written first. Answers the person each name's ref stands for, for the
    // names that have one.
    private async Task<Dictionary<string, Guid>> AddNamesAsync(
        IReadOnlyList<CitationSaveName> names, Guid citationId, Dictionary<string, NamePerson?> namePeople, StoredCitation? stored, int firstPosition, CancellationToken ct)
    {
        Dictionary<string, Guid> people = new(StringComparer.Ordinal);
        foreach ((string nameRef, NamePerson? person) in namePeople)
        {
            if (person?.StoredId is { } storedId)
            {
                people[nameRef] = storedId;
            }
        }

        int position = firstPosition;
        foreach (CitationSaveName name in names)
        {
            if (name.Person is { } newPerson)
            {
                people[name.Ref] = (await PersonEditService.AddPersonAsync(writes, newPerson, ct)).PersonId;
            }

            Guid? personId = people.TryGetValue(name.Ref, out Guid found) ? found : null;
            if (name.Id is not { } id)
            {
                await writes.CreateCitationNameAsync(citationId, position++, name.NameAsWritten, name.Notes, name.Role, personId, ct);
                continue;
            }

            CitationName row = stored!.Names[id];
            if (row.NameAsWritten != name.NameAsWritten || row.Notes != name.Notes || row.Role != name.Role)
            {
                await writes.UpdateCitationNameAsync(id, name.NameAsWritten, name.Notes, name.Role, ct);
            }

            if (name.Person is null && name.PersonId == row.PersonId)
            {
                continue;
            }

            if (row.PersonId is not null)
            {
                await writes.UnlinkCitationNameAsync(id, ct);
            }

            if (personId is { } linked)
            {
                await writes.LinkCitationNameAsync(id, linked, ct);
            }
        }

        return people;
    }

    // Writes the new fact lines: each new fact with its people, and a link from the citation for every line. Every new fact's order is
    // worked out before any of them is written, so the orders come from what was stored before the save and the facts before it in the list.
    private async Task AddFactsAsync(
        IReadOnlyList<CitationSaveFact> facts, Guid citationId, Dictionary<string, Guid> people, int firstPosition, CancellationToken ct)
    {
        List<CitationSaveFact> lines = facts.Where(f => f.CitationLinkId is null).ToList();
        Dictionary<(Guid Person, string Type), int> highestOrder = [];
        List<int> orders = [];
        foreach (CitationSaveFact fact in lines)
        {
            if (fact.Type is { } type)
            {
                Guid first = people[fact.Participants![0].Name];
                int order = await EvidenceService.NextOrderAsync(db, first, type, highestOrder, ct);
                highestOrder[(first, type)] = order;
                orders.Add(order);
            }
            else
            {
                orders.Add(0);
            }
        }

        int position = firstPosition;
        for (int index = 0; index < lines.Count; index++)
        {
            CitationSaveFact fact = lines[index];
            Guid target;
            bool created = fact.Type is not null;
            if (fact.Type is { } type)
            {
                target = await writes.CreateFactAsync(type, fact.Value, FactTypeFields.Of(fact.MilitaryForce, fact.Unit, fact.Rank), fact.Date, fact.PlaceId, orders[index], fact.Notes, ct);
                foreach (CitationSaveParticipant participant in fact.Participants!)
                {
                    await writes.CreateFactParticipantAsync(target, people[participant.Name], participant.Role, null, ct);
                }
            }
            else
            {
                target = fact.FactId!.Value;
            }

            await writes.CreateCitationLinkAsync(citationId, position++, target, null, created, ct);
        }
    }

    // Writes the relationship lines: each cites the relationship it gives by ID, else the one this save already made between its two
    // people, else the stored one between them, else a new one.
    private async Task AddRelationshipsAsync(
        IReadOnlyList<CitationSaveRelationship> relationships, Guid citationId, Dictionary<string, Guid> people, int firstPosition, HashSet<Guid> removedRelationships, CancellationToken ct)
    {
        List<(Guid From, Guid To, Guid Target)> made = [];
        int position = firstPosition;
        foreach (CitationSaveRelationship item in relationships)
        {
            if (item.RelationshipId is { } relationshipId)
            {
                await writes.CreateCitationLinkAsync(citationId, position++, null, relationshipId, false, ct);
                continue;
            }

            Guid from = people[item.From!];
            Guid to = people[item.To!];
            Guid? target = made
                .Where(r => EvidenceService.SamePair(r.From, r.To, from, to))
                .Select(r => (Guid?)r.Target)
                .FirstOrDefault();
            target ??= await EvidenceService.ExistingRelationshipAsync(db, from, to, ct);
            if (target is { } existingId && removedRelationships.Contains(existingId))
            {
                // The request takes this relationship out of the tree, so a new line makes its own.
                target = null;
            }

            bool created = target is null;
            if (created)
            {
                target = await writes.CreateRelationshipAsync(
                    from, to,
                    item.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                    item.Status,
                    0,
                    item.Notes,
                    ct);
                made.Add((from, to, target.Value));
            }

            await writes.CreateCitationLinkAsync(citationId, position++, null, target!.Value, created, ct);
        }
    }

    // The person a name of the request stands for while the request is checked: a stored one by ID, or one the save makes, by the ref of
    // the name that gives it.
    private readonly record struct NamePerson(Guid? StoredId, string? NewRef);

    // The live rows of a citation a save can name.
    private sealed record StoredCitation(Dictionary<Guid, CitationName> Names, Dictionary<Guid, CitationLink> Links, Dictionary<Guid, Fact> Facts);

    // What a save removes: names, facts and relationships taken out of the tree, and citation links removed on their own.
    private sealed record Removals(IReadOnlyList<Guid> NameIds, HashSet<Guid> Facts, HashSet<Guid> Relationships, IReadOnlyList<Guid> LinkIds);
}