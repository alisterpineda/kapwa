using System.Data;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Core.Issues;

// Checks the whole tree once, brings the stored issues in line with what it finds, and ends the dismissals whose issue is
// gone or changed. Nothing else writes the stored issues.
public sealed class IssueCheck(
    KapwaDbContext db, ReadAudience audience, InstanceSettings settings, TreeWriter writer, TreeWrites writes)
{
    // What the tree holds: the issues to list, and the dismissals of issues it no longer holds with the values dismissed.
    private sealed record Findings(List<Issue> Listed, List<DismissedIssue> Ended);

    // Answers whether the list changed. The tree is read in one transaction that sees a single snapshot and takes no lock, so
    // writes go on while it runs; only ending a dismissal waits its turn among them, after the tree is read. Two checks must
    // not run at once, which is for the caller to see to.
    public async Task<bool> RunAsync(CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        Findings findings = await FindAsync(ct);
        List<StoredIssue> stored = await db.StoredIssues.Include(i => i.Records).ToListAsync(ct);
        await transaction.CommitAsync(ct);

        // First, so that a check that fails here is tried again whole and still answers that the list changed.
        if (findings.Ended.Count > 0)
        {
            await writer.RunAsync(Actor.IssueCheck, ct => writes.EndDismissalsAsync(findings.Ended, ct), ct);
        }

        Dictionary<string, Issue> found = findings.Listed.ToDictionary(i => i.Key);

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
        return await db.SaveChangesAsync(ct) > 0;
    }

    // Nothing leaks while every audience sees living people in full, and no source file or memo does while no masked audience
    // reads them, so none is then listed. What is dismissed is looked for all the same: only a change to the data ends a dismissal,
    // and not the settings that hide its issue.
    private async Task<Findings> FindAsync(CancellationToken ct)
    {
        List<DismissedIssue> dismissed = await db.DismissedIssues.AsNoTracking().OrderBy(d => d.Id).ToListAsync(ct);
        AccessSettings access = await settings.GetAsync<AccessSettings>(ct);
        AudienceSettings[] masked =
            [.. new[] { access.Visitors, access.Viewers }.Where(a => a.Level != AudienceSettings.Visible)];
        bool listsPrivacy = masked.Length > 0;
        bool listsFiles = masked.Any(a => a.SourceFiles);
        bool listsMemos = masked.Any(a => a.Memos);
        bool dismissesPrivacy = dismissed.Any(d => IssueKinds.CategoryOf(d.Kind) == IssueKinds.Privacy);

        List<Issue> data = await DataIssues.FindAsync(db, ct);
        List<Issue> privacy = listsPrivacy || dismissesPrivacy
            ? await PrivacyIssues.FindAsync(db, audience.ShownAsLivingIds(access), listsFiles || dismissesPrivacy, ct)
            : [];

        HashSet<(string Key, string Fingerprint)> standing = [.. data.Concat(privacy).Select(i => (i.Key, i.Fingerprint))];
        return new Findings(
            [
                .. data,
                .. privacy.Where(i => listsPrivacy
                    && (listsFiles || !PrivacyIssues.IsOfSourceFile(i))
                    && (listsMemos || !PrivacyIssues.IsOfMemo(i))),
            ],
            [.. dismissed.Where(d => !standing.Contains((d.Key, d.Fingerprint)))]);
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
