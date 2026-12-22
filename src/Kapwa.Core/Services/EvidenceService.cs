using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core.Evidence;
using Kapwa.Core.ExternalIds;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class EvidenceService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    public async Task<SourceBundleResult> AddCitationAsync(Actor actor, SourceBundle bundle, CancellationToken ct)
    {
        if ((bundle.SourceId is null) == (bundle.Source is null))
        {
            throw new WriteRejectedException("invalid_bundle", "Give exactly one of sourceId and source.");
        }

        if (bundle.Citation is null)
        {
            throw new WriteRejectedException("invalid_bundle", "A bundle needs a citation.");
        }

        if (bundle.Names is null)
        {
            throw new WriteRejectedException("invalid_bundle", "A bundle needs a list of names.");
        }

        ValidateNames(bundle);

        NewCitation citation = bundle.Citation;
        if (bundle.Source is { } newSource)
        {
            TreeWrites.CheckRequiredText(newSource.Title, TextLimits.Short, "A source needs a title.");
            HoldingOperations.Check(newSource.Holdings);
        }

        CitationHoldingOperations.Check(citation.Repositories, allowId: false);
        CitationSaveService.CheckTexts(citation, null);

        (Guid? batchId, SourceBundleResult result) = await writer.RunAsync(
            actor,
            async ct =>
            {
                await RefuseLoadedCopyAsync(citation, ct);
                (Guid citationId, IReadOnlyList<FactOutcome> outcomes) = await AddBundleAsync(bundle, ct);
                return await ResultAsync(bundle, citationId, outcomes, ct);
            },
            ct);
        return result with { BatchId = batchId };
    }


    private static void ValidateNames(SourceBundle bundle)
    {
        if (bundle.Names.Contains(null!))
        {
            throw new WriteRejectedException("invalid_bundle", "A name must not be null.");
        }

        HashSet<string> refs = new(StringComparer.Ordinal);
        foreach (NewCitationName name in bundle.Names)
        {
            CheckRefText(name.Ref, "name");
            AddRef(refs, name.Ref, "name");

            if (name.PersonId is not null && name.Person is not null)
            {
                throw new WriteRejectedException("invalid_name", $"The name {name.Ref} gives both personId and person; give one or neither.");
            }

            if (name.ExternalId is not null && name.PersonId is null)
            {
                throw new WriteRejectedException(
                    "invalid_name", $"The name {name.Ref} gives an externalId without a personId; a new person's external ID goes in person.");
            }

            if ((name.ExternalId ?? name.Person?.ExternalId) is { } externalId)
            {
                TreeWrites.CheckExternalId(externalId.System, externalId.Value);
            }
        }

        ValidateFacts(bundle.Facts, refs);
        ValidateRelationships(bundle.Relationships, refs);
    }

    // The shape of each fact item, before anything is looked up: which of the two forms it is, and that every ref it uses points somewhere.
    private static void ValidateFacts(IReadOnlyList<NewCitationFact>? facts, HashSet<string> nameRefs)
    {
        if (facts is null)
        {
            return;
        }

        if (facts.Contains(null!))
        {
            throw new WriteRejectedException("invalid_bundle", "A fact must not be null.");
        }

        HashSet<Guid> pointedAt = [];
        for (int index = 0; index < facts.Count; index++)
        {
            NewCitationFact fact = facts[index];
            bool pointing = fact.FactId is not null;
            bool described = fact.Type is not null || fact.Participants is not null;
            if (pointing == described)
            {
                throw new WriteRejectedException(
                    "invalid_fact",
                    $"Fact {index} must either describe a new fact with a type and participants, or point at an existing one with factId.");
            }

            if (fact.FactId is { } factId && !pointedAt.Add(factId))
            {
                throw new WriteRejectedException("already_cited", $"Fact {index} points at a fact an earlier item already cites. A citation cites a fact once.");
            }

            if (fact.NewPlace is { } newPlace)
            {
                if (fact.PlaceId is not null)
                {
                    throw new WriteRejectedException("invalid_value", $"Fact {index} gives both placeId and newPlace; give one or neither.");
                }

                PlaceService.CheckPathLength(newPlace.Names);
            }

            if (described)
            {
                ValidateNewFact(fact, index, nameRefs);
            }
        }
    }

    private static void CheckRefText(string? reference, string label)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            throw new WriteRejectedException("invalid_text", $"A {label} ref must not be blank.");
        }

        TreeWrites.CheckText(reference, TextLimits.Short);
    }

    private static void AddRef(HashSet<string> seen, string reference, string label)
    {
        if (!seen.Add(reference))
        {
            throw new WriteRejectedException("duplicate_ref", $"The {label} ref {reference} is used more than once.");
        }
    }

    private static void ValidateNewFact(NewCitationFact fact, int index, HashSet<string> nameRefs)
    {
        TreeWrites.CheckMember(fact.Type ?? string.Empty, Vocabulary.FactTypes, "unknown_type", "The fact type");
        ParticipantRules.RequireList(fact.Participants, $"Fact {index}");
        foreach (NewCitationFactParticipant participant in fact.Participants!)
        {
            if (participant.Name is null || !nameRefs.Contains(participant.Name))
            {
                throw new WriteRejectedException("unknown_ref", $"The name {participant.Name} in fact {index} is not a name of the bundle.");
            }

            TreeWrites.CheckMember(participant.Role ?? string.Empty, Vocabulary.Roles, "unknown_role", "The role");
        }

        ParticipantRules.RequireParticipants(fact.Participants, p => p.Role, p => p.Name, fact.Type!, $"Fact {index}");
    }

    private static void ValidateRelationships(IReadOnlyList<NewCitationRelationship>? relationships, HashSet<string> nameRefs)
    {
        if (relationships is null)
        {
            return;
        }

        if (relationships.Contains(null!))
        {
            throw new WriteRejectedException("invalid_bundle", "A relationship must not be null.");
        }

        HashSet<(string?, string?)> pairs = [];
        foreach (NewCitationRelationship relationship in relationships)
        {
            CheckRelationshipKind(relationship.Kind);
            if (!pairs.Add((relationship.From, relationship.To)))
            {
                throw new WriteRejectedException(
                    "already_cited",
                    $"Two relationships go from {relationship.From} to {relationship.To}. A citation cites a relationship once.");
            }

            foreach (string? name in new[] { relationship.From, relationship.To })
            {
                if (name is null || !nameRefs.Contains(name))
                {
                    throw new WriteRejectedException("unknown_ref", $"The name {name} in a relationship is not a name of the bundle.");
                }
            }
        }
    }

    // A bundle whose copy has the link of a copy a live citation already holds is a load again, and is refused: finding a record again is a read,
    // and the citation named in the refusal is the one to read. A bundle with no copy link finds nothing.
    private async Task RefuseLoadedCopyAsync(NewCitation citation, CancellationToken ct)
    {
        List<string> links = (citation.Repositories ?? [])
            .Where(r => r.Url is not null)
            .Select(r => CitationHoldingOperations.LinkKey(r.Url!))
            .Where(url => url.Length > 0)
            .Distinct()
            .ToList();
        if (links.Count == 0)
        {
            return;
        }

        Guid? holder = await CitationHoldingOperations.AtLinks(db.CitationHoldings.AsNoTracking(), links)
            .Join(db.Citations.AsNoTracking(), h => h.CitationId, c => c.Id, (h, c) => (Guid?)c.Id)
            .OrderBy(id => id)
            .FirstOrDefaultAsync(ct);
        if (holder is { } existing)
        {
            throw new WriteRejectedException("citation_exists", $"A citation with a copy at this link is already loaded: {existing}.");
        }
    }

    // What a fact item did besides its link: the values it filled on an existing fact, and the place its new place put the fact at.
    private sealed record FactOutcome(IReadOnlyList<string> Filled, Guid? NewPlaceId);

    // Loads a bundle: its source, citation, copies, names, facts and relationships. Answers the citation's ID and what each fact item did.
    private async Task<(Guid CitationId, IReadOnlyList<FactOutcome> Outcomes)> AddBundleAsync(SourceBundle bundle, CancellationToken ct)
    {
        (Guid sourceId, Dictionary<RepositoryKey, Guid> sourceHoldings) = await AddSourceAsync(bundle, ct);

        NewCitation citation = bundle.Citation;
        Guid citationId = await writes.CreateCitationAsync(sourceId, CitationSaveService.ValuesOf(citation), ct);
        await writes.SetCitationTranslationsAsync(citationId, CitationSaveService.TranslationsOf(citation), ct);

        await CitationHoldingOperations.AddAsync(db, sourceId, citationId, null, citation.Repositories, sourceHoldings, writes, ct);
        Dictionary<string, Guid?> people = await AddNamesAsync(bundle.Names, citationId, ct);
        return (citationId, await AddFactsAndRelationshipsAsync(bundle, citationId, people, ct));
    }

    // The live repository with this name, the same one wherever a source is given a repository by name.
    internal static Task<Guid?> FindRepositoryIdAsync(KapwaDbContext db, string name, CancellationToken ct) =>
        db.Repositories.AsNoTracking()
            .Where(r => r.Name == name)
            .OrderBy(r => r.Id)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);

    // The source of a bundle: a new one is created with its holdings, and one given by ID is used as it is. A new source is never an
    // existing one with the same title. Returns the source's ID, and the holdings the load made for the source, by repository.
    private async Task<(Guid Source, Dictionary<RepositoryKey, Guid> Holdings)> AddSourceAsync(SourceBundle bundle, CancellationToken ct)
    {
        Dictionary<RepositoryKey, Guid> holdingsByRepository = [];
        if (bundle.Source is not { } source)
        {
            return (bundle.SourceId!.Value, holdingsByRepository);
        }

        Guid created = await writes.CreateSourceAsync(source.Title, source.Notes, source.Date, ct);
        await HoldingOperations.AddAsync(db, created, source.Holdings, removeMissing: false, writes, ct, holdingsByRepository);
        return (created, holdingsByRepository);
    }

    // One citation name per item, at its position. A name's person is the one its personId gives, else the one that already
    // carries the external ID its person gives, else a new person written with it; two names that give the same external ID
    // share one person. An external ID beside a personId is given to that person, unless they carry it already.
    // Returns the person each name's ref stands for, null for a name linked to nobody.
    private async Task<Dictionary<string, Guid?>> AddNamesAsync(IReadOnlyList<NewCitationName> names, Guid citationId, CancellationToken ct)
    {
        Dictionary<string, Guid?> namePeople = [];
        Dictionary<(string System, string Value), Guid> peopleByExternalId = [];
        for (int index = 0; index < names.Count; index++)
        {
            NewCitationName name = names[index];
            Guid? person = name.PersonId;
            if (person is { } linkedId && name.ExternalId is { } given)
            {
                if (await PersonEditService.FindByExternalIdAsync(db, given, ct) != linkedId)
                {
                    await writes.CreateExternalIdAsync(linkedId, given.System, given.Value, ct);
                }

                peopleByExternalId[(given.System, given.Value)] = linkedId;
            }

            if (name.Person is { } newPerson)
            {
                NewExternalId? externalId = newPerson.ExternalId;
                if (externalId is not null && peopleByExternalId.TryGetValue((externalId.System, externalId.Value), out Guid seen))
                {
                    person = seen;
                }
                else if (externalId is not null && await PersonEditService.FindByExternalIdAsync(db, externalId, ct) is { } existingId)
                {
                    person = existingId;
                }
                else
                {
                    Guid madeId = (await PersonEditService.AddPersonAsync(writes, 
                        new NewPerson(newPerson.NameAsWritten, newPerson.Sex, newPerson.NameParts), ct)).PersonId;
                    person = madeId;
                    if (externalId is not null)
                    {
                        await writes.CreateExternalIdAsync(madeId, externalId.System, externalId.Value, ct);
                    }
                }

                if (externalId is not null)
                {
                    peopleByExternalId[(externalId.System, externalId.Value)] = person.Value;
                }
            }

            await writes.CreateCitationNameAsync(citationId, index, name.NameAsWritten, name.Notes, name.Role, person, ct);
            namePeople[name.Ref] = person;
        }

        return namePeople;
    }

    // What a fact of the bundle is while the bundle is read: one the bundle creates, whose ID is set when it is written, or
    // an existing one it points at. A pointing item fills blanks in the working values, and the load writes them once.
    private sealed class BundleFact(Guid? target, bool created, FactDetails details)
    {
        public Guid? Target { get; set; } = target;

        public bool Created { get; } = created;

        public bool Changed { get; private set; }

        public string? Type { get; init; }

        public int Order { get; init; }

        public FactDetails Details { get; private set; } = details;

        public List<NewCitationFactParticipant> Participants { get; init; } = [];

        public List<Guid> People { get; init; } = [];

        public void Set(FactDetails details)
        {
            if (details != Details)
            {
                Details = details;
                Changed = true;
            }
        }
    }

    // What a fact says besides its type and its people.
    private sealed record FactDetails(string? Value, string? Date, Guid? PlaceId, string? Notes = null)
    {
        public static FactDetails Of(NewCitationFact item) => new(item.Value, item.Date, item.PlaceId, item.FactNotes);

        public static FactDetails Of(Fact fact) => new(fact.Value, fact.Date, fact.PlaceId, fact.Notes);
    }

    // The facts and relationships of the bundle, each with a new link to the citation. Every fact item is read, and its order worked
    // out, before any fact is written. Answers what each fact item did, in their order.
    private async Task<IReadOnlyList<FactOutcome>> AddFactsAndRelationshipsAsync(SourceBundle bundle, Guid citationId, Dictionary<string, Guid?> namePeople, CancellationToken ct)
    {
        Guid PersonOf(string name) =>
            namePeople[name] ?? throw new WriteRejectedException("participant_not_linked", $"The name {name} is not linked to a person.");

        List<BundleFact> bundleFacts = [];
        Dictionary<Guid, BundleFact> bundleFactsByTarget = [];
        Dictionary<(Guid Person, string Type), int> highestOrder = [];
        List<(int Position, BundleFact Fact, bool Created)> factItems = [];
        List<FactOutcome> outcomes = [];
        Dictionary<(Guid? Parent, string Name), Guid> newPlaces = [];
        IReadOnlyList<NewCitationFact> facts = bundle.Facts ?? [];
        for (int index = 0; index < facts.Count; index++)
        {
            NewCitationFact item = facts[index];
            BundleFact bundleFact;
            bool created = item.Type is not null;
            if (created)
            {
                List<Guid> people = item.Participants!.Select(p => PersonOf(p.Name)).ToList();
                if (Vocabulary.FactTypeDefinitionOf(item.Type!) is { People: Vocabulary.Pair, Role: var pairRole } && people[0] == people[1])
                {
                    throw new WriteRejectedException(
                        "invalid_participants", $"Fact {index} is {Vocabulary.FactTypeWithArticle(item.Type!)}, so its two {pairRole}s must be different people.");
                }

                int order = item.Order ?? await NextOrderAsync(db, people[0], item.Type!, highestOrder, ct);
                highestOrder[(people[0], item.Type!)] = order;
                Guid? newPlaceId = await NewPlaceAsync(item.NewPlace, newPlaces, ct);
                outcomes.Add(new FactOutcome([], newPlaceId));
                bundleFact = new BundleFact(null, true, FactDetails.Of(item) with { PlaceId = item.PlaceId ?? newPlaceId })
                {
                    Type = item.Type,
                    Order = order,
                    Participants = [.. item.Participants!],
                    People = people,
                };
                bundleFacts.Add(bundleFact);
            }
            else
            {
                bundleFact = await ExistingBundleFactAsync(item.FactId!.Value, bundleFacts, bundleFactsByTarget, ct);
                Guid? newPlaceId = bundleFact.Details.PlaceId is null ? await NewPlaceAsync(item.NewPlace, newPlaces, ct) : null;
                outcomes.Add(new FactOutcome(FillBlanks(bundleFact, FactDetails.Of(item) with { PlaceId = item.PlaceId ?? newPlaceId }), newPlaceId));
            }

            factItems.Add((index, bundleFact, created));
        }

        foreach (BundleFact bundleFact in bundleFacts)
        {
            if (bundleFact.Created)
            {
                FactDetails details = bundleFact.Details;
                Guid factId = await writes.CreateFactAsync(bundleFact.Type!, details.Value, details.Date, details.PlaceId, bundleFact.Order, details.Notes, ct);
                bundleFact.Target = factId;
                for (int position = 0; position < bundleFact.Participants.Count; position++)
                {
                    NewCitationFactParticipant participant = bundleFact.Participants[position];
                    await writes.CreateFactParticipantAsync(factId, bundleFact.People[position], participant.Role, participant.RoleAsWritten, ct);
                }
            }
            else if (bundleFact.Changed)
            {
                FactDetails details = bundleFact.Details;
                await writes.UpdateFactAsync(bundleFact.Target!.Value, details.Value, details.Date, details.PlaceId, details.Notes, ct);
            }
        }

        List<(int Position, Guid Target, bool Created)> relationshipItems = [];
        List<(Guid From, Guid To, Guid Target)> relationships = [];
        IReadOnlyList<NewCitationRelationship> bundleRelationships = bundle.Relationships ?? [];
        for (int index = 0; index < bundleRelationships.Count; index++)
        {
            NewCitationRelationship item = bundleRelationships[index];
            Guid from = PersonOf(item.From);
            Guid to = PersonOf(item.To);
            if (from == to)
            {
                throw new WriteRejectedException("invalid_participants", $"Relationship {index} joins one person to themself.");
            }

            Guid? target = relationships
                .Where(r => SamePair(r.From, r.To, from, to))
                .Select(r => (Guid?)r.Target)
                .FirstOrDefault();
            target ??= await ExistingRelationshipAsync(db, from, to, ct);
            bool created = target is null;
            if (created)
            {
                target = await writes.CreateRelationshipAsync(
                    from,
                    to,
                    item.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                    item.Status,
                    item.Order ?? 0,
                    item.RelationshipNotes,
                    ct);
                relationships.Add((from, to, target.Value));
            }

            relationshipItems.Add((index, target!.Value, created));
        }

        foreach ((int position, BundleFact bundleFact, bool created) in factItems)
        {
            await writes.CreateCitationLinkAsync(citationId, position, bundleFact.Target!.Value, null, created, ct);
        }

        foreach ((int position, Guid target, bool created) in relationshipItems)
        {
            await writes.CreateCitationLinkAsync(citationId, position, null, target, created, ct);
        }

        return outcomes;
    }

    // Creates the places of a path and answers the last one, or null for no path. Items of one bundle that name the same new place under the
    // same parent, ignoring case and accents, share it; a place the tree already holds is never matched.
    private async Task<Guid?> NewPlaceAsync(NewPlacePath? path, Dictionary<(Guid? Parent, string Name), Guid> created, CancellationToken ct)
    {
        if (path is null)
        {
            return null;
        }

        Guid? parent = path.ParentPlaceId;
        foreach (string? listed in path.Names)
        {
            string name = (listed ?? "").Trim();
            (Guid?, string) key = (parent, TextNormalizer.Normalize(name));
            if (!created.TryGetValue(key, out Guid placeId))
            {
                placeId = await writes.CreatePlaceAsync(name, parent, null, ct);
                created[key] = placeId;
            }

            parent = placeId;
        }

        return parent;
    }

    // A pointing item fills what the fact leaves blank, a value, a date, a place or notes, and changes nothing else. Answers what it filled.
    private static List<string> FillBlanks(BundleFact bundleFact, FactDetails given)
    {
        FactDetails stored = bundleFact.Details;
        List<string> filled = [];

        string? Fill(string name, string? held, string? offered)
        {
            if (!string.IsNullOrEmpty(held) || string.IsNullOrEmpty(offered))
            {
                return held;
            }

            filled.Add(name);
            return offered;
        }

        string? value = Fill("value", stored.Value, given.Value);
        string? date = Fill("date", stored.Date, given.Date);
        if (stored.PlaceId is null && given.PlaceId is not null)
        {
            filled.Add("placeId");
        }

        string? notes = Fill("notes", stored.Notes, given.Notes);
        bundleFact.Set(new FactDetails(value, date, stored.PlaceId ?? given.PlaceId, notes));
        return filled;
    }

    private async Task<BundleFact> ExistingBundleFactAsync(Guid factId, List<BundleFact> bundleFacts, Dictionary<Guid, BundleFact> bundleFactsByTarget, CancellationToken ct)
    {
        if (bundleFactsByTarget.TryGetValue(factId, out BundleFact? known))
        {
            return known;
        }

        Fact fact = await db.Facts.AsNoTracking().FirstOrDefaultAsync(f => f.Id == factId, ct)
            ?? throw new WriteRejectedException("record_not_found", $"The fact {factId} does not exist in this tree.");
        BundleFact bundleFact = new(factId, false, FactDetails.Of(fact)) { Type = fact.Type };
        bundleFacts.Add(bundleFact);
        bundleFactsByTarget[factId] = bundleFact;
        return bundleFact;
    }

    // One more than the highest order among the live facts of the type the person takes part in, counting the bundle's own; 0 when there are none.
    internal static async Task<int> NextOrderAsync(KapwaDbContext db, Guid person, string type, Dictionary<(Guid Person, string Type), int> inBundle, CancellationToken ct)
    {
        int? highest = inBundle.TryGetValue((person, type), out int seen) ? seen : null;
        int? stored = await db.FactParticipants.AsNoTracking()
            .Where(p => p.PersonId == person)
            .Join(db.Facts.Where(f => f.Type == type), p => p.FactId, f => f.Id, (p, f) => (int?)f.Order)
            .MaxAsync(ct);
        highest = stored is null ? highest : Math.Max(stored.Value, highest ?? stored.Value);
        return highest is { } value ? value + 1 : 0;
    }

    // Whether two relationships join the same parent to the same child.
    internal static bool SamePair<T>(T from, T to, T otherFrom, T otherTo)
    {
        EqualityComparer<T> equal = EqualityComparer<T>.Default;
        return equal.Equals(from, otherFrom) && equal.Equals(to, otherTo);
    }

    // A relationship given with no kind, or with the kind parent_child, is a parent-child relationship; any other kind is refused.
    internal static void CheckRelationshipKind(string? kind)
    {
        if (kind is not null && kind != Vocabulary.ParentChild)
        {
            throw new WriteRejectedException("invalid_value", "A relationship is a parent and a child. A marriage is a marriage fact.");
        }
    }

    // The position of the next name added to a citation: one above the highest any name of it has, deleted names included.
    internal static async Task<int> NextNamePositionAsync(KapwaDbContext db, Guid citationId, CancellationToken ct) =>
        (await db.CitationNames.IgnoreQueryFilters().Where(e => e.CitationId == citationId).Select(e => (int?)e.Position).MaxAsync(ct)) + 1 ?? 0;

    // One above the highest position any link of the group has on the citation, deleted links included; fact, relationship and association links are numbered apart.
    internal static async Task<int> NextLinkPositionAsync(KapwaDbContext db, Guid citationId, LinkTarget target, CancellationToken ct)
    {
        IQueryable<CitationLink> links = db.CitationLinks.IgnoreQueryFilters().Where(l => l.CitationId == citationId).Where(CitingLinks.OfKind(target));
        return (await links.Select(l => (int?)l.Position).MaxAsync(ct)) + 1 ?? 0;
    }

    // The live relationship from the parent to the child; the lowest order, then the earliest ID.
    // The query states the rule of SamePair in a form the database can run; the two change together.
    internal static Task<Guid?> ExistingRelationshipAsync(KapwaDbContext db, Guid from, Guid to, CancellationToken ct) =>
        db.Relationships.AsNoTracking()
            .Where(r => r.FromPersonId == from && r.ToPersonId == to)
            .OrderBy(r => r.Order)
            .ThenBy(r => r.Id)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);

    // Built from the database inside the load's run, whose write lock keeps a browser delete from landing between the load's writes and this read.
    private async Task<SourceBundleResult> ResultAsync(SourceBundle bundle, Guid citationId, IReadOnlyList<FactOutcome> outcomes, CancellationToken ct)
    {
        Guid sourceId = await db.Citations.AsNoTracking().Where(c => c.Id == citationId).Select(c => (Guid?)c.SourceId).FirstOrDefaultAsync(ct)
            ?? throw new WriteRejectedException("record_not_found", "The citation no longer exists.");
        Dictionary<int, CitationName> nameRows = (await db.CitationNames.AsNoTracking().Where(n => n.CitationId == citationId).ToListAsync(ct))
            .ToDictionary(n => n.Position);
        List<CitationLink> links = await db.CitationLinks.AsNoTracking().Where(l => l.CitationId == citationId).ToListAsync(ct);
        Dictionary<int, CitationLink> factLinks = links.Where(l => l.FactId is not null).ToDictionary(l => l.Position);
        Dictionary<int, CitationLink> relationshipLinks = links.Where(l => l.RelationshipId is not null).ToDictionary(l => l.Position);
        return new SourceBundleResult(
            null,
            sourceId,
            citationId,
            bundle.Names.Select((n, index) => new CitationNameId(n.Ref, nameRows[index].Id, nameRows[index].PersonId)).ToList(),
            Enumerable.Range(0, bundle.Facts?.Count ?? 0)
                .Select(i => new CitationFactId(factLinks[i].FactId!.Value, factLinks[i].Id, factLinks[i].CreatedTarget, outcomes[i].Filled, outcomes[i].NewPlaceId))
                .ToList(),
            Enumerable.Range(0, bundle.Relationships?.Count ?? 0)
                .Select(i => new CitationRelationshipId(relationshipLinks[i].RelationshipId!.Value, relationshipLinks[i].Id, relationshipLinks[i].CreatedTarget))
                .ToList());
    }
}
