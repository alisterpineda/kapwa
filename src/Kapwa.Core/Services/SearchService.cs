using Kapwa.Core.Batches;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class SearchService(KapwaDbContext db, TreeService trees, IReadProjection projection)
{
    public const int MaxLimit = 50;

    public async Task<SearchResult?> SearchAsync(Actor actor, Guid treeId, string kind, string query, int limit, CancellationToken ct)
    {
        if (await trees.GetAsync(actor, treeId, ct) is null)
        {
            return null;
        }

        if (!Vocabulary.SearchKinds.Contains(kind))
        {
            throw new BatchRejectedException("invalid_value", $"The kind must be one of: {string.Join(", ", Vocabulary.SearchKinds)}.");
        }

        if (query.Length > TextLimits.Short || query.Contains('\0'))
        {
            throw new BatchRejectedException("invalid_query", $"The query holds at most {TextLimits.Short} characters and no NUL character.");
        }

        string normalized = TextNormalizer.Normalize(query);
        if (normalized.Length == 0)
        {
            throw new BatchRejectedException("invalid_query", "The query must not be blank.");
        }

        if (limit is < 1 or > MaxLimit)
        {
            throw new BatchRejectedException("invalid_value", $"The limit must be from 1 to {MaxLimit}.");
        }

        int take = limit + 1;
        List<SearchHit> hits = kind switch
        {
            "person" => await FindPersonsAsync(normalized, take, ct),
            "place" => await FindPlacesAsync(normalized, take, ct),
            _ => await FindSourcesAsync(normalized, take, ct),
        };

        bool truncated = hits.Count > limit;
        return projection.Project(actor, new SearchResult(kind, hits.Take(limit).ToList(), truncated));
    }

    private async Task<List<SearchHit>> FindPersonsAsync(string normalized, int take, CancellationToken ct)
    {
        IQueryable<Guid> matchedByName = db.PersonNames.Where(n => n.SearchText.Contains(normalized)).Select(n => n.PersonId);
        var matchingEntryNames =
            from en in db.EntryNames
            join c in db.Citations on en.CitationId equals c.Id
            join s in db.Sources on c.SourceId equals s.Id
            where en.PersonId != null && en.SearchText.Contains(normalized)
            select new { PersonId = en.PersonId!.Value, en.NameAsWritten, SourceTitle = s.Title, CitationId = c.Id, en.Position };
        IQueryable<Guid> matchedByEntryName = matchingEntryNames.Select(m => m.PersonId);
        var rows = await (
            from p in db.Persons.AsNoTracking().Where(p => matchedByName.Contains(p.Id) || matchedByEntryName.Contains(p.Id))
            let first = db.PersonNames.Where(n => n.PersonId == p.Id).OrderBy(n => n.Order).ThenBy(n => n.Id).First()
            orderby first.SortKey, p.Id
            select new { p.Id, p.Sex, p.LivingStatus, first.NameAsWritten, ByName = matchedByName.Contains(p.Id) })
            .Take(take)
            .ToListAsync(ct);

        Guid[] viaEntryNameOnly = rows.Where(r => !r.ByName).Select(r => r.Id).ToArray();
        Dictionary<Guid, (string? WrittenAs, string SourceTitle)> written = [];
        if (viaEntryNameOnly.Length > 0)
        {
            var candidates = await matchingEntryNames.Where(m => viaEntryNameOnly.Contains(m.PersonId)).ToListAsync(ct);
            written = candidates
                .GroupBy(c => c.PersonId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var best = g
                            .OrderBy(c => c.SourceTitle, StringComparer.Ordinal)
                            .ThenBy(c => c.CitationId)
                            .ThenBy(c => c.Position)
                            .First();
                        return ((string?)best.NameAsWritten, best.SourceTitle);
                    });
        }

        return rows.Select(r =>
        {
            UntrustedSearchHit untrusted = !r.ByName && written.TryGetValue(r.Id, out var w)
                ? new UntrustedSearchHit(r.NameAsWritten, w.WrittenAs, w.SourceTitle)
                : new UntrustedSearchHit(r.NameAsWritten);
            return new SearchHit(r.Id, r.Sex, r.LivingStatus, null, untrusted);
        }).ToList();
    }

    private async Task<List<SearchHit>> FindPlacesAsync(string normalized, int take, CancellationToken ct)
    {
        var rows = await db.Places.AsNoTracking()
            .Where(p => p.SearchText.Contains(normalized))
            .OrderBy(p => p.SearchText)
            .ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.ParentPlaceId, p.Name })
            .Take(take)
            .ToListAsync(ct);
        return rows.Select(r => new SearchHit(r.Id, null, null, r.ParentPlaceId, new UntrustedSearchHit(r.Name))).ToList();
    }

    private async Task<List<SearchHit>> FindSourcesAsync(string normalized, int take, CancellationToken ct)
    {
        var rows = await db.Sources.AsNoTracking()
            .Where(s => s.SearchText.Contains(normalized))
            .OrderBy(s => s.SearchText)
            .ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.Title })
            .Take(take)
            .ToListAsync(ct);
        return rows.Select(r => new SearchHit(r.Id, null, null, null, new UntrustedSearchHit(r.Title))).ToList();
    }
}