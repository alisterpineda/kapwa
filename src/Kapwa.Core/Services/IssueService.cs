using Kapwa.Core.Issues;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The issues the last check found, read from where it stored them: named, filtered, sorted and paged in memory. A dismissal
// is stored apart from them, and a write on issues passes over any that are no longer listed. Nothing here checks the tree.
public class IssueService(KapwaDbContext db, ReadAudience audience, TreeWriter writer, TreeWrites writes, IssueCheckLoop loop)
{
    // The most issues one write may name.
    private const int MaxKeys = 100;

    private sealed record Named(Issue Issue, UntrustedIssueRecord Record, IReadOnlyList<Guid> PersonIds, IReadOnlyList<string> People);

    private sealed class PageRecord
    {
        public required string Type { get; init; }

        public required Guid Id { get; init; }

        public required bool IsPrivate { get; init; }

        public required string? Title { get; init; }

        public required string? Locator { get; init; }
    }

    public async Task<IssueListResult> ListAsync(Actor actor, IssueListQuery query, CancellationToken ct)
    {
        await audience.ForAsync(actor, ct);

        // Read before the issues, so that a list called current is: a check that ends in between only adds to it.
        DateTimeOffset? checkedAt = loop.CheckedAt;
        bool behind = loop.IsBehind;
        IQueryable<StoredIssue> listed = query.On is { } record ? ShownOn(record) : Listed();
        List<Issue> issues = await ReadAsync(InState(listed, dismissed: query.State == IssueListQuery.Dismissed), ct);
        if (query.Categories is { Count: > 0 } categories)
        {
            issues = [.. issues.Where(i => categories.Contains(IssueKinds.CategoryOf(i.Kind)))];
        }

        if (query.Kinds is { Count: > 0 } kinds)
        {
            issues = [.. issues.Where(i => kinds.Contains(i.Kind))];
        }

        IEnumerable<Named> matching = await NameAsync(issues, ct);
        if (query.Text is not null)
        {
            string wanted = ListRules.NormalizeQuery(query.Text);
            matching = matching.Where(n => n.People.Prepend(n.Record.Title ?? "")
                .Any(text => TextNormalizer.Normalize(text).Contains(wanted, StringComparison.Ordinal)));
        }

        List<Named> sorted = [.. matching
            .OrderBy(n => IssueKinds.OrderOf(n.Issue.Kind))
            .ThenBy(n => TextNormalizer.Normalize(n.Record.Title ?? ""), StringComparer.Ordinal)
            .ThenBy(n => n.Issue.Key, StringComparer.Ordinal)];
        long skip = (long)(query.Page - 1) * query.PageSize;
        List<Named> onPage = skip >= sorted.Count ? [] : [.. sorted.Skip((int)skip).Take(query.PageSize)];

        // Only the page's issues have all their records named.
        Dictionary<IssueRecordView, UntrustedIssueRecord> called = await CalledAsync(onPage.SelectMany(n => n.Issue.Records), ct);
        List<IssueView> page = [.. onPage.Select(n => View(n, called))];
        return new IssueListResult(page, sorted.Count, query.Page, query.PageSize, checkedAt, behind);
    }

    // The open issues, counted without naming them.
    public async Task<IssueCounts> CountAsync(Actor actor, CancellationToken ct)
    {
        await audience.ForAsync(actor, ct);
        string[] privacy = [.. IssueKinds.OfPrivacy];
        var counts = await InState(Listed(), dismissed: false)
            .GroupBy(i => privacy.Contains(i.Kind))
            .Select(g => new { Privacy = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        return new IssueCounts(counts.Sum(c => c.Count), counts.Where(c => c.Privacy).Sum(c => c.Count));
    }

    // Sets the issues aside until the values behind them change. One whose values changed after it was read refuses them
    // all, since nobody has looked at what it says now. Answers how many issues it acted on, as the other two do.
    public Task<int> DismissAsync(Actor actor, IReadOnlyList<ReadIssue?>? read, CancellationToken ct) =>
        ChangeAsync(
            actor,
            read?.Select(r => r?.Fingerprint is null ? null : r.Key).ToList(),
            async (issues, ct) =>
            {
                ILookup<string?, string?> fingerprints = read!.ToLookup(r => r!.Key, r => r!.Fingerprint);
                foreach (Issue issue in issues)
                {
                    if (fingerprints[issue.Key].Any(f => f != issue.Fingerprint))
                    {
                        throw new WriteRejectedException(
                            "issue_changed", "An issue changed after the list was read. Read it again before dismissing it.");
                    }

                    await writes.DismissIssueAsync(issue.Kind, issue.Key, issue.Fingerprint, ct);
                }
            },
            ct);

    public Task<int> RestoreAsync(Actor actor, IReadOnlyList<string?>? keys, CancellationToken ct) =>
        ChangeAsync(
            actor,
            keys,
            async (issues, ct) =>
            {
                foreach (Issue issue in issues)
                {
                    await writes.RestoreIssueAsync(issue.Key, ct);
                }
            },
            ct);

    // Makes private the records the issues are about, each once. One issue that does not offer it refuses them all.
    public Task<int> MakePrivateAsync(Actor actor, IReadOnlyList<string?>? keys, CancellationToken ct) =>
        ChangeAsync(
            actor,
            keys,
            async (issues, ct) =>
            {
                // Making a record private answers only what it shows of the living, so no other issue offers it.
                if (!issues.All(CanMakePrivate))
                {
                    throw new WriteRejectedException(
                        "invalid_value", "Only a privacy issue about a source, citation or research note can be made private.");
                }

                foreach (IssueRecordView record in issues.Select(i => i.Record).Distinct())
                {
                    await writes.SetPrivateAsync(record.Type, record.Id, ct);
                }
            },
            ct);

    // Runs a write on the issues the keys name, read inside its run so that none is acted on whose record the run before it
    // deleted or made private. Answers how many of them were still listed.
    private async Task<int> ChangeAsync(
        Actor actor, IReadOnlyList<string?>? keys, Func<IReadOnlyList<Issue>, CancellationToken, Task> change, CancellationToken ct)
    {
        if (keys is not { Count: > 0 and <= MaxKeys } || keys.Any(k => k is null))
        {
            throw new WriteRejectedException("invalid_value", $"Give from 1 to {MaxKeys} issues.");
        }

        HashSet<string> wanted = [.. keys.OfType<string>()];
        (_, int count) = await writer.RunAsync(
            actor,
            async ct =>
            {
                await audience.ForAsync(actor, ct);
                List<Issue> issues = await ReadAsync(Listed().Where(i => wanted.Contains(i.Key)), ct);
                await change(issues, ct);
                return issues.Count;
            },
            ct);
        return count;
    }

    // The stored issues that still stand. One whose own record has been deleted since the check is left out, and so is a
    // privacy issue whose own record is private now, since a private record never has one.
    private IQueryable<StoredIssue> Listed()
    {
        string[] privacy = [.. IssueKinds.OfPrivacy];
        IQueryable<PageRecord> records = PageRecords();
        return db.StoredIssues.AsNoTracking().Where(i =>
            records.Any(r => r.Type == i.RecordType && r.Id == i.RecordId && (!r.IsPrivate || !privacy.Contains(i.Kind))));
    }

    // Those of the issues that are dismissed, or those that are open. A dismissal holds while the issue keeps the values it
    // had when it was dismissed.
    private IQueryable<StoredIssue> InState(IQueryable<StoredIssue> issues, bool dismissed) =>
        issues.Where(i => db.DismissedIssues.Any(d => d.Key == i.Key && d.Fingerprint == i.Fingerprint) == dismissed);

    // The listed issues that show on the record's page: a privacy issue on the page of the record that exposes someone, and
    // on no other, and a data issue on the page of every person and citation it involves.
    private IQueryable<StoredIssue> ShownOn(IssueRecordView record)
    {
        string[] privacy = [.. IssueKinds.OfPrivacy];
        bool hasData = record.Type is RecordTypes.Person or RecordTypes.Citation;
        return Listed().Where(i => privacy.Contains(i.Kind)
            ? i.RecordType == record.Type && i.RecordId == record.Id
            : hasData && i.Records.Any(r => r.Type == record.Type && r.RecordId == record.Id));
    }

    // Every record an issue can be about, which is each kind of record with a page: what it is called, a citation by its
    // source's title with where in the source it sits beside it, and a person by nothing here, since their name is read
    // with the other people's.
    private IQueryable<PageRecord> PageRecords() => RecordTypes.WithPage.Select(PageRecordsOf).Aggregate((all, more) => all.Concat(more));

    private IQueryable<PageRecord> PageRecordsOf(string type) => type switch
    {
        RecordTypes.Person => db.Persons.Select(p => new PageRecord { Type = type, Id = p.Id, IsPrivate = false, Title = null, Locator = null }),
        RecordTypes.Place => db.Places.Select(p => new PageRecord { Type = type, Id = p.Id, IsPrivate = false, Title = p.Name, Locator = null }),
        RecordTypes.Repository => db.Repositories.Select(r => new PageRecord { Type = type, Id = r.Id, IsPrivate = false, Title = r.Name, Locator = null }),
        RecordTypes.Source => db.Sources.Select(s => new PageRecord { Type = type, Id = s.Id, IsPrivate = s.IsPrivate, Title = s.Title, Locator = null }),
        RecordTypes.Citation => db.Citations.Select(c => new PageRecord
        {
            Type = type,
            Id = c.Id,
            IsPrivate = c.IsPrivate,
            Title = db.Sources.Where(s => s.Id == c.SourceId).Select(s => s.Title).FirstOrDefault(),
            Locator = c.Locator,
        }),
        RecordTypes.ResearchNote => db.ResearchNotes.Select(n => new PageRecord { Type = type, Id = n.Id, IsPrivate = n.IsPrivate, Title = n.Title, Locator = null }),
        _ => throw new InvalidOperationException($"No records are read for the pages of the type {type}."),
    };

    private static async Task<List<Issue>> ReadAsync(IQueryable<StoredIssue> stored, CancellationToken ct) =>
    [
        .. (await stored.Include(i => i.Records).ToListAsync(ct)).Select(row => new Issue(
            row.Key,
            row.Kind,
            row.Fingerprint,
            new IssueRecordView(row.RecordType, row.RecordId),
            [.. row.Records.OrderBy(r => r.Position).Select(r => new IssueRecordView(r.Type, r.RecordId))],
            row.Detail,
            row.FactType,
            row.Date,
            row.OtherDate)),
    ];

    // Each issue with what its own record is called and its people's names, the people in the order of their names, then IDs.
    private async Task<IEnumerable<Named>> NameAsync(List<Issue> issues, CancellationToken ct)
    {
        Dictionary<IssueRecordView, UntrustedIssueRecord> called = await CalledAsync(
            issues.SelectMany(i => i.Records.Where(r => r.Type == RecordTypes.Person).Prepend(i.Record)), ct);
        string NameOf(Guid personId) => called[new(RecordTypes.Person, personId)].Title ?? "";
        return issues.Select(i =>
        {
            Guid[] people =
            [
                .. i.PersonIds
                    .OrderBy(id => TextNormalizer.Normalize(NameOf(id)), StringComparer.Ordinal)
                    .ThenBy(id => id),
            ];
            return new Named(i, called[i.Record], people, [.. people.Select(NameOf)]);
        });
    }

    // What each record is called: a person by their first name, a record with a page by its title and a citation's locator
    // too, an external ID by its value, and a record of any other type by nothing, since it has no name of its own.
    private async Task<Dictionary<IssueRecordView, UntrustedIssueRecord>> CalledAsync(
        IEnumerable<IssueRecordView> records, CancellationToken ct)
    {
        IssueRecordView[] wanted = [.. records.Distinct()];
        Guid[] personIds = [.. wanted.Where(r => r.Type == RecordTypes.Person).Select(r => r.Id)];
        Dictionary<Guid, string?> names = await ReadQueries.FirstNamesAsync(db, personIds, ct);
        Guid[] otherIds = [.. wanted.Where(r => r.Type != RecordTypes.Person).Select(r => r.Id)];
        Dictionary<IssueRecordView, PageRecord> titled = await PageRecords()
            .Where(r => otherIds.Contains(r.Id))
            .ToDictionaryAsync(r => new IssueRecordView(r.Type, r.Id), ct);
        Dictionary<Guid, string> values = await db.ExternalIds.AsNoTracking()
            .Where(e => otherIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.Value, ct);
        return wanted.ToDictionary(r => r, r =>
            r.Type == RecordTypes.Person ? new UntrustedIssueRecord(names.GetValueOrDefault(r.Id), null)
            : titled.GetValueOrDefault(r) is { } found ? new UntrustedIssueRecord(found.Title, found.Locator)
            : r.Type == RecordTypes.ExternalId ? new UntrustedIssueRecord(values.GetValueOrDefault(r.Id), null)
            : new UntrustedIssueRecord(null, null));
    }

    // Whether making the issue's own record private would answer it.
    private static bool CanMakePrivate(Issue issue) =>
        IssueKinds.CategoryOf(issue.Kind) == IssueKinds.Privacy && RecordTypes.CanBePrivate(issue.Record.Type);

    private static IssueView View(Named named, IReadOnlyDictionary<IssueRecordView, UntrustedIssueRecord> called)
    {
        Issue issue = named.Issue;
        return new IssueView(
            issue.Key,
            issue.Fingerprint,
            issue.Kind,
            IssueKinds.CategoryOf(issue.Kind),
            issue.Detail,
            issue.Record,
            issue.Records,
            named.PersonIds,
            issue.FactType,
            issue.Date,
            issue.OtherDate,
            CanMakePrivate(issue),
            new UntrustedIssueText(
                named.Record.Title, named.Record.Locator, named.People, [.. issue.Records.Select(r => called[r])]));
    }
}
