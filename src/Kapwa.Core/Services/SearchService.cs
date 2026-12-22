using Kapwa.Core.ExternalIds;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class SearchService(KapwaDbContext db, IReadProjection projection, ReadAudience audience, PlaceService places, BrowseService browse, ResearchNoteListService researchNotes, TimeProvider clock)
{
    public const int MaxLimit = ListRules.MaxLimit;

    public const int MaxSearches = 25;

    // With externalId, a person search finds the person who carries it, and takes no query.
    public async Task<SearchResult> SearchAsync(
        Actor actor, string kind, string? query, int limit, CancellationToken ct, NewExternalId? externalId = null)
    {
        if (externalId is not null && !string.IsNullOrWhiteSpace(query))
        {
            throw new WriteRejectedException("invalid_value", "Give a query or an externalId, not both.");
        }

        AudienceRules rules = await audience.ForAsync(actor, ct);
        return projection.Project(rules, await FindAsync(rules, new SearchRequest(kind, query, null, externalId, limit), ct))!;
    }

    // Runs several searches and answers them in order, with each person found carrying their dates and parents. A person search that gives
    // both an external ID and a query looks for the text only when nobody carries the ID. A refused search refuses the call and is named by its index.
    public async Task<SearchManyResult> SearchManyAsync(Actor actor, IReadOnlyList<SearchRequest> searches, CancellationToken ct)
    {
        if (searches is null || searches.Count is 0 or > MaxSearches)
        {
            throw new WriteRejectedException("invalid_value", $"Give from 1 to {MaxSearches} searches.");
        }

        AudienceRules rules = await audience.ForAsync(actor, ct);
        List<SearchResult> results = [];
        for (int index = 0; index < searches.Count; index++)
        {
            try
            {
                SearchRequest request = searches[index] ?? throw new WriteRejectedException("invalid_value", "A search must not be null.");
                results.Add(await FindEitherAsync(rules, request, ct));
            }
            catch (WriteRejectedException ex)
            {
                throw new WriteRejectedException(ex.Code, $"Search {index}: {ex.Message}");
            }
        }

        results = await WithLivesAndParentsAsync(rules, results, ct);
        return new SearchManyResult([.. results.Select(r => projection.Project(rules, r)!)]);
    }

    private async Task<SearchResult> FindEitherAsync(AudienceRules rules, SearchRequest request, CancellationToken ct)
    {
        if (request.ExternalId is not null)
        {
            SearchResult carried = await FindAsync(rules, request with { Query = null }, ct);
            if (carried.Results.Count > 0 || string.IsNullOrWhiteSpace(request.Query))
            {
                return carried with { MatchedBy = "externalId" };
            }
        }

        SearchResult found = await FindAsync(rules, request with { ExternalId = null }, ct);
        return request.Kind == "person" ? found with { MatchedBy = "query" } : found;
    }

    // The people found, each with their dates and parents, read once for all the results.
    private async Task<List<SearchResult>> WithLivesAndParentsAsync(AudienceRules rules, List<SearchResult> results, CancellationToken ct)
    {
        Guid[] foundIds = [.. results.Where(r => r.Kind == "person").SelectMany(r => r.Results).Select(h => h.Id).Distinct()];
        if (foundIds.Length == 0)
        {
            return results;
        }

        List<Relationship> ties = await ReadQueries.ParentRelationships(db, foundIds).ToListAsync(ct);
        ILookup<Guid, Guid> parents = ties.Where(r => !rules.IsHidden(r.FromPersonId)).ToLookup(r => r.ToPersonId, r => r.FromPersonId);
        Guid[] parentIds = [.. parents.SelectMany(p => p).Distinct()];
        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, parentIds, ct);
        Dictionary<Guid, string> sexes = await ReadQueries.SexesAsync(db, parentIds, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(db, [.. foundIds.Concat(parentIds).Distinct()], ct);

        SearchHit WithFamily(SearchHit hit) => hit with
        {
            Life = lives.TryGetValue(hit.Id, out (Fact? Birth, Fact? Death) life) ? ReadQueries.ViewLife(life.Birth, life.Death) : null,
            Parents = [.. parents[hit.Id].Distinct().Select(id => ReadQueries.ViewRelated(id, firstNames, sexes, lives))],
        };

        return [.. results.Select(r => r.Kind == "person" ? r with { Results = [.. r.Results.Select(WithFamily)] } : r)];
    }

    // What one search finds, before the audience's masking. With url, a citation search finds the citations with a copy at that link, and
    // the query may be left out.
    private async Task<SearchResult> FindAsync(AudienceRules rules, SearchRequest request, CancellationToken ct)
    {
        (string kind, string? query, string? url, NewExternalId? externalId, int limit) = request;
        if (!Vocabulary.SearchKinds.Contains(kind))
        {
            throw new WriteRejectedException("invalid_value", $"The kind must be one of: {string.Join(", ", Vocabulary.SearchKinds)}.");
        }

        string? link = url is null ? null : CitationHoldingOperations.LinkKey(url);
        if (url is not null && kind != "citation")
        {
            throw new WriteRejectedException("invalid_value", "A url can be given only when the kind is citation.");
        }

        if (link is not null && (link.Length == 0 || link.Contains('\0')))
        {
            throw new WriteRejectedException("invalid_value", "The url must not be blank or hold a NUL character.");
        }

        if (externalId is not null)
        {
            if (kind != "person")
            {
                throw new WriteRejectedException("invalid_value", "An externalId can be given only when the kind is person.");
            }

            TreeWrites.CheckExternalId(externalId.System, externalId.Value);
        }

        query ??= "";
        string normalized = (link is not null || externalId is not null) && string.IsNullOrWhiteSpace(query) ? "" : ListRules.NormalizeQuery(query);
        ListRules.CheckLimit(limit);

        int take = limit + 1;
        List<SearchHit> hits = kind switch
        {
            "person" when externalId is not null => await FindPersonByExternalIdAsync(rules, externalId, ct),
            "person" => await FindPersonsAsync(rules, normalized, take, ct),
            "place" when query.Contains(',') => await FindPlacesByPathAsync(query, take, ct),
            "place" => await FindPlacesAsync(normalized, take, ct),
            "repository" => await FindRepositoriesAsync(normalized, take, ct),
            "file" => rules.ShowsSourceFiles ? await FindFilesAsync(normalized, take, ct) : [],
            "citation" => await FindCitationsAsync(rules, normalized, link, take, ct),
            _ => await FindSourcesAsync(normalized, take, ct),
        };

        bool truncated = hits.Count > limit;
        return new SearchResult(kind, hits.Take(limit).ToList(), truncated);
    }

    // Every kind's group for one text, run one after another since one DbContext cannot run queries in parallel.
    public async Task<SearchAllResult> SearchAllAsync(Actor actor, string query, int limit, CancellationToken ct)
    {
        SearchResult persons = await SearchAsync(actor, "person", query, limit, ct);
        CitationListResult citations = await browse.CitationsAsync(actor, query, limit, ct);
        SearchResult notes = await ResearchNotesAsync(actor, query, limit, ct);
        SearchResult placesFound = await SearchAsync(actor, "place", query, limit, ct);
        SearchResult sources = await SearchAsync(actor, "source", query, limit, ct);
        SearchResult repositories = await SearchAsync(actor, "repository", query, limit, ct);
        SearchResult files = await SearchAsync(actor, "file", query, limit, ct);
        return new SearchAllResult(persons, citations, notes, placesFound, sources, repositories, files);
    }

    // The research notes' group, found as the notes list finds them, newest first. It is no kind of SearchAsync, so no other search
    // answers it. The list already leaves out every note the audience may not see.
    private async Task<SearchResult> ResearchNotesAsync(Actor actor, string query, int limit, CancellationToken ct)
    {
        ResearchNoteTableResult found = await researchNotes.ListAsync(
            actor, ResearchNoteListQuery.Of(text: query, pageSize: limit, maxPageSize: MaxLimit), ct);
        List<SearchHit> hits = [.. found.Results.Select(n => new SearchHit(n.Id, null, null, new UntrustedSearchHit(n.Untrusted.Title)))];
        return new SearchResult("research_note", hits, found.Total > limit);
    }

    // The person who carries the external ID, as one hit or none. A living person the audience hides is never found, and
    // a masked one only when the audience shows a masked person's external IDs, under the name as shown.
    private async Task<List<SearchHit>> FindPersonByExternalIdAsync(AudienceRules rules, NewExternalId externalId, CancellationToken ct)
    {
        ExternalId? stored = await ReadQueries.ExternalIdAsync(db, externalId, ct);
        if (stored is not { PersonId: Guid id } || rules.IsHidden(id) || (rules.IsMasked(id) && !rules.Settings!.ExternalIds))
        {
            return [];
        }

        var row = await db.Persons.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new { p.Sex, db.PersonNames.Where(n => n.PersonId == p.Id).OrderBy(n => n.Order).ThenBy(n => n.Id).First().NameAsWritten })
            .SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return [];
        }

        string name = rules.IsMasked(id) ? rules.MaskedName(id)!.Display : row.NameAsWritten;
        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        Dictionary<Guid, LifeStatusView> statuses = await ReadQueries.LifeStatusesAsync(db, [id], today, ct);
        return [new SearchHit(id, row.Sex, null, new UntrustedSearchHit(name)) { LifeStatus = statuses.GetValueOrDefault(id) }];
    }

    // A person found by any of their names or by a citation name linked to them. A masked living person is matched
    // only on the name as shown and sorts by it; a hidden one is never found, so neither counts toward the limit.
    private async Task<List<SearchHit>> FindPersonsAsync(AudienceRules rules, string normalized, int take, CancellationToken ct)
    {
        Guid[] living = rules.Masks ? [.. rules.LivingIds] : [];
        IQueryable<Guid> matchedByName = db.PersonNames.Where(n => n.SearchText.Contains(normalized)).Select(n => n.PersonId);
        IQueryable<Guid> matchedByCitationName = MatchingCitationNames(db, normalized).Select(m => m.PersonId);
        var rows = await (
            from p in db.Persons.AsNoTracking().Where(p => matchedByName.Contains(p.Id) || matchedByCitationName.Contains(p.Id))
            where !living.Contains(p.Id)
            let first = db.PersonNames.Where(n => n.PersonId == p.Id).OrderBy(n => n.Order).ThenBy(n => n.Id).First()
            orderby first.SortKey, p.Id
            select new { p.Id, p.Sex, first.NameAsWritten, first.SortKey, ByName = matchedByName.Contains(p.Id) })
            .Take(take)
            .ToListAsync(ct);

        Dictionary<Guid, (string? WrittenAs, string SourceTitle)> written =
            await WrittenAsAsync(db, normalized, rows.Where(r => !r.ByName).Select(r => r.Id).ToArray(), ct);

        List<(string? SortKey, Guid Id, SearchHit Hit)> found = [];
        foreach (var r in rows)
        {
            UntrustedSearchHit untrusted = !r.ByName && written.TryGetValue(r.Id, out var w)
                ? new UntrustedSearchHit(r.NameAsWritten, w.WrittenAs, w.SourceTitle)
                : new UntrustedSearchHit(r.NameAsWritten);
            found.Add((r.SortKey, r.Id, new SearchHit(r.Id, r.Sex, null, untrusted)));
        }

        if (rules.Masks)
        {
            Guid[] shown = [.. rules.MaskedIds.Where(id => rules.MaskedName(id) is { } name && TextNormalizer.Normalize(name.Display).Contains(normalized, StringComparison.Ordinal))];
            if (shown.Length > 0)
            {
                Dictionary<Guid, string> sexes = await db.Persons.AsNoTracking()
                    .Where(p => shown.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id, p => p.Sex, ct);
                foreach (Guid id in shown.Where(sexes.ContainsKey))
                {
                    MaskedPersonName name = rules.MaskedName(id)!;
                    found.Add((name.SortKey, id, new SearchHit(id, sexes[id], null, new UntrustedSearchHit(name.Display))));
                }

                // The database orders the keys under its own collation, as it ordered the rows above, so the masked rows
                // fall among them where the database would put them; a missing key goes last, and ties go by ID. The
                // query hangs the keys on one person found, since a query starts from a table.
                string[] keys = [.. found.Select(f => f.SortKey).OfType<string>().Distinct()];
                Guid anchor = found[0].Id;
                List<string> ordered = await db.Persons.AsNoTracking()
                    .Where(p => p.Id == anchor)
                    .SelectMany(p => keys.Where(k => k != null))
                    .OrderBy(k => k)
                    .ToListAsync(ct);
                Dictionary<string, int> ranks = ordered.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);
                found = [.. found
                    .OrderBy(f => f.SortKey is null ? int.MaxValue : ranks[f.SortKey])
                    .ThenBy(f => f.Id)
                    .Take(take)];
            }
        }

        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        Dictionary<Guid, LifeStatusView> statuses = await ReadQueries.LifeStatusesAsync(db, found.Select(f => f.Id).ToArray(), today, ct);
        return found.Select(f => f.Hit with { LifeStatus = statuses.GetValueOrDefault(f.Id) }).ToList();
    }

    // The citation names linked to a person that a normalised query finds, each with the title of its citation's source.
    internal static IQueryable<CitationNameMatch> MatchingCitationNames(KapwaDbContext db, string normalized) =>
        from en in db.CitationNames
        join c in db.Citations on en.CitationId equals c.Id
        join s in db.Sources on c.SourceId equals s.Id
        where en.PersonId != null && en.SearchText.Contains(normalized)
        select new CitationNameMatch { PersonId = en.PersonId!.Value, NameAsWritten = en.NameAsWritten, SourceTitle = s.Title, CitationId = c.Id, Position = en.Position };

    // For people a query found only through a citation name: the name as that citation wrote it and its source's title,
    // from the first match by source title, then citation, then position.
    internal static async Task<Dictionary<Guid, (string? WrittenAs, string SourceTitle)>> WrittenAsAsync(
        KapwaDbContext db, string normalized, Guid[] personIds, CancellationToken ct)
    {
        if (personIds.Length == 0)
        {
            return [];
        }

        List<CitationNameMatch> candidates = await MatchingCitationNames(db, normalized).Where(m => personIds.Contains(m.PersonId)).ToListAsync(ct);
        return candidates
            .GroupBy(c => c.PersonId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    CitationNameMatch best = g
                        .OrderBy(c => c.SourceTitle, StringComparer.Ordinal)
                        .ThenBy(c => c.CitationId)
                        .ThenBy(c => c.Position)
                        .First();
                    return (best.NameAsWritten, best.SourceTitle);
                });
    }

    // Set by member initialisation, not a constructor, so a query can filter on it after the select.
    internal sealed class CitationNameMatch
    {
        public Guid PersonId { get; init; }

        public string? NameAsWritten { get; init; }

        public required string SourceTitle { get; init; }

        public Guid CitationId { get; init; }

        public int Position { get; init; }
    }

    // A place found by its main name or any alternative name, once, ordered by main name, with the names of the places above it so that two of one name can be told apart.
    private async Task<List<SearchHit>> FindPlacesAsync(string normalized, int take, CancellationToken ct)
    {
        IQueryable<PlaceName> matchingAlternatives = db.PlaceNames.Where(n => n.SearchText.Contains(normalized));
        var rows = await db.Places.AsNoTracking()
            .Where(p => p.SearchText.Contains(normalized) || matchingAlternatives.Any(n => n.PlaceId == p.Id))
            .OrderBy(p => p.SearchText)
            .ThenBy(p => p.Id)
            .Select(p => new
            {
                p.Id,
                p.ParentPlaceId,
                p.Name,
                ByName = p.SearchText.Contains(normalized),
                WrittenAs = matchingAlternatives.Where(n => n.PlaceId == p.Id).OrderBy(n => n.Order).ThenBy(n => n.Id).Select(n => n.Name).FirstOrDefault(),
            })
            .Take(take)
            .ToListAsync(ct);

        Dictionary<Guid, IReadOnlyList<string>> above = await ReadQueries.NamesUpFromAsync(db, rows.Select(r => r.ParentPlaceId), ct);
        return rows
            .Select(r => new SearchHit(
                r.Id,
                null,
                r.ParentPlaceId,
                new UntrustedSearchHit(r.Name, r.ByName ? null : r.WrittenAs, null, r.ParentPlaceId is { } parentId ? above[parentId] : [])))
            .ToList();
    }

    // A query with a comma is a path, most specific name first. One hit for each reading that reaches an existing place:
    // that place, the names above it, and the names still to create below it. A reading that reaches none gives no hit.
    private async Task<List<SearchHit>> FindPlacesByPathAsync(string query, int take, CancellationToken ct)
    {
        IReadOnlyList<PlaceService.PathReading> readings = await places.ReadPathAsync(query, ct);
        return readings
            .Where(r => r.Deepest is not null)
            .Take(take)
            .Select(r => new SearchHit(
                r.Deepest!.Id,
                null,
                r.Deepest.ParentPlaceId,
                new UntrustedSearchHit(r.PlaceNames[0], r.WrittenAs, null, r.PlaceNames.Skip(1).ToList(), r.NewNames)))
            .ToList();
    }

    // A source file whose name or original file name contains the query, ordered by the normalised name and original file name; citation images are never found.
    private Task<List<SearchHit>> FindFilesAsync(string normalized, int take, CancellationToken ct) =>
        ReadQueries.FileHitsAsync(
            db,
            ReadQueries.SourceFiles(db)
                .Where(f => f.Media.SearchText.Contains(normalized))
                .OrderBy(f => f.Media.SearchText)
                .ThenBy(f => f.Media.Id)
                .Take(take),
            ct);

    // A live citation whose source title, one of whose names, or whose transcription or translations contain the query, as the citations list matches them, or with url
    // one with a copy whose trimmed link equals it; ordered by source title, then citation.
    private async Task<List<SearchHit>> FindCitationsAsync(AudienceRules rules, string normalized, string? url, int take, CancellationToken ct)
    {
        IQueryable<Citation> found = url is not null
            ? db.Citations.AsNoTracking().Where(c =>
                CitationHoldingOperations.AtLinks(db.CitationHoldings, new[] { url }).Select(h => h.CitationId).Contains(c.Id))
            : BrowseService.Matching(db, normalized, [.. rules.CitationsProtectedIds], [.. rules.MaskedCitationIds]);
        var citations =
            from c in found
            join s in db.Sources on c.SourceId equals s.Id
            select new { Citation = c, Source = s };

        var rows = await citations
            .OrderBy(e => e.Source.SearchText)
            .ThenBy(e => e.Citation.Id)
            .Take(take)
            .Select(e => new { e.Citation.Id, e.Citation.SourceId, e.Source.Title, e.Citation.Locator })
            .ToListAsync(ct);
        ILookup<Guid, string> names = await CitationNamesAsync(rules, [.. rows.Select(r => r.Id)], ct);
        return rows
            .Select(r => new SearchHit(
                r.Id, null, null, new UntrustedSearchHit(r.Title, SourceTitle: r.Title, Locator: r.Locator, Names: [.. names[r.Id]]), SourceId: r.SourceId))
            .ToList();
    }

    // The names each citation writes, in its order, as the audience reads them on the citation: a hidden person's name is left out, and
    // a person whose citations are protected shows by their masked name.
    private async Task<ILookup<Guid, string>> CitationNamesAsync(AudienceRules rules, Guid[] citationIds, CancellationToken ct)
    {
        var names = await db.CitationNames.AsNoTracking()
            .Where(n => citationIds.Contains(n.CitationId) && n.NameAsWritten != null)
            .OrderBy(n => n.Position)
            .Select(n => new { n.CitationId, n.PersonId, n.NameAsWritten })
            .ToListAsync(ct);
        return names
            .Where(n => n.PersonId is not { } personId || !rules.IsHidden(personId))
            .ToLookup(n => n.CitationId, n => (n.PersonId is { } personId ? rules.MaskedCitationName(personId) : null) ?? n.NameAsWritten!);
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
        return rows.Select(r => new SearchHit(r.Id, null, r.ParentPlaceId, new UntrustedSearchHit(r.Name))).ToList();
    }

    private sealed class NamedRow
    {
        public Guid Id { get; init; }

        public Guid? ParentPlaceId { get; init; }

        public required string Name { get; init; }

        public required string SearchText { get; init; }
    }
}

// One search of a call that makes several. For kind person, ExternalId with Query looks for the ID first, and for the text only when nobody carries it.
public sealed record SearchRequest(string Kind, string? Query = null, string? Url = null, NewExternalId? ExternalId = null, int Limit = 20);
