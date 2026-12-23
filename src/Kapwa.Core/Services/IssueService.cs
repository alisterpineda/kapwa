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

    private sealed record Named(Issue Issue, string? Title, string? Locator, IReadOnlyList<Guid> PersonIds, IReadOnlyList<string> People);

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
        List<Issue> issues = await ReadAsync(Listed(), ct);
        Dictionary<string, string> dismissals = await db.DismissedIssues.AsNoTracking()
            .ToDictionaryAsync(d => d.Key, d => d.Fingerprint, ct);
        bool dismissed = query.State == IssueListQuery.Dismissed;
        issues = [.. issues.Where(i => (dismissals.GetValueOrDefault(i.Key) == i.Fingerprint) == dismissed)];
        if (query.Kinds is { Count: > 0 } kinds)
        {
            issues = [.. issues.Where(i => kinds.Contains(i.Kind))];
        }

        IEnumerable<Named> matching = await NameAsync(issues, ct);
        if (query.Text is not null)
        {
            string wanted = ListRules.NormalizeQuery(query.Text);
            matching = matching.Where(n => n.People.Prepend(n.Title ?? "")
                .Any(text => TextNormalizer.Normalize(text).Contains(wanted, StringComparison.Ordinal)));
        }

        List<Named> sorted = [.. matching
            .OrderBy(n => IssueKinds.OrderOf(n.Issue.Kind))
            .ThenBy(n => TextNormalizer.Normalize(n.Title ?? ""), StringComparer.Ordinal)
            .ThenBy(n => n.Issue.Key, StringComparer.Ordinal)];
        long skip = (long)(query.Page - 1) * query.PageSize;
        List<IssueView> page = skip >= sorted.Count ? [] : [.. sorted.Skip((int)skip).Take(query.PageSize).Select(View)];
        return new IssueListResult(page, sorted.Count, query.Page, query.PageSize, checkedAt, behind);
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

    // Makes private the records the issues are about, each once. One record that cannot be private refuses them all.
    public Task<int> MakePrivateAsync(Actor actor, IReadOnlyList<string?>? keys, CancellationToken ct) =>
        ChangeAsync(
            actor,
            keys,
            async (issues, ct) =>
            {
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

    // Every record an issue can be about, which is each kind of record with a page: what it is called, a citation by its
    // source's title with where in the source it sits beside it, and a person by nothing here, since their name is read
    // with the other people's.
    private IQueryable<PageRecord> PageRecords() =>
        db.Persons.Select(p => new PageRecord { Type = RecordTypes.Person, Id = p.Id, IsPrivate = false, Title = null, Locator = null })
            .Concat(db.Places.Select(p => new PageRecord { Type = RecordTypes.Place, Id = p.Id, IsPrivate = false, Title = p.Name, Locator = null }))
            .Concat(db.Repositories.Select(r => new PageRecord { Type = RecordTypes.Repository, Id = r.Id, IsPrivate = false, Title = r.Name, Locator = null }))
            .Concat(db.Sources.Select(s => new PageRecord { Type = RecordTypes.Source, Id = s.Id, IsPrivate = s.IsPrivate, Title = s.Title, Locator = null }))
            .Concat(db.Citations.Select(c => new PageRecord
            {
                Type = RecordTypes.Citation,
                Id = c.Id,
                IsPrivate = c.IsPrivate,
                Title = db.Sources.Where(s => s.Id == c.SourceId).Select(s => s.Title).FirstOrDefault(),
                Locator = c.Locator,
            }))
            .Concat(db.ResearchNotes.Select(n => new PageRecord { Type = RecordTypes.ResearchNote, Id = n.Id, IsPrivate = n.IsPrivate, Title = n.Title, Locator = null }));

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

    // Each issue with its record's title and its people's names, the people in the order of their names, then IDs.
    private async Task<IEnumerable<Named>> NameAsync(List<Issue> issues, CancellationToken ct)
    {
        Guid[] personIds =
        [
            .. issues.SelectMany(i => i.PersonIds)
                .Concat(issues.Where(i => i.Record.Type == RecordTypes.Person).Select(i => i.Record.Id))
                .Distinct(),
        ];
        Dictionary<Guid, string?> names = await ReadQueries.FirstNamesAsync(db, personIds, ct);
        Guid[] recordIds = [.. issues.Select(i => i.Record.Id).Distinct()];
        Dictionary<IssueRecordView, PageRecord> records = await PageRecords()
            .Where(r => recordIds.Contains(r.Id))
            .ToDictionaryAsync(r => new IssueRecordView(r.Type, r.Id), ct);
        return issues.Select(i =>
        {
            Guid[] people =
            [
                .. i.PersonIds
                    .OrderBy(id => TextNormalizer.Normalize(names.GetValueOrDefault(id) ?? ""), StringComparer.Ordinal)
                    .ThenBy(id => id),
            ];
            PageRecord? record = records.GetValueOrDefault(i.Record);
            string? title = i.Record.Type == RecordTypes.Person ? names.GetValueOrDefault(i.Record.Id) : record?.Title;
            return new Named(i, title, record?.Locator, people, [.. people.Select(id => names.GetValueOrDefault(id) ?? "")]);
        });
    }

    private static IssueView View(Named named)
    {
        Issue issue = named.Issue;
        return new IssueView(
            issue.Key,
            issue.Fingerprint,
            issue.Kind,
            IssueKinds.CategoryOf(issue.Kind),
            issue.Detail,
            issue.Record,
            named.PersonIds,
            issue.FactType,
            issue.Date,
            issue.OtherDate,
            CanMakePrivate: RecordTypes.CanBePrivate(issue.Record.Type),
            new UntrustedIssueText(named.Title, named.Locator, named.People));
    }
}
