using Kapwa.Core.Dates;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Issues;

// The contradictions in the tree's data. One is reported only when it is impossible across every day each date involved can
// mean: a comparison with an open end is never true, and an undated record says nothing. Several births or deaths recorded
// for one person together cover the earliest to the latest of them.
internal static class DataIssues
{
    private sealed record Dated(string Type, string Text, DateSpan Span);

    // The births and deaths that bound what else can be true of a person: the one that may be earliest or latest.
    private sealed record Life(Dated? EarliestBirth, Dated? LatestBirth, Dated? LatestDeath);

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
                facts[fact.Id] = new Dated(fact.Type, fact.Date!, span);
            }
        }

        // A fact is a person's own unless they are on it as a parent. In order of ID, so that of two births or deaths that bound a
        // life alike the same one is named on every check.
        var participants = await ReadQueries.OwnFactParticipants(db)
            .Select(p => new { p.FactId, p.PersonId })
            .Distinct()
            .ToListAsync(ct);
        ILookup<Guid, (Guid FactId, Dated Fact)> factsOf = participants
            .Where(p => facts.ContainsKey(p.FactId) && sexes.ContainsKey(p.PersonId))
            .OrderBy(p => p.FactId)
            .ToLookup(p => p.PersonId, p => (p.FactId, facts[p.FactId]));

        List<Issue> issues = [];
        Dictionary<Guid, Life> lives = [];
        foreach (IGrouping<Guid, (Guid FactId, Dated Fact)> person in factsOf)
        {
            Life life = LifeOf(person.Select(f => f.Fact));
            lives[person.Key] = life;
            issues.AddRange(person.Select(f => FactIssue(person.Key, f.FactId, f.Fact, life)).OfType<Issue>());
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
                issues.Add(ParentIssue(IssueKinds.ParentNotOlder, relationship.Id, relationship.FromPersonId, relationship.ToPersonId, born.Text, latest.Text));
            }

            if (parent.LatestDeath is { } died
                && earliest.Span.Earliest > LastBirthDay(died.Span.Latest, sexes[relationship.FromPersonId]))
            {
                issues.Add(ParentIssue(IssueKinds.BornAfterParentDeath, relationship.Id, relationship.FromPersonId, relationship.ToPersonId, earliest.Text, died.Text));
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
                [PersonRecord(g.Key.Child), PersonRecord(g.Key.Parent)])));
        return issues;
    }

    private static Life LifeOf(IEnumerable<Dated> facts)
    {
        ILookup<string, Dated> byType = facts.ToLookup(f => f.Type);
        return new Life(
            byType[Vocabulary.Birth].MinBy(f => f.Span.Earliest ?? DateOnly.MinValue),
            byType[Vocabulary.Birth].MaxBy(f => f.Span.Latest ?? DateOnly.MaxValue),
            byType[Vocabulary.Death].MaxBy(f => f.Span.Latest ?? DateOnly.MaxValue));
    }

    // At most one issue for a person's fact. Births are checked against nothing, and a death only against the birth.
    private static Issue? FactIssue(Guid personId, Guid factId, Dated fact, Life life)
    {
        if (fact.Type == Vocabulary.Birth)
        {
            return null;
        }

        (string Kind, string OtherDate)? found =
            life.EarliestBirth is { } birth && fact.Span.Latest < birth.Span.Earliest ? (IssueKinds.FactBeforeBirth, birth.Text)
            : fact.Type is not (Vocabulary.Death or Vocabulary.Burial)
                && life.LatestDeath is { } death && fact.Span.Earliest > death.Span.Latest ? (IssueKinds.FactAfterDeath, death.Text)
            : null;
        return found is not { } issue
            ? null
            : new Issue(
                Issue.KeyOf(issue.Kind, factId, personId),
                issue.Kind,
                Issue.FingerprintOf(fact.Text, issue.OtherDate),
                PersonRecord(personId),
                [PersonRecord(personId)],
                FactType: fact.Type,
                Date: fact.Text,
                OtherDate: issue.OtherDate);
    }

    // The last day a child can be born to a parent who died by the day given: that day for a mother, a year later otherwise.
    private static DateOnly? LastBirthDay(DateOnly? death, string parentSex) =>
        death is not { } day || parentSex == Vocabulary.Female ? death
        : DateParser.AddYears(day, 1);

    private static Issue ParentIssue(string kind, Guid relationshipId, Guid parentId, Guid childId, string date, string otherDate) =>
        new(
            Issue.KeyOf(kind, relationshipId),
            kind,
            Issue.FingerprintOf(date, otherDate),
            PersonRecord(childId),
            [PersonRecord(childId), PersonRecord(parentId)],
            Date: date,
            OtherDate: otherDate);

    private static IssueRecordView PersonRecord(Guid personId) => new(RecordTypes.Person, personId);
}
