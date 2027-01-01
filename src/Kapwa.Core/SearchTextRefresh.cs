using System.Linq.Expressions;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core;

// Works out every stored search text again from the text it is made of, the way a write makes it, and saves each that
// differs. A migration fills a new search text column in SQL, which can only come close to TextNormalizer, so this runs
// after migrations are applied and corrects what they left. Search text is derived, not something anyone wrote, so the
// corrections are not audited and leave each record's version alone; deleted records are corrected too.
public static class SearchTextRefresh
{
    // Returns how many search texts were corrected.
    public static async Task<int> RunAsync(KapwaDbContext db, CancellationToken ct)
    {
        int corrected = 0;
        corrected += await RefreshAsync(
            db.PersonNames, n => new Stored(n.Id, n.SearchText, n.NameAsWritten, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(n => n.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.NameParts, p => new Stored(p.Id, p.SearchText, p.Value, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(p => p.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.Places, p => new Stored(p.Id, p.SearchText, p.Name, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(p => p.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.PlaceNames, n => new Stored(n.Id, n.SearchText, n.Name, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(n => n.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.Repositories, r => new Stored(r.Id, r.SearchText, r.Name, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(r => r.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.Sources, s => new Stored(s.Id, s.SearchText, s.Title, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(s => s.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.CitationNames, n => new Stored(n.Id, n.SearchText, n.NameAsWritten, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(n => n.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.CitationNames, n => new Stored(n.Id, n.NotesSearchText, n.Notes, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(n => n.NotesSearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.Citations, c => new Stored(c.Id, c.TranscriptionSearchText, c.Transcription, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(c => c.TranscriptionSearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.CitationTranslations, t => new Stored(t.Id, t.SearchText, t.Text, null), s => TextNormalizer.Normalize(s.Text ?? ""),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(t => t.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.Media, m => new Stored(m.Id, m.SearchText, m.Name, m.OriginalFileName), s => TextNormalizer.FileSearchText(s.Text, s.OtherText),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(m => m.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.CitationImages, i => new Stored(i.Id, i.SearchText, i.Name, i.OriginalFileName), s => TextNormalizer.FileSearchText(s.Text, s.OtherText),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(i => i.SearchText, text), ct), ct);
        corrected += await RefreshAsync(
            db.Memos, m => new Stored(m.Id, m.SearchText, m.Title, m.Text), s => TextNormalizer.MemoSearchText(s.Text!, s.OtherText),
            (rows, text) => rows.ExecuteUpdateAsync(u => u.SetProperty(n => n.SearchText, text), ct), ct);
        return corrected;
    }

    // A record's stored search text and the text it is made of.
    private sealed record Stored(Guid Id, string SearchText, string? Text, string? OtherText);

    private static async Task<int> RefreshAsync<T>(
        DbSet<T> set,
        Expression<Func<T, Stored>> read,
        Func<Stored, string> derive,
        Func<IQueryable<T>, string, Task<int>> write,
        CancellationToken ct)
        where T : TreeRecord
    {
        // Read through first, as one connection cannot write while it reads.
        List<(Guid Id, string Text)> wrong = [];
        await foreach (Stored stored in set.IgnoreQueryFilters().AsNoTracking().Select(read).AsAsyncEnumerable().WithCancellation(ct))
        {
            string text = derive(stored);
            if (text != stored.SearchText)
            {
                wrong.Add((stored.Id, text));
            }
        }

        foreach ((Guid id, string text) in wrong)
        {
            await write(set.IgnoreQueryFilters().Where(e => e.Id == id), text);
        }

        return wrong.Count;
    }
}
