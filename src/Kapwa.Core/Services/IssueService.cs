using Kapwa.Core.Issues;
using Kapwa.Core.Reads;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The issues in the tree, worked out from the data on every read: named, filtered, sorted and paged in memory. Only
// dismissals are stored, so a write on issues works them out again inside its run and passes over any that are gone.
public class IssueService(KapwaDbContext db, ReadAudience audience, InstanceSettings settings, TreeWriter writer, TreeWrites writes)
{
    // The most issues one write may name.
    private const int MaxKeys = 100;

    private sealed record Named(Issue Issue, string? Title, string? Locator, IReadOnlyList<Guid> PersonIds, IReadOnlyList<string> People);

    private sealed record Titled(string? Title, string? Locator = null);

    public async Task<IssueListResult> ListAsync(Actor actor, IssueListQuery query, CancellationToken ct)
    {
        await audience.ForAsync(actor, ct);

        List<Issue> issues = await FindAsync(ct);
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
        return new IssueListResult(page, sorted.Count, query.Page, query.PageSize);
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

    // Runs a write on the issues the keys name, worked out inside its run so that none is acted on after it was fixed.
    // Answers how many of them were still issues.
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
                List<Issue> issues = [.. (await FindAsync(ct)).Where(i => wanted.Contains(i.Key))];
                await change(issues, ct);
                return issues.Count;
            },
            ct);
        return count;
    }

    // Every issue the data holds now, dismissed or not.
    private async Task<List<Issue>> FindAsync(CancellationToken ct)
    {
        List<Issue> issues = await DataIssues.FindAsync(db, ct);
        issues.AddRange(await PrivacyIssuesAsync(ct));
        return issues;
    }

    // Nothing leaks while every audience sees living people in full, so nothing is then loaded.
    private async Task<List<Issue>> PrivacyIssuesAsync(CancellationToken ct)
    {
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        AudienceSettings[] masked =
            [.. new[] { access.Visitors, access.Viewers }.Where(a => a.Level != AudienceSettings.Visible)];
        return masked.Length == 0
            ? []
            : await PrivacyIssues.FindAsync(db, audience.ShownAsLivingIds(access), masked.Any(a => a.SourceFiles), ct);
    }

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
        Dictionary<IssueRecordView, Titled> records = await TitlesAsync(issues, names, ct);
        return issues.Select(i =>
        {
            Guid[] people =
            [
                .. i.PersonIds
                    .OrderBy(id => TextNormalizer.Normalize(names.GetValueOrDefault(id) ?? ""), StringComparer.Ordinal)
                    .ThenBy(id => id),
            ];
            Titled? record = records.GetValueOrDefault(i.Record);
            return new Named(i, record?.Title, record?.Locator, people, [.. people.Select(id => names.GetValueOrDefault(id) ?? "")]);
        });
    }

    // What each record is called: a person by their first name, a citation by its source's title, with where in the source
    // it sits beside it.
    private async Task<Dictionary<IssueRecordView, Titled>> TitlesAsync(
        List<Issue> issues, Dictionary<Guid, string?> personNames, CancellationToken ct)
    {
        ILookup<string, Guid> ids = issues.Select(i => i.Record).Distinct().ToLookup(r => r.Type, r => r.Id);
        Dictionary<IssueRecordView, Titled> titles = [];

        async Task AddAsync(string type, Func<Guid[], Task<Dictionary<Guid, Titled>>> read)
        {
            if (!ids.Contains(type))
            {
                return;
            }

            foreach ((Guid id, Titled titled) in await read([.. ids[type]]))
            {
                titles[new IssueRecordView(type, id)] = titled;
            }
        }

        await AddAsync(RecordTypes.Person, wanted => Task.FromResult(wanted.ToDictionary(id => id, id => new Titled(personNames.GetValueOrDefault(id)))));
        await AddAsync(RecordTypes.Place, wanted => db.Places.AsNoTracking()
            .Where(p => wanted.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => new Titled(p.Name), ct));
        await AddAsync(RecordTypes.Repository, wanted => db.Repositories.AsNoTracking()
            .Where(r => wanted.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => new Titled(r.Name), ct));
        await AddAsync(RecordTypes.Source, wanted => db.Sources.AsNoTracking()
            .Where(s => wanted.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => new Titled(s.Title), ct));
        await AddAsync(RecordTypes.Citation, wanted => db.Citations.AsNoTracking()
            .Where(c => wanted.Contains(c.Id))
            .Join(db.Sources.AsNoTracking(), c => c.SourceId, s => s.Id, (c, s) => new { c.Id, s.Title, c.Locator })
            .ToDictionaryAsync(c => c.Id, c => new Titled(c.Title, c.Locator), ct));
        await AddAsync(RecordTypes.ResearchNote, wanted => db.ResearchNotes.AsNoTracking()
            .Where(n => wanted.Contains(n.Id))
            .ToDictionaryAsync(n => n.Id, n => new Titled(n.Title), ct));
        return titles;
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
