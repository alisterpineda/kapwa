using System.Globalization;

using Kapwa.Core.Dates;
using Kapwa.Core.Lives;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Issues;

// The contradictions, loops and repeats in the tree's data, and the people who may be in it twice. Dates contradict each other
// only when that holds across every day each can mean: a comparison with an open end is never true, and an undated fact
// contradicts nothing. Several births or deaths recorded for one person together cover the earliest to the latest of them.
internal static class DataIssues
{
    private sealed record Dated(Guid FactId, string Type, string Text, DateSpan Span);

    // The births and deaths that bound what else can be true of a person: the one that may be earliest or latest.
    private sealed record Life(Dated? EarliestBirth, Dated? LatestBirth, Dated? EarliestDeath, Dated? LatestDeath);

    public static async Task<List<Issue>> FindAsync(KapwaDbContext db, CancellationToken ct)
    {
        Dictionary<Guid, string> sexes = await db.Persons.AsNoTracking()
            .Select(p => new { p.Id, p.Sex })
            .ToDictionaryAsync(p => p.Id, p => p.Sex, ct);
        Dictionary<Guid, Dated> facts = [];
        foreach (var fact in await db.Facts.AsNoTracking()
            .Where(f => f.Date != null)
            .Select(f => new { f.Id, f.Type, f.Date })
            .ToListAsync(ct))
        {
            if (DateParser.TryParseSpan(fact.Date!, out DateSpan span))
            {
                facts[fact.Id] = new Dated(fact.Id, fact.Type, fact.Date!, span);
            }
        }

        // A fact is a person's own unless they are on it as a parent. In order of ID, so that of two births or deaths that bound a
        // life alike the same one is named on every check.
        var participants = await ReadQueries.OwnFactParticipants(db)
            .Select(p => new { p.FactId, p.PersonId })
            .Distinct()
            .ToListAsync(ct);
        ILookup<Guid, Dated> factsOf = participants
            .Where(p => facts.ContainsKey(p.FactId) && sexes.ContainsKey(p.PersonId))
            .OrderBy(p => p.FactId)
            .ToLookup(p => p.PersonId, p => facts[p.FactId]);

        List<Issue> issues = [];
        Dictionary<Guid, Life> lives = [];
        foreach (IGrouping<Guid, Dated> person in factsOf)
        {
            Life life = LifeOf(person);
            lives[person.Key] = life;
            issues.AddRange(person.Select(f => FactIssue(person.Key, f, life)).OfType<Issue>());
        }

        var relationships = await db.Relationships.AsNoTracking()
            .Where(r => r.Status != Vocabulary.Disproven)
            .Select(r => new { r.Id, r.FromPersonId, r.ToPersonId, r.RelationshipType })
            .ToListAsync(ct);

        // Only a parent by birth has to be older than the child and alive at about the time of the birth.
        foreach (var relationship in relationships.Where(r => r.RelationshipType == Vocabulary.Birth))
        {
            if (lives.GetValueOrDefault(relationship.ToPersonId) is not { EarliestBirth: { } earliest, LatestBirth: { } latest }
                || lives.GetValueOrDefault(relationship.FromPersonId) is not { } parent)
            {
                continue;
            }

            if (parent.EarliestBirth is { } born && born.Span.Earliest >= latest.Span.Latest)
            {
                issues.Add(ParentIssue(IssueKinds.ParentNotOlder, relationship.Id, relationship.FromPersonId, relationship.ToPersonId, born, latest));
            }

            if (parent.LatestDeath is { Span.Latest: { } deathDay } died
                && earliest.Span.Earliest > PersonLives.LastBirthDay(deathDay, sexes[relationship.FromPersonId]))
            {
                issues.Add(ParentIssue(IssueKinds.BornAfterParentDeath, relationship.Id, relationship.FromPersonId, relationship.ToPersonId, earliest, died));
            }
        }

        issues.AddRange(relationships
            .Where(r => sexes.ContainsKey(r.FromPersonId) && sexes.ContainsKey(r.ToPersonId))
            .GroupBy(r => (Parent: r.FromPersonId, Child: r.ToPersonId))
            .Where(g => g.Count() > 1)
            .Select(g => new Issue(
                Issue.KeyOf(IssueKinds.DuplicateRelationship, g.Key.Parent, g.Key.Child),
                IssueKinds.DuplicateRelationship,
                Issue.FingerprintOf([.. g.Select(r => r.Id).Order().Select(id => id.ToString())]),
                PersonRecord(g.Key.Child),
                [
                    PersonRecord(g.Key.Child),
                    PersonRecord(g.Key.Parent),
                    .. g.Select(r => r.Id).Order().Select(id => new RecordRef(RecordTypes.Relationship, id)),
                ])));

        // An ancestor is whoever a walk of the tree would reach, so a loop through a step, foster or guardian parent is none.
        issues.AddRange(ParentLoops
            .Find(relationships
                .Where(r => Lineage.Follows(r.RelationshipType) && sexes.ContainsKey(r.FromPersonId) && sexes.ContainsKey(r.ToPersonId))
                .Select(r => new ParentTie(r.Id, r.FromPersonId, r.ToPersonId)))
            .Select(LoopIssue));

        issues.AddRange(await DuplicateCitationsAsync(db, ct));

        string[] ofCouples = [.. Vocabulary.CoupleFactTypes];
        var coupleFacts = await db.Facts.AsNoTracking()
            .Where(f => ofCouples.Contains(f.Type))
            .Select(f => new { f.Id, f.Type, f.Date })
            .ToDictionaryAsync(f => f.Id, ct);
        ILookup<Guid, Guid> onCoupleFact = participants
            .Where(p => coupleFacts.ContainsKey(p.FactId) && sexes.ContainsKey(p.PersonId))
            .ToLookup(p => p.FactId, p => p.PersonId);

        string[] beginning = [.. Vocabulary.FactTypeDefinitions.Where(d => d.Couple == Vocabulary.CoupleBegins).Select(d => d.Type)];
        issues.AddRange(onCoupleFact
            .Where(fact => beginning.Contains(coupleFacts[fact.Key].Type))
            .SelectMany(fact => PairsOf(fact)
                .Select(pair => (coupleFacts[fact.Key].Type, pair.First, pair.Second, Fact: (Id: fact.Key, coupleFacts[fact.Key].Date))))
            .GroupBy(c => (c.Type, c.First, c.Second), c => c.Fact)
            .Where(couple => couple.Count() > 1 && couple.Any(f => f.Date is null))
            .Select(couple => CoupleIssue(couple.Key.Type, couple.Key.First, couple.Key.Second, [.. couple.OrderBy(f => f.Id)])));

        // Each way of sharing a relative is looked at apart, so that one's parent who is the other's spouse is not shared.
        (Guid Parent, Guid Child)[] ties =
        [
            .. relationships
                .Where(r => sexes.ContainsKey(r.FromPersonId) && sexes.ContainsKey(r.ToPersonId))
                .Select(r => (r.FromPersonId, r.ToPersonId)),
        ];
        IEnumerable<IEnumerable<Guid>> relatives =
        [
            .. ties.ToLookup(t => t.Parent, t => t.Child),
            .. ties.ToLookup(t => t.Child, t => t.Parent),
            .. onCoupleFact
                .SelectMany(fact => fact.SelectMany(person => fact.Where(other => other != person).Select(other => (person, other))))
                .ToLookup(c => c.person, c => c.other),
        ];
        issues.AddRange(await PossibleDuplicatePeopleAsync(db, relatives, lives, ct));

        var externalIds = await db.ExternalIds.AsNoTracking()
            .Select(e => new { e.Id, e.PersonId, e.System, e.Value })
            .ToListAsync(ct);
        issues.AddRange(externalIds
            .Where(e => sexes.ContainsKey(e.PersonId))
            .GroupBy(e => (e.System, e.Value))
            .Where(g => g.Count() > 1)
            .Select(g => SharedExternalIdIssue(
                g.Key.System, g.Key.Value, [.. g.Select(e => e.PersonId).Order()], [.. g.Select(e => e.Id).Order()])));
        return issues;
    }

    // People who carry one external ID, so that one of them may have it wrongly or they may be one person. The issue is about the
    // person with the lowest ID, and only who carries it changes the fingerprint. The key holds a hash of the value, which may be
    // as long as a key.
    private static Issue SharedExternalIdIssue(string system, string value, IReadOnlyList<Guid> people, IReadOnlyList<Guid> externalIds) =>
        new(
            Issue.KeyOf(IssueKinds.SharedExternalId, system, Issue.FingerprintOf(value)),
            IssueKinds.SharedExternalId,
            Issue.FingerprintOf([.. people.Select(id => id.ToString())]),
            PersonRecord(people[0]),
            [.. people.Select(PersonRecord), .. externalIds.Select(id => new RecordRef(RecordTypes.ExternalId, id))],
            Detail: system);

    // The marriages, or the partnerships, of one couple, which may be one recorded more than once when any has no date. The issue
    // is about the person with the lower ID.
    private static Issue CoupleIssue(string type, Guid firstId, Guid secondId, IReadOnlyList<(Guid Id, string? Date)> facts) =>
        new(
            Issue.KeyOf(IssueKinds.DuplicateCoupleFact, type, firstId, secondId),
            IssueKinds.DuplicateCoupleFact,
            Issue.FingerprintOf([.. facts.SelectMany(f => new[] { f.Id.ToString(), f.Date })]),
            PersonRecord(firstId),
            [PersonRecord(firstId), PersonRecord(secondId), .. facts.Select(f => new RecordRef(RecordTypes.Fact, f.Id))],
            FactType: type);

    // People who share a name, ignoring case and accents, and a relative, and whose dates allow that they are one. Each group of
    // relatives holds those who share one person in one way, so only they are compared, and by name. Two people with a possible match
    // between them, open or disproven, are left out, since someone has looked at them already.
    private static async Task<IEnumerable<Issue>> PossibleDuplicatePeopleAsync(
        KapwaDbContext db, IEnumerable<IEnumerable<Guid>> relatives, Dictionary<Guid, Life> lives, CancellationToken ct)
    {
        ILookup<Guid, string> names = (await db.PersonNames.AsNoTracking()
                .Where(n => n.SearchText != "")
                .Select(n => new { n.PersonId, n.SearchText })
                .Distinct()
                .ToListAsync(ct))
            .ToLookup(n => n.PersonId, n => n.SearchText);

        HashSet<(Guid First, Guid Second)> pairs = [];
        foreach (IEnumerable<Guid> group in relatives)
        {
            foreach (IGrouping<string, Guid> named in group
                .Distinct()
                .SelectMany(person => names[person].Select(name => (Name: name, Person: person)))
                .GroupBy(n => n.Name, n => n.Person))
            {
                pairs.UnionWith(PairsOf(named));
            }
        }

        var matched = await db.PossibleMatches.AsNoTracking().Select(m => new { m.FirstPersonId, m.SecondPersonId }).ToListAsync(ct);
        pairs.ExceptWith(matched.Select(m => (m.FirstPersonId, m.SecondPersonId)));

        return pairs
            .Where(p => !CannotBeOne(lives.GetValueOrDefault(p.First), lives.GetValueOrDefault(p.Second)))
            .Select(p => PossibleDuplicateIssue(
                p.First, p.Second, names[p.First].Intersect(names[p.Second]), lives.GetValueOrDefault(p.First), lives.GetValueOrDefault(p.Second)));
    }

    // Each two of the people once, the lower ID first.
    private static IEnumerable<(Guid First, Guid Second)> PairsOf(IEnumerable<Guid> personIds)
    {
        Guid[] people = [.. personIds.Order()];
        return people.SelectMany((first, i) => people.Skip(i + 1).Select(second => (first, second)));
    }

    // Whether two people's births cannot be the same day, or their deaths, or one died before the other was born. A date that is
    // missing or has an open end rules nothing out, as a comparison with it is never true.
    private static bool CannotBeOne(Life? first, Life? second) =>
        Apart(first?.EarliestBirth, first?.LatestBirth, second?.EarliestBirth, second?.LatestBirth)
        || Apart(first?.EarliestDeath, first?.LatestDeath, second?.EarliestDeath, second?.LatestDeath)
        || first?.LatestDeath?.Span.Latest < second?.EarliestBirth?.Span.Earliest
        || second?.LatestDeath?.Span.Latest < first?.EarliestBirth?.Span.Earliest;

    private static bool Apart(Dated? earliest, Dated? latest, Dated? otherEarliest, Dated? otherLatest) =>
        latest?.Span.Latest < otherEarliest?.Span.Earliest || otherLatest?.Span.Latest < earliest?.Span.Earliest;

    // The issue is about the person with the lower ID. The names the two share and the dates of each make the fingerprint, and
    // not the relatives they share.
    private static Issue PossibleDuplicateIssue(Guid firstId, Guid secondId, IEnumerable<string> names, Life? first, Life? second)
    {
        static string?[] Dates(Life? life) =>
            [life?.EarliestBirth?.Text, life?.LatestBirth?.Text, life?.EarliestDeath?.Text, life?.LatestDeath?.Text];

        return new Issue(
            Issue.KeyOf(IssueKinds.PossibleDuplicatePeople, firstId, secondId),
            IssueKinds.PossibleDuplicatePeople,
            Issue.FingerprintOf([.. names.Order(StringComparer.Ordinal), .. Dates(first), .. Dates(second)]),
            PersonRecord(firstId),
            [PersonRecord(firstId), PersonRecord(secondId)]);
    }

    private static async Task<IEnumerable<Issue>> DuplicateCitationsAsync(KapwaDbContext db, CancellationToken ct)
    {
        ILookup<Guid, string> links = (await db.CitationHoldings.AsNoTracking()
                .Where(h => h.Url != null)
                .Select(h => new { h.CitationId, h.Url })
                .ToListAsync(ct))
            .ToLookup(h => h.CitationId, h => h.Url!);
        ILookup<Guid, string> names = (await db.CitationNames.AsNoTracking()
                .Where(n => n.NameAsWritten != null && db.CitationHoldings.Any(h => h.CitationId == n.CitationId && h.Url != null))
                .Select(n => new { n.CitationId, n.NameAsWritten })
                .ToListAsync(ct))
            .ToLookup(n => n.CitationId, n => n.NameAsWritten!);
        Dictionary<Guid, LoadedCitation> citations = (await db.Citations.AsNoTracking()
                .Where(c => db.CitationHoldings.Any(h => h.CitationId == c.Id && h.Url != null))
                .Select(c => new { c.Id, c.Locator })
                .ToListAsync(ct))
            .ToDictionary(c => c.Id, c => new LoadedCitation(c.Id, c.Locator, [.. links[c.Id]], [.. names[c.Id]]));
        return LoadedTwice.Find(citations.Values).Select(p => CitationIssue(citations[p.First], citations[p.Second]));
    }

    // The issue is about the citation with the lower ID. Each citation's values are counted, so that a value moved from one to
    // the other, or from a name to a place, changes the fingerprint.
    private static Issue CitationIssue(LoadedCitation first, LoadedCitation second)
    {
        IEnumerable<string> Values(LoadedCitation citation)
        {
            string[] names = [.. LoadedTwice.ComparedNames(citation.Names)];
            return [LoadedTwice.ComparedPlace(citation.Locator), names.Length.ToString(CultureInfo.InvariantCulture), .. names];
        }

        RecordRef record = new(RecordTypes.Citation, first.Id);
        return new Issue(
            Issue.KeyOf(IssueKinds.DuplicateCitation, first.Id, second.Id),
            IssueKinds.DuplicateCitation,
            Issue.FingerprintOf([.. Values(first), .. Values(second)]),
            record,
            [record, new(RecordTypes.Citation, second.Id)]);
    }

    // The loop is about the person in it with the lowest ID.
    private static Issue LoopIssue(ParentLoop loop) =>
        new(
            Issue.KeyOf(IssueKinds.ParentChildLoop, loop.PersonIds[0]),
            IssueKinds.ParentChildLoop,
            Issue.FingerprintOf([.. loop.RelationshipIds.Select(id => id.ToString())]),
            PersonRecord(loop.PersonIds[0]),
            [
                .. loop.PersonIds.Select(PersonRecord),
                .. loop.RelationshipIds.Select(id => new RecordRef(RecordTypes.Relationship, id)),
            ]);

    private static Life LifeOf(IEnumerable<Dated> facts)
    {
        ILookup<string, Dated> byType = facts.ToLookup(f => f.Type);
        return new Life(
            byType[Vocabulary.Birth].MinBy(f => f.Span.Earliest ?? DateOnly.MinValue),
            byType[Vocabulary.Birth].MaxBy(f => f.Span.Latest ?? DateOnly.MaxValue),
            byType[Vocabulary.Death].MinBy(f => f.Span.Earliest ?? DateOnly.MinValue),
            byType[Vocabulary.Death].MaxBy(f => f.Span.Latest ?? DateOnly.MaxValue));
    }

    // At most one issue for a person's fact. Births are checked against nothing, and a death only against the birth.
    private static Issue? FactIssue(Guid personId, Dated fact, Life life)
    {
        if (fact.Type == Vocabulary.Birth)
        {
            return null;
        }

        (string Kind, Dated Other)? found =
            life.EarliestBirth is { } birth && fact.Span.Latest < birth.Span.Earliest ? (IssueKinds.FactBeforeBirth, birth)
            : fact.Type is not (Vocabulary.Death or Vocabulary.Burial)
                && life.LatestDeath is { } death && fact.Span.Earliest > death.Span.Latest ? (IssueKinds.FactAfterDeath, death)
            : null;
        return found is not { } issue
            ? null
            : new Issue(
                Issue.KeyOf(issue.Kind, fact.FactId, personId),
                issue.Kind,
                Issue.FingerprintOf(fact.Text, issue.Other.Text),
                PersonRecord(personId),
                [PersonRecord(personId), FactRecord(fact), FactRecord(issue.Other)],
                FactType: fact.Type,
                Date: fact.Text,
                OtherDate: issue.Other.Text);
    }

    // Date and other are the facts the two dates come from, which are one fact when the parent and child share it.
    private static Issue ParentIssue(string kind, Guid relationshipId, Guid parentId, Guid childId, Dated date, Dated other) =>
        new(
            Issue.KeyOf(kind, relationshipId),
            kind,
            Issue.FingerprintOf(date.Text, other.Text),
            PersonRecord(childId),
            [
                PersonRecord(childId),
                PersonRecord(parentId),
                new(RecordTypes.Relationship, relationshipId),
                .. new[] { FactRecord(date), FactRecord(other) }.Distinct(),
            ],
            Date: date.Text,
            OtherDate: other.Text);

    private static RecordRef PersonRecord(Guid personId) => new(RecordTypes.Person, personId);

    private static RecordRef FactRecord(Dated fact) => new(RecordTypes.Fact, fact.FactId);
}
