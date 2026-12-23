using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    // Records that the issue with this key is set aside while its values have this fingerprint. A key has one live row, which
    // takes the new fingerprint; one that already has it is left alone.
    public async Task DismissIssueAsync(string kind, string key, string fingerprint, CancellationToken ct)
    {
        RequireRun();

        DismissedIssue? stored = await db.DismissedIssues.SingleOrDefaultAsync(d => d.Key == key, ct);
        if (stored is null)
        {
            db.DismissedIssues.Add(new DismissedIssue { CreatedAt = clock.GetUtcNow(), Kind = kind, Key = key, Fingerprint = fingerprint });
        }
        else if (stored.Fingerprint != fingerprint)
        {
            stored.Fingerprint = fingerprint;
            MarkUpdated(stored);
        }

        await db.SaveChangesAsync(ct);
    }

    // Takes back a dismissal. A key that has none is left as it is.
    public async Task RestoreIssueAsync(string key, CancellationToken ct)
    {
        RequireRun();

        await DeleteRowsAsync<DismissedIssue>(d => d.Key == key, ct);
    }

    // Ends dismissals whose issue is gone or changed. One that was changed or taken back since it was read is left as it is.
    public async Task EndDismissalsAsync(IReadOnlyList<DismissedIssue> read, CancellationToken ct)
    {
        RequireRun();

        foreach (DismissedIssue dismissal in read)
        {
            await DeleteRowsAsync<DismissedIssue>(d => d.Id == dismissal.Id && d.Version == dismissal.Version, ct);
        }
    }

    // Hides a source, citation or research note from visitors and viewers; no other record can be private.
    public async Task SetPrivateAsync(string recordType, Guid id, CancellationToken ct)
    {
        RequireRun();

        if (!RecordTypes.CanBePrivate(recordType))
        {
            throw new WriteRejectedException("invalid_value", "Only a source, a citation or a research note can be made private.");
        }

        switch (recordType)
        {
            case RecordTypes.Source:
                Source source = await LoadAsync<Source>(id, ct);
                source.IsPrivate = true;
                MarkUpdated(source);
                break;
            case RecordTypes.Citation:
                Citation citation = await LoadAsync<Citation>(id, ct);
                citation.IsPrivate = true;
                MarkUpdated(citation);
                break;
            case RecordTypes.ResearchNote:
                ResearchNote note = await LoadAsync<ResearchNote>(id, ct);
                note.IsPrivate = true;
                MarkUpdated(note);
                break;
            default:
                throw new InvalidOperationException($"No write makes a {recordType} private.");
        }

        await db.SaveChangesAsync(ct);
    }
}
