using System.Data;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Settings;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Core.Issues;

// Checks the whole tree once and brings the stored issues in line with what it finds. Nothing else writes them.
public sealed class IssueCheck(KapwaDbContext db, ReadAudience audience, InstanceSettings settings)
{
    // Answers whether the list changed. The tree is read and the differences saved in one transaction that sees a single
    // snapshot, so writes go on while it runs. It takes no lock: two checks must not run at once, which is for the caller to see to.
    public async Task<bool> RunAsync(CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        Dictionary<string, Issue> found = (await FindAsync(ct)).ToDictionary(i => i.Key);
        List<StoredIssue> stored = await db.StoredIssues.Include(i => i.Records).ToListAsync(ct);

        foreach (StoredIssue row in stored)
        {
            if (!found.Remove(row.Key, out Issue? issue))
            {
                db.Remove(row);
                continue;
            }

            StoredIssue now = Stored(issue, row.Id);
            if (!SameRecords(row, now))
            {
                db.RemoveRange(row.Records.ToList());
                db.AddRange(now.Records);
            }

            db.Entry(row).CurrentValues.SetValues(now);
        }

        db.AddRange(found.Values.Select(issue => Stored(issue, Guid.CreateVersion7())));
        int written = await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return written > 0;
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

    private static StoredIssue Stored(Issue issue, Guid id) => new()
    {
        Id = id,
        Key = issue.Key,
        Kind = issue.Kind,
        Fingerprint = issue.Fingerprint,
        RecordType = issue.Record.Type,
        RecordId = issue.Record.Id,
        Detail = issue.Detail,
        FactType = issue.FactType,
        Date = issue.Date,
        OtherDate = issue.OtherDate,
        Records =
        [
            .. issue.Records.Select((record, position) =>
                new StoredIssueRecord { IssueId = id, Position = position, Type = record.Type, RecordId = record.Id }),
        ],
    };

    private static bool SameRecords(StoredIssue row, StoredIssue now) =>
        row.Records.OrderBy(r => r.Position).Select(r => (r.Type, r.RecordId))
            .SequenceEqual(now.Records.Select(r => (r.Type, r.RecordId)));
}
