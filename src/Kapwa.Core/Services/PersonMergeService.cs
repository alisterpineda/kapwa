using System.Data;
using System.Text.Json;

using Kapwa.Core.Dates;
using Kapwa.Core.Issues;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Core.Services;

// Works out what merging one person into another does. Throughout, "the person" is the one merged and removed and "into" the one
// who stays.
public class PersonMergeService(TreeWriter writer, TreeWrites writes, KapwaDbContext db, PersonService persons, PersonEditService edits)
{
    // The types one person has once, whose preferred fact a merge chooses: birth first, then in the vocabulary's order.
    private static readonly string[] ChosenFactTypes =
    [
        .. Vocabulary.FactTypeDefinitions
            .Where(d => d.Once && d.People == Vocabulary.Each)
            .Select(d => d.Type)
            .OrderBy(type => type != Vocabulary.Birth),
    ];

    // The words a choice is given in: the value of the person merged, that of the one kept and, for notes, the two joined.
    private const string ChoosePerson = "person";
    private const string ChooseInto = "into";
    private const string ChooseBoth = "both";

    private const string NoSuchPersonMessage = "The person does not exist.";

    // Reads the merge and both people from one snapshot, so the fingerprint is of what the answer shows. Writes nothing.
    public async Task<PersonMergePreview> PreviewAsync(Actor actor, Guid personId, Guid intoPersonId, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        MergePlan plan = await PlanAsync(personId, intoPersonId, ct);
        PersonView person = await persons.GetAsync(actor, personId, ct) ?? throw NoSuchPerson();
        PersonView into = await persons.GetAsync(actor, intoPersonId, ct) ?? throw NoSuchPerson();
        await transaction.CommitAsync(ct);

        return new PersonMergePreview(person, into, plan.Fingerprint, plan.Differences, plan.Ties, plan.CitationIdsNamingBoth, plan.Moved, plan.Combined);
    }

    // Merges the person in one write run, which holds the lock on tree writes, so what is worked out here is what is written. The
    // fingerprint is the preview's: nothing is written when the two no longer read as they did then.
    public async Task MergeAsync(Actor actor, Guid personId, PersonMerge merge, CancellationToken ct)
    {
        if (merge is null)
        {
            throw new WriteRejectedException("invalid_value", "A merge is required.");
        }

        await writer.RunAsync(
            actor,
            async ct =>
            {
                MergePlan plan = await PlanAsync(personId, merge.IntoPersonId, ct);
                if (plan.Fingerprint != merge.Fingerprint)
                {
                    throw new WriteRejectedException(
                        "merge_changed", "One of these people changed since the comparison was loaded. Check it again before merging.");
                }

                PersonMergeChoices choices = merge.Choices ?? new PersonMergeChoices();
                CheckChoices(choices, plan.Differences);
                await RemoveTiesAsync(plan.Ties, ct);
                await CombineRepeatsAsync(plan, ct);
                await MoveAsync(plan, ct);
                await KeepSexAndNotesAsync(plan, choices, ct);
                await KeepPhotoAsync(plan, choices, ct);
                await KeepNameOrderAsync(actor, plan, choices, ct);
                await KeepFactOrderAsync(actor, plan, choices, ct);
                await writes.MergePersonAsync(plan.Person.Id, plan.Into.Id, ct);
            },
            ct);
    }

    private async Task RemoveTiesAsync(PersonMergeTies ties, CancellationToken ct)
    {
        foreach ((LinkTarget target, IReadOnlyList<Guid> ids) in new[]
        {
            (LinkTarget.Relationship, ties.RelationshipIds),
            (LinkTarget.Fact, ties.FactIds),
            (LinkTarget.Association, ties.AssociationIds),
        })
        {
            foreach (Guid id in ids)
            {
                await CitingLinks.DeleteTargetAsync(writes, db, target, id, ct);
            }
        }

        foreach (Guid id in ties.PossibleMatchIds)
        {
            await writes.DeleteAsync(RecordTypes.PossibleMatch, id, ct);
        }
    }

    // Folds the merged person's row of each repeat into the kept person's, which takes the notes of both and every citation and
    // memo link, and removes it.
    private async Task CombineRepeatsAsync(MergePlan plan, CancellationToken ct)
    {
        foreach ((Fact fact, Fact kept) in plan.Facts.Repeats)
        {
            if (MergedNotes.Join(kept.Notes, fact.Notes) is var notes && notes != kept.Notes)
            {
                await writes.UpdateFactAsync(kept.Id, kept.Value, kept.Fields, kept.Date, kept.PlaceId, notes, ct);
            }

            await FoldLinksAsync(plan, LinkTarget.Fact, fact.Id, kept.Id, ct);
        }

        foreach ((Relationship relationship, Relationship kept) in plan.Relationships.Repeats)
        {
            if (MergedNotes.Join(kept.Notes, relationship.Notes) is var notes && notes != kept.Notes)
            {
                await writes.UpdateRelationshipAsync(kept.Id, kept.RelationshipType, kept.Status, notes, ct);
            }

            await FoldLinksAsync(plan, LinkTarget.Relationship, relationship.Id, kept.Id, ct);
        }

        foreach ((Association association, Association kept) in plan.Associations.Repeats)
        {
            if (MergedNotes.Join(kept.Notes, association.Notes) is var notes && notes != kept.Notes)
            {
                await writes.UpdateAssociationAsync(kept.Id, kept.Role, notes, ct);
            }

            await FoldLinksAsync(plan, LinkTarget.Association, association.Id, kept.Id, ct);
        }

        // The kept person's match keeps its status.
        foreach ((PossibleMatch match, PossibleMatch kept) in plan.PossibleMatches.Repeats)
        {
            await writes.DeleteAsync(RecordTypes.PossibleMatch, match.Id, ct);
            if (MergedNotes.Join(kept.Notes, match.Notes) is var notes && notes != kept.Notes)
            {
                await writes.UpdatePossibleMatchAsync(kept.Id, kept.Status, notes, ct);
            }
        }
    }

    // Moves a record's citation links and memo links to the record kept, leaving those whose citation or memo the record
    // kept has already, and deletes the record with what is left on it.
    private async Task FoldLinksAsync(MergePlan plan, LinkTarget target, Guid fromId, Guid keptId, CancellationToken ct)
    {
        (Guid? factId, Guid? relationshipId, Guid? associationId) = CitingLinks.IdsOf(target, keptId);
        HashSet<Guid> citations = [.. plan.CitationLinks.Where(l => CitingLinks.TargetOf(l, target) == keptId).Select(l => l.CitationId)];
        foreach (CitationLink link in plan.CitationLinks.Where(l => CitingLinks.TargetOf(l, target) == fromId && !citations.Contains(l.CitationId)))
        {
            await writes.MoveCitationLinkAsync(link.Id, factId, relationshipId, associationId, ct);
        }

        // Associations have no memo links.
        if (target != LinkTarget.Association)
        {
            bool On(MemoLink link, Guid id) => (target == LinkTarget.Fact ? link.FactId : link.RelationshipId) == id;
            HashSet<Guid> memos = [.. plan.RowMemoLinks.Where(l => On(l, keptId)).Select(l => l.MemoId)];
            foreach (MemoLink link in plan.RowMemoLinks.Where(l => On(l, fromId) && !memos.Contains(l.MemoId)))
            {
                await writes.MoveMemoLinkAsync(link.Id, new MemoTarget(FactId: factId, RelationshipId: relationshipId), ct);
            }
        }

        await CitingLinks.DeleteTargetAsync(writes, db, target, fromId, ct);
    }

    // Puts everything on the person who is merged onto the one kept.
    private async Task MoveAsync(MergePlan plan, CancellationToken ct)
    {
        Guid personId = plan.Person.Id;
        Guid intoId = plan.Into.Id;
        Guid Merged(Guid id) => id == personId ? intoId : id;

        HashSet<Guid> movingFacts = [.. plan.Facts.Moving.Select(f => f.Id)];
        foreach (FactParticipant participant in plan.FactParticipants.Where(p => movingFacts.Contains(p.FactId)))
        {
            await writes.MoveFactParticipantAsync(participant.Id, intoId, ct);
        }

        // The tree draws the first of a child's parents, so the kept person's own stay ahead of those that come with the merge.
        int? lastAsChild = plan.Relationships.Into.Where(r => r.ToPersonId == intoId).Max(r => (int?)r.Order);
        int nextAsChild = lastAsChild + 1 ?? 0;
        foreach (Relationship relationship in plan.Relationships.Moving)
        {
            int order = lastAsChild is not null && relationship.ToPersonId == personId ? nextAsChild++ : relationship.Order;
            await writes.MoveRelationshipAsync(relationship.Id, Merged(relationship.FromPersonId), Merged(relationship.ToPersonId), order, ct);
        }

        foreach (Association association in plan.Associations.Moving)
        {
            await writes.MoveAssociationAsync(association.Id, Merged(association.FromPersonId), Merged(association.ToPersonId), ct);
        }

        foreach (PossibleMatch match in plan.PossibleMatches.Moving)
        {
            await writes.MovePossibleMatchAsync(match.Id, Merged(match.FirstPersonId), Merged(match.SecondPersonId), ct);
        }

        foreach ((PersonName name, _) in plan.Names.Repeats)
        {
            await PersonEditService.DeleteNameRecordsAsync(writes, db, name.Id, ct);
        }

        int nextName = plan.Names.Into.Max(n => (int?)n.Order) + 1 ?? 0;
        foreach (PersonName name in plan.Names.Moving)
        {
            await writes.MovePersonNameAsync(name.Id, intoId, nextName++, ct);
        }

        foreach ((ExternalId externalId, _) in plan.ExternalIds.Repeats)
        {
            await writes.DeleteAsync(RecordTypes.ExternalId, externalId.Id, ct);
        }

        foreach (ExternalId externalId in plan.ExternalIds.Moving)
        {
            await writes.MoveExternalIdAsync(externalId.Id, intoId, ct);
        }

        foreach (CitationName citationName in plan.CitationNames)
        {
            await writes.MoveCitationNameAsync(citationName.Id, intoId, ct);
        }

        foreach ((MemoLink link, _) in plan.MemoLinks.Repeats)
        {
            await writes.DeleteAsync(RecordTypes.MemoLink, link.Id, ct);
        }

        foreach (MemoLink link in plan.MemoLinks.Moving)
        {
            await writes.MoveMemoLinkAsync(link.Id, new MemoTarget(PersonId: intoId), ct);
        }
    }

    // A choice for a field that does not differ is passed over, but every one given must be a choice.
    private static void CheckChoices(PersonMergeChoices choices, PersonMergeDifferences differences)
    {
        string[] either = [ChoosePerson, ChooseInto];
        TreeWrites.CheckOptionalMember(choices.Sex, either, "invalid_value", "The choice of sex");
        TreeWrites.CheckOptionalMember(choices.Photo, either, "invalid_value", "The choice of photo");
        TreeWrites.CheckOptionalMember(choices.Name, either, "invalid_value", "The choice of name");
        TreeWrites.CheckOptionalMember(choices.Notes, [.. either, ChooseBoth], "invalid_value", "The choice of notes");

        if (choices.PersonFactTypes?.Any(type => !differences.Facts.Any(f => f.Type == type)) == true)
        {
            throw new WriteRejectedException("invalid_value", "A fact type to prefer must be one whose preferred fact differs between the two.");
        }
    }

    // The kept person takes the other's sex when it is chosen or theirs is unknown, and the notes of both unless one is chosen.
    private async Task KeepSexAndNotesAsync(MergePlan plan, PersonMergeChoices choices, CancellationToken ct)
    {
        Person person = plan.Person;
        Person into = plan.Into;
        bool choseSex = plan.Differences.Sex && choices.Sex == ChoosePerson;
        string sex = choseSex || into.Sex == Vocabulary.Unknown ? person.Sex : into.Sex;
        string? chosen = plan.Differences.Notes ? choices.Notes : null;
        string? notes = chosen switch
        {
            ChoosePerson => person.Notes,
            ChooseInto => into.Notes,
            _ => MergedNotes.Join(into.Notes, person.Notes),
        };
        if (notes?.Length > TextLimits.Notes)
        {
            throw new WriteRejectedException(
                "invalid_text", $"The two people's notes together are over {TextLimits.Notes} characters; keep one of them.");
        }

        if (sex != into.Sex || notes != into.Notes)
        {
            await writes.UpdatePersonAsync(into.Id, sex, notes, ct);
        }
    }

    private async Task KeepPhotoAsync(MergePlan plan, PersonMergeChoices choices, CancellationToken ct)
    {
        Person person = plan.Person;
        bool chosen = plan.Differences.Photo && choices.Photo == ChoosePerson;
        if (person.PhotoKey is null || (plan.Into.PhotoKey is not null && !chosen))
        {
            return;
        }

        PhotoFrameView? frame = person is { PhotoFrameLeft: { } left, PhotoFrameTop: { } top, PhotoFrameWidth: { } width, PhotoFrameHeight: { } height }
            ? new PhotoFrameView(left, top, width, height)
            : null;
        await writes.SetPersonPhotoAsync(plan.Into.Id, person.PhotoKey, person.PhotoFromMediaId, person.PhotoFromCitationImageId, frame, ct);
    }

    // The kept person's names are first already, so only a choice of the other's preferred name reorders them.
    private async Task KeepNameOrderAsync(Actor actor, MergePlan plan, PersonMergeChoices choices, CancellationToken ct)
    {
        if (!plan.Differences.Name || choices.Name != ChoosePerson)
        {
            return;
        }

        // A name the kept person had already was dropped, so theirs stands for it.
        Guid preferred = plan.Names.Person[0].Id;
        Guid first = plan.Names.Repeats.Where(r => r.Person.Id == preferred).Select(r => r.Into.Id).DefaultIfEmpty(preferred).First();
        List<Guid> nameIds = await db.PersonNames.AsNoTracking()
            .Where(n => n.PersonId == plan.Into.Id)
            .OrderBy(n => n.Order)
            .ThenBy(n => n.Id)
            .Select(n => n.Id)
            .ToListAsync(ct);
        await edits.OrderNamesAsync(actor, plan.Into.Id, [first, .. nameIds.Where(id => id != first)], ct);
    }

    // Where both had facts of one type about each of them alone, the kept person's come first and then the other's, with the
    // other's preferred one ahead of them all when it is chosen. Facts about a couple keep their order, which the other spouse shares.
    private async Task KeepFactOrderAsync(Actor actor, MergePlan plan, PersonMergeChoices choices, CancellationToken ct)
    {
        Dictionary<Guid, Guid> combined = plan.Facts.Repeats.ToDictionary(r => r.Person.Id, r => r.Into.Id);
        foreach (IGrouping<string, Fact> kept in plan.IntoOwnFacts.GroupBy(f => f.Type))
        {
            List<Fact> others = [.. plan.OwnFacts.Where(f => f.Type == kept.Key)];
            if (others.Count == 0 || Vocabulary.FactTypeDefinitionOf(kept.Key)?.People != Vocabulary.Each)
            {
                continue;
            }

            List<Guid> factIds = [.. kept.Select(f => f.Id), .. others.Where(f => !combined.ContainsKey(f.Id)).Select(f => f.Id)];
            if (choices.PersonFactTypes?.Contains(kept.Key) == true)
            {
                // A fact that was combined is now the kept person's row.
                Guid first = combined.GetValueOrDefault(others[0].Id, others[0].Id);
                factIds.Remove(first);
                factIds.Insert(0, first);
            }

            await edits.OrderFactsAsync(actor, plan.Into.Id, factIds, ct);
        }
    }

    // The whole merge, worked out from both people's rows as they are stored. It begins no transaction, so it reads inside
    // whatever one the caller holds.
    private async Task<MergePlan> PlanAsync(Guid personId, Guid intoPersonId, CancellationToken ct)
    {
        if (personId == intoPersonId)
        {
            throw new WriteRejectedException("invalid_merge", "A person cannot be merged into themselves.");
        }

        Person person = await LivePersonAsync(personId, ct);
        Person into = await LivePersonAsync(intoPersonId, ct);
        Guid[] both = [personId, intoPersonId];

        List<PersonName> names = InOrder(await db.PersonNames.AsNoTracking().Where(n => both.Contains(n.PersonId)).ToListAsync(ct), n => n.Order);
        Guid[] nameIds = [.. names.Select(n => n.Id)];
        ILookup<Guid, NamePart> parts = (await db.NameParts.AsNoTracking()
                .Where(p => nameIds.Contains(p.PersonNameId))
                .OrderBy(p => p.Position)
                .ThenBy(p => p.Id)
                .ToListAsync(ct))
            .ToLookup(p => p.PersonNameId);
        List<Fact> facts = InOrder(await ReadQueries.FactsOf(db, both).ToListAsync(ct), f => f.Order);
        Guid[] factIds = [.. facts.Select(f => f.Id)];
        List<FactParticipant> participants = await db.FactParticipants.AsNoTracking().Where(p => factIds.Contains(p.FactId)).ToListAsync(ct);
        ILookup<Guid, FactParticipant> participantsOfFact = participants.ToLookup(p => p.FactId);
        List<Relationship> relationships = InOrder(await ReadQueries.RelationshipsOf(db, both).ToListAsync(ct), r => r.Order);
        List<Association> associations = InOrder(
            await db.Associations.AsNoTracking().Where(a => both.Contains(a.FromPersonId) || both.Contains(a.ToPersonId)).ToListAsync(ct),
            a => a.Order);
        List<PossibleMatch> possibleMatches = await db.PossibleMatches.AsNoTracking()
            .Where(m => both.Contains(m.FirstPersonId) || both.Contains(m.SecondPersonId))
            .OrderBy(m => m.Id)
            .ToListAsync(ct);
        List<ExternalId> externalIds = await db.ExternalIds.AsNoTracking().Where(e => both.Contains(e.PersonId)).OrderBy(e => e.Id).ToListAsync(ct);
        List<CitationName> citationNames = await db.CitationNames.AsNoTracking()
            .Where(n => n.PersonId != null && both.Contains(n.PersonId.Value))
            .OrderBy(n => n.Id)
            .ToListAsync(ct);
        List<MemoLink> memoLinks = await db.MemoLinks.AsNoTracking()
            .Where(l => l.PersonId != null && both.Contains(l.PersonId.Value))
            .OrderBy(l => l.Id)
            .ToListAsync(ct);

        // The ties between the two come out first: they are removed, so they are no one's repeat and no one's preferred fact.
        HashSet<Guid> tiedFacts = [.. facts.Where(f => participantsOfFact[f.Id].Select(p => p.PersonId).Where(both.Contains).Distinct().Count() == 2).Select(f => f.Id)];
        bool Ties(Guid from, Guid to) => from != to && both.Contains(from) && both.Contains(to);
        PersonMergeTies ties = new(
            [.. relationships.Where(r => Ties(r.FromPersonId, r.ToPersonId)).Select(r => r.Id)],
            [.. facts.Where(f => tiedFacts.Contains(f.Id)).Select(f => f.Id)],
            [.. associations.Where(a => Ties(a.FromPersonId, a.ToPersonId)).Select(a => a.Id)],
            [.. possibleMatches.Where(m => Ties(m.FirstPersonId, m.SecondPersonId)).Select(m => m.Id)]);

        List<Fact> FactsWith(Guid id) => [.. facts.Where(f => !tiedFacts.Contains(f.Id) && participantsOfFact[f.Id].Any(p => p.PersonId == id))];
        List<Fact> OwnFactsOf(Guid id) =>
            [.. FactsWith(id).Where(f => !participantsOfFact[f.Id].Any(p => p.PersonId == id && p.Role == Vocabulary.Parent))];
        List<Relationship> RelationshipsWith(Guid id) =>
            [.. relationships.Where(r => !ties.RelationshipIds.Contains(r.Id) && (r.FromPersonId == id || r.ToPersonId == id))];
        List<Association> AssociationsWith(Guid id) =>
            [.. associations.Where(a => !ties.AssociationIds.Contains(a.Id) && (a.FromPersonId == id || a.ToPersonId == id))];

        List<PossibleMatch> PossibleMatchesWith(Guid id) =>
            [.. possibleMatches.Where(m => !ties.PossibleMatchIds.Contains(m.Id) && (m.FirstPersonId == id || m.SecondPersonId == id))];

        // A row's values with the person read as the one they are merged into, so two rows that would be the same have one key.
        Guid Merged(Guid id) => id == personId ? intoPersonId : id;
        string FactKey(Fact f) => JsonSerializer.Serialize(new object?[]
        {
            f.Type,
            Blank(f.Value),
            FactTypeFields.Of(Blank(f.Fields?.MilitaryForce), Blank(f.Fields?.Unit), Blank(f.Fields?.Rank)),
            DateKey(f),
            f.PlaceId,
            participantsOfFact[f.Id]
                .Select(p => JsonSerializer.Serialize(new object?[] { Merged(p.PersonId), p.Role, p.RoleAsWritten }))
                .Order(StringComparer.Ordinal),
        });

        MergeRows<Fact> factRows = PairedOnce(FactsWith(personId), FactsWith(intoPersonId), FactKey, f => f.Notes);
        MergeRows<Relationship> relationshipRows = PairedOnce(
            RelationshipsWith(personId),
            RelationshipsWith(intoPersonId),
            r => JsonSerializer.Serialize(new object?[] { Merged(r.FromPersonId), Merged(r.ToPersonId), r.RelationshipType, r.Status }),
            r => r.Notes);
        MergeRows<Association> associationRows = PairedOnce(
            AssociationsWith(personId),
            AssociationsWith(intoPersonId),
            a => JsonSerializer.Serialize(new object?[] { Merged(a.FromPersonId), Merged(a.ToPersonId), a.Role }),
            a => a.Notes);

        // Two people have one match between them, so whoever both may be is a repeat whatever the two matches say.
        Guid ThirdOf(PossibleMatch match) => both.Contains(match.FirstPersonId) ? match.SecondPersonId : match.FirstPersonId;
        MergeRows<PossibleMatch> possibleMatchRows = AlreadyThere(
            PossibleMatchesWith(personId), PossibleMatchesWith(intoPersonId), (a, b) => ThirdOf(a) == ThirdOf(b));

        // The links of a tie are removed with it and those of a repeat move, so a link added to either since the preview changes the merge.
        Guid[] endingFactIds = [.. ties.FactIds, .. factRows.Repeats.SelectMany(r => new[] { r.Person.Id, r.Into.Id })];
        Guid[] endingRelationshipIds = [.. ties.RelationshipIds, .. relationshipRows.Repeats.SelectMany(r => new[] { r.Person.Id, r.Into.Id })];
        Guid[] endingAssociationIds = [.. ties.AssociationIds, .. associationRows.Repeats.SelectMany(r => new[] { r.Person.Id, r.Into.Id })];
        List<CitationLink> citationLinks = await db.CitationLinks.AsNoTracking()
            .Where(l => (l.FactId != null && endingFactIds.Contains(l.FactId.Value))
                || (l.RelationshipId != null && endingRelationshipIds.Contains(l.RelationshipId.Value))
                || (l.AssociationId != null && endingAssociationIds.Contains(l.AssociationId.Value)))
            .ToListAsync(ct);
        List<MemoLink> rowMemoLinks = await db.MemoLinks.AsNoTracking()
            .Where(l => (l.FactId != null && endingFactIds.Contains(l.FactId.Value))
                || (l.RelationshipId != null && endingRelationshipIds.Contains(l.RelationshipId.Value)))
            .ToListAsync(ct);

        bool SameName(PersonName a, PersonName b) =>
            a.NameAsWritten == b.NameAsWritten && a.Type == b.Type
            && parts[a.Id].Select(p => (p.Type, p.Value)).SequenceEqual(parts[b.Id].Select(p => (p.Type, p.Value)));
        MergeRows<PersonName> nameRows = AlreadyThere(
            [.. names.Where(n => n.PersonId == personId)], [.. names.Where(n => n.PersonId == intoPersonId)], SameName);
        MergeRows<ExternalId> externalIdRows = AlreadyThere(
            [.. externalIds.Where(e => e.PersonId == personId)],
            [.. externalIds.Where(e => e.PersonId == intoPersonId)],
            (a, b) => a.System == b.System && a.Value == b.Value);
        MergeRows<MemoLink> memoLinkRows = AlreadyThere(
            [.. memoLinks.Where(l => l.PersonId == personId)],
            [.. memoLinks.Where(l => l.PersonId == intoPersonId)],
            (a, b) => a.MemoId == b.MemoId);

        List<CitationName> personCitationNames = [.. citationNames.Where(n => n.PersonId == personId)];
        List<Guid> namingBoth =
        [
            .. personCitationNames.Select(n => n.CitationId)
                .Intersect(citationNames.Where(n => n.PersonId == intoPersonId).Select(n => n.CitationId))
                .Order(),
        ];

        List<Fact> ownFacts = OwnFactsOf(personId);
        List<Fact> intoOwnFacts = OwnFactsOf(intoPersonId);

        List<PersonMergeFactChoice> factChoices = [];
        foreach (string type in ChosenFactTypes)
        {
            if (ownFacts.FirstOrDefault(f => f.Type == type) is { } fact
                && intoOwnFacts.FirstOrDefault(f => f.Type == type) is { } kept
                && !factRows.Repeats.Any(r => r.Person.Id == fact.Id && r.Into.Id == kept.Id))
            {
                factChoices.Add(new PersonMergeFactChoice(type, fact.Id, kept.Id));
            }
        }

        PersonMergeDifferences differences = new(
            person.Sex != Vocabulary.Unknown && into.Sex != Vocabulary.Unknown && person.Sex != into.Sex,
            person.PhotoKey is not null && into.PhotoKey is not null && person.PhotoKey != into.PhotoKey,
            nameRows.Person.Count > 0 && nameRows.Into.Count > 0 && !SameName(nameRows.Person[0], nameRows.Into[0]),
            Blank(person.Notes) is not null && Blank(into.Notes) is not null && person.Notes != into.Notes,
            factChoices);

        PersonMergeMoves moved = new(
            factRows.Moving.Count,
            relationshipRows.Moving.Count,
            associationRows.Moving.Count,
            possibleMatchRows.Moving.Count,
            nameRows.Moving.Count,
            externalIdRows.Moving.Count,
            personCitationNames.Select(n => n.CitationId).Distinct().Count(),
            memoLinkRows.Moving.Count);

        TreeRecord[] read =
        [
            person, into, .. names, .. facts, .. participants, .. relationships, .. associations, .. possibleMatches, .. externalIds, .. citationNames,
            .. memoLinks, .. citationLinks, .. rowMemoLinks,
        ];
        string fingerprint = Issue.FingerprintOf(
            [.. read.Select(r => $"{RecordTypes.For(r.GetType())}:{r.Id}:{r.Version}").Order(StringComparer.Ordinal)]);

        return new MergePlan(
            Person: person,
            Into: into,
            Ties: ties,
            Facts: factRows,
            Relationships: relationshipRows,
            Associations: associationRows,
            PossibleMatches: possibleMatchRows,
            Names: nameRows,
            ExternalIds: externalIdRows,
            MemoLinks: memoLinkRows,
            FactParticipants: [.. participants.Where(p => p.PersonId == personId && !tiedFacts.Contains(p.FactId))],
            OwnFacts: ownFacts,
            IntoOwnFacts: intoOwnFacts,
            CitationNames: personCitationNames,
            CitationLinks: citationLinks,
            RowMemoLinks: rowMemoLinks,
            Differences: differences,
            CitationIdsNamingBoth: namingBoth,
            Moved: moved,
            Combined: new PersonMergeCombined(
                factRows.Repeats.Count, relationshipRows.Repeats.Count, associationRows.Repeats.Count, possibleMatchRows.Repeats.Count),
            Fingerprint: fingerprint);
    }

    // The person, who must be there; a merged one is refused with the person to use instead.
    private async Task<Person> LivePersonAsync(Guid personId, CancellationToken ct)
    {
        await writes.RequirePersonAsync(personId, NoSuchPersonMessage, ct);
        return await db.Persons.AsNoTracking().SingleAsync(p => p.Id == personId, ct);
    }

    private static WriteRejectedException NoSuchPerson() => new("record_not_found", NoSuchPersonMessage);

    private static List<T> InOrder<T>(IEnumerable<T> rows, Func<T, int> order)
        where T : TreeRecord => [.. rows.OrderBy(order).ThenBy(r => r.Id)];

    // Pairs the rows one to one: each of the kept person's, in order, takes the first of the other's, in order, that has its key
    // and is not taken yet. Two rows whose joined notes would be too long to store are no pair.
    private static MergeRows<T> PairedOnce<T>(IReadOnlyList<T> person, IReadOnlyList<T> into, Func<T, string> keyOf, Func<T, string?> notes)
        where T : TreeRecord
    {
        List<(T Row, string Key)> unpaired = [.. person.Select(row => (row, keyOf(row)))];
        List<(T Person, T Into)> repeats = [];
        foreach (T kept in into)
        {
            string key = keyOf(kept);
            int found = unpaired.FindIndex(r => r.Key == key && !(MergedNotes.Join(notes(kept), notes(r.Row))?.Length > TextLimits.Notes));
            if (found >= 0)
            {
                repeats.Add((unpaired[found].Row, kept));
                unpaired.RemoveAt(found);
            }
        }

        return new MergeRows<T>(person, into, repeats);
    }

    // Pairs each of the person's rows with the first of the kept person's that is the same, which may stand for several.
    private static MergeRows<T> AlreadyThere<T>(IReadOnlyList<T> person, IReadOnlyList<T> into, Func<T, T, bool> same)
        where T : TreeRecord =>
        new(
            person,
            into,
            [.. person.SelectMany(row => into.Where(kept => same(row, kept)).Take(1), (row, kept) => (row, kept))]);

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    // The days a fact's date writes and how it is qualified, in whichever format; null when the fact has no date. Not the days it
    // can mean: those have an open end for "before" and "after", which would make "bef 1890" and "bef Dec 1890" one date.
    private static string? DateKey(Fact fact) =>
        Blank(fact.Date) is not { } date ? null
        : DateParser.TryParseWrittenDays(date, out DateSpan days) ? $"{fact.DateQualifier}:{days.Earliest:O}:{days.Latest:O}"
        : date;

    // One kind of row on the two people, the ties left out: the merged person's, the kept person's, and the pairs of one of each
    // that are the same once the two are one. Rows with an order are in it.
    private sealed record MergeRows<T>(IReadOnlyList<T> Person, IReadOnlyList<T> Into, IReadOnlyList<(T Person, T Into)> Repeats)
        where T : TreeRecord
    {
        // The merged person's rows that the kept person has no equal of.
        public IReadOnlyList<T> Moving { get; } = [.. Person.ExceptBy(Repeats.Select(r => r.Person.Id), row => row.Id)];
    }

    private sealed record MergePlan(
        Person Person,
        Person Into,
        PersonMergeTies Ties,
        MergeRows<Fact> Facts,
        MergeRows<Relationship> Relationships,
        MergeRows<Association> Associations,
        MergeRows<PossibleMatch> PossibleMatches,
        MergeRows<PersonName> Names,
        MergeRows<ExternalId> ExternalIds,
        MergeRows<MemoLink> MemoLinks,
        // The merged person's rows on their facts.
        IReadOnlyList<FactParticipant> FactParticipants,
        // The facts that are each person's own, in order.
        IReadOnlyList<Fact> OwnFacts,
        IReadOnlyList<Fact> IntoOwnFacts,
        IReadOnlyList<CitationName> CitationNames,
        // The links of every tie and of both rows of every repeat.
        IReadOnlyList<CitationLink> CitationLinks,
        IReadOnlyList<MemoLink> RowMemoLinks,
        PersonMergeDifferences Differences,
        IReadOnlyList<Guid> CitationIdsNamingBoth,
        PersonMergeMoves Moved,
        PersonMergeCombined Combined,
        string Fingerprint);
}

public sealed record PersonMerge(Guid IntoPersonId, string Fingerprint, PersonMergeChoices? Choices = null);

// Each is person, into or, for notes, both. PersonFactTypes are the fact types whose preferred fact is the merged person's.
public sealed record PersonMergeChoices(
    string? Sex = null, string? Photo = null, string? Name = null, string? Notes = null, IReadOnlyList<string>? PersonFactTypes = null);
