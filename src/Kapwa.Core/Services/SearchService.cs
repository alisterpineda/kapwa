using Kapwa.Core.Batches;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class SearchService(KapwaDbContext db, IReadProjection projection)
{
    public const int MaxLimit = ListRules.MaxLimit;

    public async Task<SearchResult> SearchAsync(Actor actor, string kind, string query, int limit, CancellationToken ct)
    {
        if (!Vocabulary.SearchKinds.Contains(kind))
        {
            throw new BatchRejectedException("invalid_value", $"The kind must be one of: {string.Join(", ", Vocabulary.SearchKinds)}.");
        }

        string normalized = ListRules.NormalizeQuery(query);
        ListRules.CheckLimit(limit);

        int take = limit + 1;
        List<SearchHit> hits = kind switch
        {
            "person" => await FindPersonsAsync(normalized, take, ct),
            "place" => await FindPlacesAsync(normalized, take, ct),
            "repository" => await FindRepositoriesAsync(normalized, take, ct),
            _ => await FindSourcesAsync(normalized, take, ct),
        };

        bool truncated = hits.Count > limit;
        return projection.Project(actor, new SearchResult(kind, hits.Take(limit).ToList(), truncated));
    }

    private async Task<List<SearchHit>> FindPersonsAsync(string normalized, int take, CancellationToken ct)
    {
        IQueryable<Guid> matchedByName = db.PersonNames.Where(n => n.SearchText.Contains(normalized)).Select(n => n.PersonId);
        var matchingCitationNames =
            from en in db.CitationNames
            join c in db.Citations on en.CitationId equals c.Id
            join s in db.Sources on c.SourceId equals s.Id
            where en.PersonId != null && en.SearchText.Contains(normalized)
            select new { PersonId = en.PersonId!.Value, en.NameAsWritten, SourceTitle = s.Title, CitationId = c.Id, en.Position };
        IQueryable<Guid> matchedByCitationName = matchingCitationNames.Select(m => m.PersonId);
        var rows = await (
            from p in db.Persons.AsNoTracking().Where(p => matchedByName.Contains(p.Id) || matchedByCitationName.Contains(p.Id))
            let first = db.PersonNames.Where(n => n.PersonId == p.Id).OrderBy(n => n.Order).ThenBy(n => n.Id).First()
            orderby first.SortKey, p.Id
            select new { p.Id, p.Sex, p.LivingStatus, first.NameAsWritten, ByName = matchedByName.Contains(p.Id) })
            .Take(take)
            .ToListAsync(ct);

        Guid[] viaCitationNameOnly = rows.Where(r => !r.ByName).Select(r => r.Id).ToArray();
        Dictionary<Guid, (string? WrittenAs, string SourceTitle)> written = [];
        if (viaCitationNameOnly.Length > 0)
        {
            var candidates = await matchingCitationNames.Where(m => viaCitationNameOnly.Contains(m.PersonId)).ToListAsync(ct);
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

    // A place found by its name, with the names of the places above it so that two of one name can be told apart.
    private async Task<List<SearchHit>> FindPlacesAsync(string normalized, int take, CancellationToken ct)
    {
        List<SearchHit> hits = await FindByNameAsync(db.Places.Select(p => new NamedRow { Id = p.Id, ParentPlaceId = p.ParentPlaceId, Name = p.Name, SearchText = p.SearchText }), normalized, take, ct);
        Dictionary<Guid, IReadOnlyList<string>> above = await ReadQueries.NamesUpFromAsync(db, hits.Select(h => h.ParentPlaceId), ct);
        return hits
            .Select(h => h with { Untrusted = h.Untrusted with { ParentNames = h.ParentPlaceId is { } parentId ? above[parentId] : [] } })
            .ToList();
    }

    private Task<List<SearchHit>> FindRepositoriesAsync(string normalized, int take, CancellationToken ct) =>
        FindByNameAsync(db.Repositories.Select(r => new NamedRow { Id = r.Id, Name = r.Name, SearchText = r.SearchText }), normalized, take, ct);

    private Task<List<SearchHit>> FindSourcesAsync(string normalized, int take, CancellationToken ct) =>
        FindByNameAsync(db.Sources.Select(s => new NamedRow { Id = s.Id, Name = s.Title, SearchText = s.SearchText }), normalized, take, ct);

    // The one rule for the kinds found by a single name: the normalised name contains the query, ordered by that name.
    private static async Task<List<SearchHit>> FindByNameAsync(IQueryable<NamedRow> records, string normalized, int take, CancellationToken ct)
    {
        List<NamedRow> rows = await records.AsNoTracking()
            .Where(r => r.SearchText.Contains(normalized))
            .OrderBy(r => r.SearchText)
            .ThenBy(r => r.Id)
            .Take(take)
            .ToListAsync(ct);
        return rows.Select(r => new SearchHit(r.Id, null, null, r.ParentPlaceId, new UntrustedSearchHit(r.Name))).ToList();
    }

    private sealed class NamedRow
    {
        public Guid Id { get; init; }

        public Guid? ParentPlaceId { get; init; }

        public required string Name { get; init; }

        public required string SearchText { get; init; }
    }
}