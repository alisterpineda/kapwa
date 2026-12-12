using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core.Conclusions;
using Kapwa.Core.Evidence;
using Kapwa.Core.ExternalIds;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class EvidenceService(TreeWriter writer, TreeWrites writes, KapwaDbContext db, ConclusionService conclusions)
{
    private const string SourceRef = "source";
    private const string CitationRef = "citation";

    public async Task<SourceBundleResult> AddSourceBundleAsync(Actor actor, SourceBundle bundle, CancellationToken ct)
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

        SourceBundleResult? result = null;
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                // Several live sources can share the bundle's title. The one that already holds the citation is the bundle's source,
                // and with no citation found it is the earliest.
                List<Source> titledSources = bundle.Source is { } titled
                    ? await db.Sources.AsNoTracking().Where(s => s.Title == titled.Title).OrderBy(s => s.Id).ToListAsync(ct)
                    : [];

                Citation? found = await FindCitationAsync(citation, ct);
                Source? existingSource = titledSources.FirstOrDefault(s => s.Id == found?.SourceId) ?? titledSources.FirstOrDefault();
                HandEdits edits = new(db);
                if (found is not null && bundle.Source is not null && existingSource?.Id != found.SourceId)
                {
                    // A citation found by a copy's link stays with its source when that source was edited in the browser, whatever title the bundle gives.
                    await edits.LoadAsync(RecordTypes.Source, [found.SourceId], ct);
                    if (edits.Edited(RecordTypes.Source, found.SourceId))
                    {
                        existingSource = await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == found.SourceId, ct) ?? existingSource;
                    }
                }

                Guid? knownSourceId = bundle.SourceId ?? existingSource?.Id;
                if (found is not null && found.SourceId != knownSourceId)
                {
                    throw new WriteRejectedException("citation_exists", "The citation already belongs to a different source.");
                }

                WritePlan plan = new();
                if (found is null)
                {
                    await AddNewBundleAsync(plan, bundle, existingSource, edits, ct);
                }
                else
                {
                    await AddReloadAsync(plan, bundle, found, existingSource, edits, ct);
                }

                await plan.RunAsync(ct);

                Guid citationId = found?.Id
                    ?? (plan.Ids.TryGetValue(CitationRef, out Guid madeId) ? madeId : throw new InvalidOperationException("A bundle for a new citation always creates it."));
                result = await ResultAsync(bundle, null, citationId, found is null, edits, ct);
    
            },
            ct);
        return result! with { BatchId = batchId };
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

            if (name.Person?.ExternalId is { } externalId)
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

    // The live citation with a live copy whose link is one of the bundle's copy links and whose "where in the source" is the bundle's,
    // with both blank counting as equal. Citations hold the link and none holds this place: the load is refused. A bundle with no copy link
    // finds nothing.
    private async Task<Citation?> FindCitationAsync(NewCitation citation, CancellationToken ct)
    {
        List<string> links = (citation.Repositories ?? [])
            .Select(r => r.Url?.Trim())
            .Where(url => !string.IsNullOrEmpty(url))
            .Select(url => url!)
            .Distinct()
            .ToList();
        if (links.Count == 0)
        {
            return null;
        }

        List<Citation> holders = await db.CitationHoldings.AsNoTracking()
            .Where(h => h.Url != null && links.Contains(h.Url.Trim()))
            .Join(db.Citations.AsNoTracking(), h => h.CitationId, c => c.Id, (h, c) => c)
            .Distinct()
            .OrderBy(c => c.Id)
            .ToListAsync(ct);
        if (holders.Count == 0)
        {
            return null;
        }

        string place = citation.Locator?.Trim() ?? string.Empty;
        return holders.FirstOrDefault(c => (c.Locator?.Trim() ?? string.Empty) == place)
            ?? throw new WriteRejectedException(
                "citation_exists",
                $"A citation with a copy at this link is at a different place in the source: \"{holders[0].Locator}\", not \"{citation.Locator}\".");
    }

    // The steps that load a bundle whose citation is not in the tree yet.
    private async Task AddNewBundleAsync(WritePlan plan, SourceBundle bundle, Source? existingSource, HandEdits edits, CancellationToken ct)
    {
        (PlanId sourceReference, Dictionary<RepositoryKey, PlanId> sourceHoldings) = await AddSourceAsync(bundle, existingSource, plan, edits, ct);

        NewCitation citation = bundle.Citation;
        plan.Add(async ct => plan.Ids[CitationRef] = await writes.CreateCitationAsync(sourceReference.Resolve(plan), citation.Locator, citation.Notes, citation.Date, ct));

        PlanId citationReference = new(null, CitationRef);
        await CitationHoldingOperations.AddAsync(db, sourceReference, citationReference, null, citation.Repositories, sourceHoldings, edits, plan, writes, ct);
        Dictionary<string, PlanId?> people = await AddNamesAsync(bundle.Names, citationReference, plan, new Dictionary<int, CitationName>(), edits, ct);
        await AddFactsAndRelationshipsAsync(bundle, citationReference, people, plan, new Dictionary<int, CitationLink>(), new Dictionary<int, CitationLink>(), edits, ct);
    }

    // The steps that bring a citation already in the tree up to the bundle: nothing for what is equal, an update for
    // what differs and a create for a position the tree lacks. What the bundle does not mention is left alone.
    private async Task AddReloadAsync(WritePlan plan, SourceBundle bundle, Citation found, Source? existingSource, HandEdits edits, CancellationToken ct)
    {
        (PlanId sourceReference, Dictionary<RepositoryKey, PlanId> sourceHoldings) = await AddSourceAsync(bundle, existingSource, plan, edits, ct);

        NewCitation citation = bundle.Citation;
        PlanId citationReference = new(found.Id, null);
        bool citationDiffers = found.Locator != citation.Locator || found.Notes != citation.Notes || found.Date != citation.Date;
        await edits.LoadAsync(RecordTypes.Citation, [found.Id], ct);
        if (citationDiffers && edits.Edited(RecordTypes.Citation, found.Id))
        {
            edits.Skip(new SkippedRow(RecordTypes.Citation, found.Id, HandEdits.EditedByHand));
        }
        else if (citationDiffers)
        {
            plan.Add(ct => writes.UpdateCitationAsync(found.Id, citation.Locator, citation.Notes, citation.Date, ct));
        }

        await CitationHoldingOperations.AddAsync(db, sourceReference, citationReference, found.Id, citation.Repositories, sourceHoldings, edits, plan, writes, ct);

        (Dictionary<int, CitationName> nameRows, Dictionary<int, CitationLink> factLinks, Dictionary<int, CitationLink> relationshipLinks) = await StoredCitationRowsAsync(found.Id, withDeleted: true, ct);
        await LoadCitationEditsAsync(edits, nameRows, factLinks, relationshipLinks, ct);
        Dictionary<string, PlanId?> people = await AddNamesAsync(bundle.Names, citationReference, plan, nameRows, edits, ct);
        await AddFactsAndRelationshipsAsync(bundle, citationReference, people, plan, factLinks, relationshipLinks, edits, ct);
    }

    // The live repository with this name, the same one wherever a source is given a repository by name.
    internal static Task<Guid?> FindRepositoryIdAsync(KapwaDbContext db, string name, CancellationToken ct) =>
        db.Repositories.AsNoTracking()
            .Where(r => r.Name == name)
            .OrderBy(r => r.Id)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);

    // The source of a bundle: a new one is created with its holdings, and a live one with the title the bundle gives is updated when its
    // notes or dates differ and given the holdings it lacks, or has a note changed. No holding is removed. A source edited in the browser is left
    // as it is with its holdings, and no repository is made for it. Returns the reference the citation uses, and the holdings the
    // batch makes or updates for the source, by repository.
    private async Task<(PlanId Source, Dictionary<RepositoryKey, PlanId> Holdings)> AddSourceAsync(
        SourceBundle bundle, Source? existingSource, WritePlan plan, HandEdits edits, CancellationToken ct)
    {
        Dictionary<RepositoryKey, PlanId> holdingsByRepository = [];
        if (bundle.Source is not { } source)
        {
            return (new PlanId(bundle.SourceId, null), []);
        }

        if (existingSource is null)
        {
            plan.Add(async ct => plan.Ids[SourceRef] = await writes.CreateSourceAsync(source.Title, source.Notes, source.DateAsWritten, source.Date, ct));
            PlanId created = new(null, SourceRef);
            await HoldingOperations.AddAsync(db, created, source.Holdings, removeMissing: false, plan, writes, ct, holdingsByRepository);
            return (created, holdingsByRepository);
        }

        PlanId existing = new(existingSource.Id, null);
        WritePlan holdingSteps = plan.Detached();
        bool holdingsAdded = await HoldingOperations.AddAsync(db, existing, source.Holdings, removeMissing: false, holdingSteps, writes, ct, holdingsByRepository);
        bool sourceDiffers = existingSource.Notes != source.Notes || existingSource.DateAsWritten != source.DateAsWritten || existingSource.Date != source.Date;
        if (sourceDiffers || holdingsAdded)
        {
            await edits.LoadAsync(RecordTypes.Source, [existingSource.Id], ct);
            if (edits.Edited(RecordTypes.Source, existingSource.Id))
            {
                edits.Skip(new SkippedRow(RecordTypes.Source, existingSource.Id, HandEdits.EditedByHand));
                holdingsByRepository.Clear();
                return (existing, []);
            }

            if (sourceDiffers)
            {
                plan.Add(ct => writes.UpdateSourceAsync(existing.Resolve(plan), source.Title, source.Notes, source.DateAsWritten, source.Date, ct));
            }

            plan.Append(holdingSteps);
        }

        return (existing, holdingsByRepository);
    }

    // One citation name per item, at its position. A name's person is the one its personId gives, else the one that already
    // carries the external ID its person gives, else a new person made in the same batch; two names that give the same
    // external ID share one person.
    // A name already stored at its position keeps the person it is linked to, is updated when its text differs, and is linked
    // when it has no person yet and the bundle gives one.
    // Returns the person each name's ref stands for, null for a name linked to nobody.
    private async Task<Dictionary<string, PlanId?>> AddNamesAsync(
        IReadOnlyList<NewCitationName> names, PlanId citation, WritePlan plan, IReadOnlyDictionary<int, CitationName> stored, HandEdits edits, CancellationToken ct)
    {
        Dictionary<string, PlanId?> namePeople = [];
        Dictionary<(string System, string Value), PlanId> peopleByExternalId = [];
        for (int index = 0; index < names.Count; index++)
        {
            NewCitationName name = names[index];
            stored.TryGetValue(index, out CitationName? row);
            if (row is not null
                && (row.DeletedAt is not null
                    || edits.Edited(RecordTypes.CitationName, row.Id)
                    || edits.Made(RecordTypes.CitationName, row.Id)))
            {
                namePeople[name.Ref] = LeaveNameAlone(name, row, edits);
                continue;
            }

            PlanId? person = row?.PersonId is { } linkedId
                ? new PlanId(linkedId, null)
                : name.PersonId is { } personId ? new PlanId(personId, null) : null;
            if (row?.PersonId is null && name.Person is { } newPerson)
            {
                NewExternalId? externalId = newPerson.ExternalId;
                if (externalId is not null && peopleByExternalId.TryGetValue((externalId.System, externalId.Value), out PlanId seen))
                {
                    person = seen;
                }
                else if (externalId is not null && await ExternalIdService.FindPersonAsync(db, externalId, ct) is { } existingId)
                {
                    person = new PlanId(existingId, null);
                }
                else
                {
                    string personRef = $"person:{index}";
                    conclusions.AddPerson(
                        plan, new NewPerson(newPerson.NameAsWritten, newPerson.Sex, newPerson.LivingStatus, newPerson.NameParts), personRef, $"person-name:{index}");
                    person = new PlanId(null, personRef);
                    if (externalId is not null)
                    {
                        PlanId newPersonId = person.Value;
                        string system = externalId.System;
                        string externalValue = externalId.Value;
                        plan.Add(ct => writes.CreateExternalIdAsync(RecordTypes.Person, newPersonId.Resolve(plan), system, externalValue, ct));
                    }
                }

                if (externalId is not null)
                {
                    peopleByExternalId[(externalId.System, externalId.Value)] = person.Value;
                }
            }

            if (row is null)
            {
                int namePosition = index;
                PlanId? namedPerson = person;
                plan.Add(ct => writes.CreateCitationNameAsync(citation.Resolve(plan), namePosition, name.NameAsWritten, name.Notes, namedPerson?.Resolve(plan), ct));
            }
            else
            {
                Guid rowId = row.Id;
                if (row.NameAsWritten != name.NameAsWritten || row.Notes != name.Notes)
                {
                    plan.Add(ct => writes.UpdateCitationNameAsync(rowId, name.NameAsWritten, name.Notes, ct));
                }

                if (row.PersonId is null && person is { } toLink)
                {
                    plan.Add(ct => writes.LinkCitationNameAsync(rowId, toLink.Resolve(plan), ct));
                }
            }

            namePeople[name.Ref] = person;
        }

        return namePeople;
    }

    // A name deleted, edited or made in the browser gets no update and no link, and the bundle's person for it is ignored: no person is looked up,
    // made or given an external ID. A name made in the browser, or deleted, stands for nobody; an edited one for the person it holds, if any.
    // Returns the person the name's ref stands for.
    private static PlanId? LeaveNameAlone(NewCitationName name, CitationName row, HandEdits edits)
    {
        bool deleted = row.DeletedAt is not null;
        bool made = !deleted && edits.Made(RecordTypes.CitationName, row.Id);
        PlanId? held = !deleted && !made && row.PersonId is { } personId ? new PlanId(personId, null) : null;
        SkippedRow skipped = new(RecordTypes.CitationName, row.Id, deleted ? HandEdits.DeletedByHand : HandEdits.EditedByHand);
        if (held is null)
        {
            edits.NamesForNobody[name.Ref] = skipped;
        }
        else
        {
            edits.NamesKeptAsEdited[name.Ref] = skipped;
        }

        bool wouldChange = deleted || made
            || row.NameAsWritten != name.NameAsWritten || row.Notes != name.Notes
            || (row.PersonId is null && (name.PersonId is not null || name.Person is not null));
        if (wouldChange)
        {
            edits.Skip(skipped);
        }

        return held;
    }

    // What a fact of the bundle is while the bundle is read: one the bundle creates, or an existing one it points at.
    // A pointing item fills blanks in the working values, and the load's plan writes them once.
    private sealed class BundleFact(PlanId target, bool created, FactDetails details)
    {
        public PlanId Target { get; } = target;

        public bool Created { get; } = created;

        public bool Changed { get; set; }

        // Whether the fact was edited in the browser, so a load leaves its values alone.
        public bool Edited { get; init; }

        public string? Type { get; init; }

        public int Order { get; init; }

        public FactDetails Details { get; private set; } = details;

        public List<NewCitationFactParticipant> Participants { get; init; } = [];

        public List<PlanId> People { get; init; } = [];

        public void Restore(FactDetails details, bool changed)
        {
            Details = details;
            Changed = changed;
        }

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

    // The facts and relationships of the bundle, each with a link to the citation. An item whose position already has a link keeps
    // it: the fact or relationship it created is updated where the bundle differs, and one it only cites is left alone beyond
    // filling blanks. An item with no link at its position gets a new one.
    private async Task AddFactsAndRelationshipsAsync(
        SourceBundle bundle,
        PlanId citation,
        Dictionary<string, PlanId?> namePeople,
        WritePlan plan,
        IReadOnlyDictionary<int, CitationLink> factLinks,
        IReadOnlyDictionary<int, CitationLink> relationshipLinks,
        HandEdits edits,
        CancellationToken ct)
    {
        SkippedRow? LinkReason(CitationLink? link) => link switch
        {
            null => null,
            { DeletedAt: not null } => new SkippedRow(RecordTypes.CitationLink, link.Id, HandEdits.DeletedByHand),
            _ when edits.Made(RecordTypes.CitationLink, link.Id) => new SkippedRow(RecordTypes.CitationLink, link.Id, HandEdits.EditedByHand),
            _ => null,
        };

        SkippedRow? NameReason(IEnumerable<string?> names) =>
            names.Select(n => n is not null && edits.NamesForNobody.TryGetValue(n, out SkippedRow? row) ? row : null).FirstOrDefault(row => row is not null);

        // The first of the names that was edited in the browser and still holds a person, who may no longer be the one the citation's stored rows are about.
        SkippedRow? EditedNameReason(IEnumerable<string?> names) =>
            names.Select(n => n is not null && edits.NamesKeptAsEdited.TryGetValue(n, out SkippedRow? row) ? row : null).FirstOrDefault(row => row is not null);

        PlanId PersonOf(string name) =>
            namePeople[name] ?? throw new WriteRejectedException("participant_not_linked", $"The name {name} is not linked to a person.");

        void SkipFact(int index, SkippedRow reason)
        {
            edits.Skip(reason);
            edits.SkippedFacts.Add(index);
        }

        List<BundleFact> bundleFacts = [];
        Dictionary<PlanId, BundleFact> bundleFactsByTarget = [];
        Dictionary<(PlanId Person, string Type), int> highestOrder = [];
        List<(int Position, BundleFact Fact, NewCitationFact Item, bool Created, CitationLink? Link)> factItems = [];
        IReadOnlyList<NewCitationFact> facts = bundle.Facts ?? [];
        for (int index = 0; index < facts.Count; index++)
        {
            NewCitationFact item = facts[index];
            BundleFact bundleFact;
            bool created = item.Type is not null;
            factLinks.TryGetValue(index, out CitationLink? factLink);

            // An item whose stored link was removed or made in the browser, and one about a name that stands for nobody, is
            // skipped whole and keeps its position.
            SkippedRow? skipped = LinkReason(factLink) ?? NameReason((item.Participants ?? []).Select(p => p.Name));
            if (skipped is not null)
            {
                SkipFact(index, skipped);
                continue;
            }

            if (factLink is not null)
            {
                SkippedRow? editedName = EditedNameReason((item.Participants ?? []).Select(p => p.Name));
                BundleFact? storedFact = await StoredBundleFactAsync(factLink, item, index, PersonOf, editedName is not null, bundleFacts, bundleFactsByTarget, edits, ct);
                if (storedFact is null)
                {
                    SkipFact(index, editedName!);
                    continue;
                }

                bundleFact = storedFact;
                ApplyUnlessEdited(bundleFact, edits, () => ApplyGiven(bundleFact, item, factLink.CreatedTarget));
            }
            else if (created)
            {
                List<PlanId> people = item.Participants!.Select(p => PersonOf(p.Name)).ToList();
                if (item.Type == Vocabulary.Marriage && people[0] == people[1])
                {
                    throw new WriteRejectedException("invalid_participants", $"Fact {index} is a marriage, so its two spouses must be different people.");
                }

                int order = item.Order ?? await NextOrderAsync(db, people[0], item.Type!, highestOrder, ct);
                highestOrder[(people[0], item.Type!)] = order;
                bundleFact = new BundleFact(new PlanId(null, FactRef(index)), true, FactDetails.Of(item))
                {
                    Type = item.Type,
                    Order = order,
                    Participants = [.. item.Participants!],
                    People = people,
                };
                bundleFacts.Add(bundleFact);
                bundleFactsByTarget[bundleFact.Target] = bundleFact;
            }
            else
            {
                bundleFact = await ExistingBundleFactAsync(item.FactId!.Value, bundleFacts, bundleFactsByTarget, edits, ct);
                ApplyUnlessEdited(bundleFact, edits, () => FillBlanks(bundleFact, item));
            }

            factItems.Add((index, bundleFact, item, created, factLink));
        }

        foreach (BundleFact bundleFact in bundleFacts)
        {
            if (bundleFact.Created)
            {
                string reference = bundleFact.Target.Key!;
                string type = bundleFact.Type!;
                int order = bundleFact.Order;
                FactDetails details = bundleFact.Details;
                plan.Add(async ct => plan.Ids[reference] = await writes.CreateFactAsync(
                    type, details.Value, details.Date, details.PlaceId, order, details.Notes, ct));
                for (int position = 0; position < bundleFact.Participants.Count; position++)
                {
                    PlanId person = bundleFact.People[position];
                    NewCitationFactParticipant participant = bundleFact.Participants[position];
                    plan.Add(ct => writes.CreateFactParticipantAsync(
                        plan.Ids[reference], person.Resolve(plan), participant.Role, participant.RoleAsWritten, ct));
                }
            }
            else if (bundleFact.Changed)
            {
                PlanId target = bundleFact.Target;
                FactDetails details = bundleFact.Details;
                plan.Add(ct => writes.UpdateFactAsync(target.Resolve(plan), details.Value, details.Date, details.PlaceId, details.Notes, ct));
            }
        }

        List<(int Position, PlanId Target, NewCitationRelationship Item, bool Created, CitationLink? Link)> relationshipItems = [];
        List<(PlanId From, PlanId To, PlanId Target)> relationships = [];
        IReadOnlyList<NewCitationRelationship> bundleRelationships = bundle.Relationships ?? [];
        for (int index = 0; index < bundleRelationships.Count; index++)
        {
            NewCitationRelationship item = bundleRelationships[index];
            relationshipLinks.TryGetValue(index, out CitationLink? relationshipLink);
            SkippedRow? skipped = LinkReason(relationshipLink) ?? NameReason([item.From, item.To]);
            if (skipped is not null)
            {
                edits.Skip(skipped);
                edits.SkippedRelationships.Add(index);
                continue;
            }

            PlanId from = PersonOf(item.From);
            PlanId to = PersonOf(item.To);
            if (from == to)
            {
                throw new WriteRejectedException("invalid_participants", $"Relationship {index} joins one person to themself.");
            }

            if (relationshipLink is not null)
            {
                SkippedRow? editedName = EditedNameReason([item.From, item.To]);
                Relationship? stored = await CheckStoredRelationshipAsync(relationshipLink, item, from, to, editedName is not null, ct);
                if (stored is null)
                {
                    edits.Skip(editedName!);
                    edits.SkippedRelationships.Add(index);
                    continue;
                }

                if (relationshipLink.CreatedTarget)
                {
                    string relationshipType = item.RelationshipType ?? stored.RelationshipType;
                    string? status = item.Status ?? stored.Status;
                    string? notes = item.RelationshipNotes ?? stored.Notes;
                    if (relationshipType != stored.RelationshipType || status != stored.Status || notes != stored.Notes)
                    {
                        await edits.LoadAsync(RecordTypes.Relationship, [stored.Id], ct);
                        if (edits.Edited(RecordTypes.Relationship, stored.Id))
                        {
                            edits.Skip(new SkippedRow(RecordTypes.Relationship, stored.Id, HandEdits.EditedByHand));
                        }
                        else
                        {
                            Guid storedId = stored.Id;
                            plan.Add(ct => writes.UpdateRelationshipAsync(storedId, relationshipType, status, notes, ct));
                        }
                    }
                }

                PlanId storedReference = new(stored.Id, null);
                if (!relationships.Any(r => r.Target == storedReference))
                {
                    relationships.Add((from, to, storedReference));
                }

                relationshipItems.Add((index, storedReference, item, false, relationshipLink));
                continue;
            }

            PlanId? target = relationships
                .Where(r => SamePair(r.From, r.To, from, to))
                .Select(r => (PlanId?)r.Target)
                .FirstOrDefault();
            target ??= await ExistingRelationshipAsync(db, from, to, ct);
            bool created = target is null;
            if (created)
            {
                string relationshipRef = RelationshipRef(index);
                target = new PlanId(null, relationshipRef);
                plan.Add(async ct => plan.Ids[relationshipRef] = await writes.CreateRelationshipAsync(
                    from.Resolve(plan),
                    to.Resolve(plan),
                    item.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                    item.Status ?? Vocabulary.DefaultRelationshipStatus,
                    item.Order ?? 0,
                    item.RelationshipNotes,
                    ct));
                relationships.Add((from, to, target.Value));
            }

            relationshipItems.Add((index, target!.Value, item, created, null));
        }

        foreach ((int position, BundleFact bundleFact, _, bool created, _) in factItems.Where(i => i.Link is null))
        {
            PlanId target = bundleFact.Target;
            plan.Add(ct => writes.CreateCitationLinkAsync(citation.Resolve(plan), position, target.Resolve(plan), null, created, ct));
        }

        foreach ((int position, PlanId target, _, bool created, _) in relationshipItems.Where(i => i.Link is null))
        {
            plan.Add(ct => writes.CreateCitationLinkAsync(citation.Resolve(plan), position, null, target.Resolve(plan), created, ct));
        }
    }

    // Applies what an item gives to a fact's working values. A fact edited in the browser keeps its values: the change is
    // undone, and the fact is listed when the item would have made one.
    private static void ApplyUnlessEdited(BundleFact bundleFact, HandEdits edits, Action apply)
    {
        if (!bundleFact.Edited)
        {
            apply();
            return;
        }

        FactDetails before = bundleFact.Details;
        bool changed = bundleFact.Changed;
        apply();
        bool differs = bundleFact.Details != before;
        bundleFact.Restore(before, changed);
        if (differs)
        {
            edits.Skip(new SkippedRow(RecordTypes.Fact, bundleFact.Target.Id!.Value, HandEdits.EditedByHand));
        }
    }

    // A pointing item fills what the fact leaves blank, a value, a date or a place, and changes nothing else.
    private static void FillBlanks(BundleFact bundleFact, NewCitationFact item)
    {
        FactDetails stored = bundleFact.Details;
        bool fillValue = string.IsNullOrEmpty(stored.Value) && !string.IsNullOrEmpty(item.Value);
        bool fillDate = string.IsNullOrEmpty(stored.Date) && !string.IsNullOrEmpty(item.Date);
        bool fillPlace = stored.PlaceId is null && item.PlaceId is not null;
        bundleFact.Set(new FactDetails(
            fillValue ? item.Value : stored.Value,
            fillDate ? item.Date : stored.Date,
            fillPlace ? item.PlaceId : stored.PlaceId,
            string.IsNullOrEmpty(stored.Notes) && !string.IsNullOrEmpty(item.FactNotes) ? item.FactNotes : stored.Notes));
    }

    // The fact a bundle created updates in the fields the item gives that differ.
    private static void ApplyGiven(BundleFact bundleFact, NewCitationFact item, bool createdByCitation)
    {
        if (!createdByCitation)
        {
            FillBlanks(bundleFact, item);
            return;
        }

        FactDetails stored = bundleFact.Details;
        bundleFact.Set(new FactDetails(
            item.Value ?? stored.Value,
            item.Date ?? stored.Date,
            item.PlaceId ?? stored.PlaceId,
            item.FactNotes ?? stored.Notes));
    }

    // The bundle fact for the fact a stored link cites, once the item is shown to be that fact: the same type and people for a new fact,
    // the same ID for one that points at a fact.
    // Null when the people differ and one of the item's names was linked to its person in the browser: the item is then skipped, not refused.
    private async Task<BundleFact?> StoredBundleFactAsync(
        CitationLink link,
        NewCitationFact item,
        int index,
        Func<string, PlanId> personOf,
        bool aboutAnEditedName,
        List<BundleFact> bundleFacts,
        Dictionary<PlanId, BundleFact> bundleFactsByTarget,
        HandEdits edits,
        CancellationToken ct)
    {
        Guid factId = link.FactId!.Value;
        Fact fact = await db.Facts.AsNoTracking().FirstOrDefaultAsync(f => f.Id == factId, ct)
            ?? throw new WriteRejectedException("fact_mismatch", $"The fact stored at position {index} no longer exists.");
        bool same;
        if (item.Type is not null)
        {
            List<Guid> stored = await db.FactParticipants.AsNoTracking().Where(p => p.FactId == factId).Select(p => p.PersonId).ToListAsync(ct);
            List<Guid?> givenPersonIds = item.Participants!.Select(p => personOf(p.Name).Id).ToList();
            bool samePeople = givenPersonIds.Count == stored.Count
                && givenPersonIds.All(id => id is not null)
                && givenPersonIds.Select(id => id!.Value).Order().SequenceEqual(stored.Order());
            if (item.Type == fact.Type && !samePeople && aboutAnEditedName)
            {
                return null;
            }

            same = item.Type == fact.Type && samePeople;
        }
        else
        {
            same = item.FactId == factId;
        }

        if (!same)
        {
            throw new WriteRejectedException(
                "fact_mismatch",
                $"Fact {index} is not the fact this citation stored at that position. A bundle loaded again keeps its facts in the same order; add new ones at the end.");
        }

        return await ExistingBundleFactAsync(factId, bundleFacts, bundleFactsByTarget, edits, ct);
    }

    // The relationship a stored link cites, once the item is shown to be that relationship: the same parent and the same child.
    // Null when the people differ and one of the item's names was linked to its person in the browser: the item is then skipped, not refused.
    private async Task<Relationship?> CheckStoredRelationshipAsync(
        CitationLink link, NewCitationRelationship item, PlanId from, PlanId to, bool aboutAnEditedName, CancellationToken ct)
    {
        Guid relationshipId = link.RelationshipId!.Value;
        Relationship relationship = await db.Relationships.AsNoTracking().FirstOrDefaultAsync(r => r.Id == relationshipId, ct)
            ?? throw new WriteRejectedException("relationship_mismatch", "The relationship stored at this position no longer exists.");
        bool samePair = SamePair<Guid?>(relationship.FromPersonId, relationship.ToPersonId, from.Id, to.Id);
        if (!samePair && aboutAnEditedName)
        {
            return null;
        }

        if (!samePair)
        {
            throw new WriteRejectedException(
                "relationship_mismatch",
                "A relationship is not the one this citation stored at that position. A bundle loaded again keeps its relationships in the same order; add new ones at the end.");
        }

        return relationship;
    }

    private async Task<BundleFact> ExistingBundleFactAsync(Guid factId, List<BundleFact> bundleFacts, Dictionary<PlanId, BundleFact> bundleFactsByTarget, HandEdits edits, CancellationToken ct)
    {
        PlanId target = new(factId, null);
        if (bundleFactsByTarget.TryGetValue(target, out BundleFact? known))
        {
            return known;
        }

        Fact fact = await db.Facts.AsNoTracking().FirstOrDefaultAsync(f => f.Id == factId, ct)
            ?? throw new WriteRejectedException("record_not_found", $"The fact {factId} does not exist in this tree.");
        await edits.LoadAsync(RecordTypes.Fact, [factId], ct);
        BundleFact bundleFact = new(target, false, FactDetails.Of(fact)) { Type = fact.Type, Edited = edits.Edited(RecordTypes.Fact, factId) };
        bundleFacts.Add(bundleFact);
        bundleFactsByTarget[target] = bundleFact;
        return bundleFact;
    }

    // One more than the highest order among the live facts of the type the person takes part in, counting the bundle's own; 0 when there are none.
    internal static async Task<int> NextOrderAsync(KapwaDbContext db, PlanId person, string type, Dictionary<(PlanId Person, string Type), int> inBundle, CancellationToken ct)
    {
        int? highest = inBundle.TryGetValue((person, type), out int seen) ? seen : null;
        if (person.Id is { } personId)
        {
            int? stored = await db.FactParticipants.AsNoTracking()
                .Where(p => p.PersonId == personId)
                .Join(db.Facts.Where(f => f.Type == type), p => p.FactId, f => f.Id, (p, f) => (int?)f.Order)
                .MaxAsync(ct);
            highest = stored is null ? highest : Math.Max(stored.Value, highest ?? stored.Value);
        }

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

    // One above the highest position any link of the group has on the citation, deleted links included; fact links and relationship links are numbered apart.
    internal static async Task<int> NextLinkPositionAsync(KapwaDbContext db, Guid citationId, bool fact, CancellationToken ct)
    {
        IQueryable<CitationLink> links = db.CitationLinks.IgnoreQueryFilters().Where(l => l.CitationId == citationId);
        links = fact ? links.Where(l => l.FactId != null) : links.Where(l => l.RelationshipId != null);
        return (await links.Select(l => (int?)l.Position).MaxAsync(ct)) + 1 ?? 0;
    }

    // The live relationship from the parent to the child; the lowest order, then the earliest ID.
    // The query states the rule of SamePair in a form the database can run; the two change together.
    internal static async Task<PlanId?> ExistingRelationshipAsync(KapwaDbContext db, PlanId from, PlanId to, CancellationToken ct)
    {
        if (from.Id is not { } fromId || to.Id is not { } toId)
        {
            return null;
        }

        Guid? found = await db.Relationships.AsNoTracking()
            .Where(r => r.FromPersonId == fromId && r.ToPersonId == toId)
            .OrderBy(r => r.Order)
            .ThenBy(r => r.Id)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);
        return found is { } id ? new PlanId(id, null) : null;
    }

    private static string FactRef(int index) => $"fact:{index}";

    private static string RelationshipRef(int index) => $"relationship:{index}";

    // Built from the database, so a re-run sees the persons the names are linked to now. A name or a citation link made in the browser,
    // and an item this load skipped whole, are left out: they appear only under skipped.
    private async Task<SourceBundleResult> ResultAsync(SourceBundle bundle, Guid? batchId, Guid citationId, bool created, HandEdits edits, CancellationToken ct)
    {
        // Read inside the load's run, whose write lock keeps a browser delete from landing between the load's writes and this read.
        Guid sourceId = await db.Citations.AsNoTracking().Where(c => c.Id == citationId).Select(c => (Guid?)c.SourceId).FirstOrDefaultAsync(ct)
            ?? throw new WriteRejectedException("record_not_found", "The citation no longer exists.");
        IReadOnlyList<NewCitationName> names = bundle.Names;
        (Dictionary<int, CitationName> nameRows, Dictionary<int, CitationLink> factLinks, Dictionary<int, CitationLink> relationshipLinks) = await StoredCitationRowsAsync(citationId, withDeleted: false, ct);
        await LoadCitationEditsAsync(edits, nameRows, factLinks, relationshipLinks, ct);
        return new SourceBundleResult(
            batchId,
            sourceId,
            citationId,
            created,
            names.Select((n, index) => (Name: n, Index: index))
                .Where(item => nameRows.TryGetValue(item.Index, out CitationName? row) && !edits.Made(RecordTypes.CitationName, row.Id))
                .Select(item => new CitationNameId(item.Name.Ref, nameRows[item.Index].Id, nameRows[item.Index].PersonId))
                .ToList(),
            Enumerable.Range(0, bundle.Facts?.Count ?? 0)
                .Where(i => factLinks.TryGetValue(i, out CitationLink? link) && !edits.SkippedFacts.Contains(i) && !edits.Made(RecordTypes.CitationLink, link.Id))
                .Select(i => new CitationFactId(factLinks[i].FactId!.Value, factLinks[i].Id, factLinks[i].CreatedTarget))
                .ToList(),
            Enumerable.Range(0, bundle.Relationships?.Count ?? 0)
                .Where(i => relationshipLinks.TryGetValue(i, out CitationLink? link) && !edits.SkippedRelationships.Contains(i) && !edits.Made(RecordTypes.CitationLink, link.Id))
                .Select(i => new CitationRelationshipId(relationshipLinks[i].RelationshipId!.Value, relationshipLinks[i].Id, relationshipLinks[i].CreatedTarget))
                .ToList(),
            edits.Skipped);
    }

    // The audit history of a citation's stored names and citation links, and of the facts and relationships the links point at.
    private static async Task LoadCitationEditsAsync(
        HandEdits edits,
        Dictionary<int, CitationName> nameRows,
        Dictionary<int, CitationLink> factLinks,
        Dictionary<int, CitationLink> relationshipLinks,
        CancellationToken ct)
    {
        List<CitationLink> links = [.. factLinks.Values, .. relationshipLinks.Values];
        await edits.LoadAsync(RecordTypes.CitationName, nameRows.Values.Select(n => n.Id), ct);
        await edits.LoadAsync(RecordTypes.CitationLink, links.Select(l => l.Id), ct);
        await edits.LoadAsync(RecordTypes.Fact, factLinks.Values.Select(l => l.FactId!.Value), ct);
        await edits.LoadAsync(RecordTypes.Relationship, relationshipLinks.Values.Select(l => l.RelationshipId!.Value), ct);
    }

    // A citation's stored names by position, and its citation links by position: those to a fact and those to a relationship are numbered separately.
    // With deleted rows read too, a live row wins a position over a deleted one.
    private async Task<(Dictionary<int, CitationName> Names, Dictionary<int, CitationLink> FactLinks, Dictionary<int, CitationLink> RelationshipLinks)> StoredCitationRowsAsync(
        Guid citationId, bool withDeleted, CancellationToken ct)
    {
        IQueryable<CitationName> nameSet = withDeleted ? db.CitationNames.IgnoreQueryFilters([QueryFilterNames.SoftDelete]) : db.CitationNames;
        IQueryable<CitationLink> linkSet = withDeleted ? db.CitationLinks.IgnoreQueryFilters([QueryFilterNames.SoftDelete]) : db.CitationLinks;
        List<CitationName> names = await nameSet.AsNoTracking().Where(n => n.CitationId == citationId).OrderBy(n => n.DeletedAt != null).ThenBy(n => n.Id).ToListAsync(ct);
        List<CitationLink> links = await linkSet.AsNoTracking().Where(l => l.CitationId == citationId).OrderBy(l => l.DeletedAt != null).ThenBy(l => l.Id).ToListAsync(ct);
        return (
            ByPosition(names, n => n.Position),
            ByPosition(links.Where(l => l.FactId is not null), l => l.Position),
            ByPosition(links.Where(l => l.RelationshipId is not null), l => l.Position));
    }

    // The row at each position: the first of the rows as given, should two share one.
    private static Dictionary<int, T> ByPosition<T>(IEnumerable<T> rows, Func<T, int> position) =>
        rows.GroupBy(position).ToDictionary(g => g.Key, g => g.First());
}