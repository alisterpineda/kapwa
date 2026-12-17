using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace Kapwa.Core.Services;

// The people list: every person the audience may see, searched by name, filtered, sorted and paged by the database.
//
// Each person is one row of a query that works out, in the database, what the list shows and filters on: the name and
// the key it sorts by, the preferred birth and death dates, and the counts. What the audience may not see goes into the
// row as the audience sees it, from the audience's rules: a masked person by their masked name and sort key, a withheld
// date as no date, and a withheld count as no count. So the filters, the order, the page and the counts beside each
// filter's options all work on what the audience sees, and only one page of people leaves the database.
public class PersonListService(KapwaDbContext db, ReadAudience audience, TimeProvider clock)
{
    // How many surnames a surname filter is offered at once; its find text narrows them.
    public const int SurnameOptionLimit = 100;

    private static readonly string[] SurnameTypes = [Vocabulary.PaternalSurname, Vocabulary.MaternalSurname, Vocabulary.MarriedSurname];
    private static readonly string[] LifeFactTypes = [Vocabulary.Birth, Vocabulary.Baptism, Vocabulary.Death, Vocabulary.Burial];

    public async Task<PersonListResult> ListAsync(Actor actor, PersonListQuery query, CancellationToken ct)
    {
        Listing listing = await ListingAsync(actor, query, ct);
        IQueryable<Row> matching = listing.Matching();
        Tally tally = await TallyAsync(listing, query, ct);
        int total = tally.Total;

        // The page's people are found first, by a query that reads only what the filters and the order need; what
        // the page shows is then read for those people alone.
        long skip = (long)(query.Page - 1) * query.PageSize;
        List<Guid> pageIds = skip >= total
            ? []
            : await Ordered(matching, query).Skip((int)skip).Take(query.PageSize).Select(r => r.Id).ToListAsync(ct);
        Dictionary<Guid, PageRow> shown = pageIds.Count == 0
            ? []
            : await Rows(listing.Rules, listing.Today, [.. pageIds])
                .Select(r => new PageRow
                {
                    Id = r.Id,
                    Sex = r.Sex,
                    CreatedAt = r.CreatedAt,
                    Masked = r.Masked,
                    Name = r.Name,
                    Born = r.Born,
                    BornByBaptism = r.BornByBaptism,
                    Died = r.Died,
                    DiedByBurial = r.DiedByBurial,
                    Citations = r.Citations,
                    UnsourcedFacts = r.UnsourcedFacts,
                    Parents = r.Parents,
                })
                .ToDictionaryAsync(r => r.Id, ct);
        List<PageRow> page = [.. pageIds.Select(id => shown[id])];

        Dictionary<Guid, LifeStatusView> statuses = listing.ReadsStatus
            ? await ReadQueries.LifeStatusesAsync(db, [.. pageIds], listing.Today, ct)
            : [];
        Dictionary<Guid, (string? WrittenAs, string SourceTitle)> written = await WrittenAsAsync(listing, page, ct);

        List<PersonListItem> items = [.. page.Select(r =>
        {
            (string? writtenAs, string? sourceTitle) = written.TryGetValue(r.Id, out var w) ? w : (null, null);
            return new PersonListItem(
                r.Id,
                r.Sex,
                statuses.GetValueOrDefault(r.Id),
                r.Born is { } born ? new LifeYearView(born.Year, r.BornByBaptism ? Vocabulary.Baptism : Vocabulary.Birth) : null,
                r.Died is { } died ? new LifeYearView(died.Year, r.DiedByBurial ? Vocabulary.Burial : Vocabulary.Death) : null,
                r.Citations,
                r.UnsourcedFacts,
                r.Parents,
                r.CreatedAt,
                new UntrustedPersonListText(r.Masked ? listing.Rules.MaskedName(r.Id)?.Display : r.Name, writtenAs, sourceTitle));
        })];

        return new PersonListResult(items, total, query.Page, query.PageSize, tally.Facets);
    }

    // The surnames a surname filter can pick from: those of the people every other filter keeps, narrowed by the find
    // text, most common first. Each is counted once per person however it is cased or accented, and shown as it is
    // most often written. A masked person's surnames count only when the audience sees their surname in full, and only
    // those of the name it is shown.
    public async Task<SurnameOptionsResult> SurnamesAsync(Actor actor, PersonListQuery query, string? find, CancellationToken ct)
    {
        Listing listing = await ListingAsync(actor, query, ct);
        bool maskedSurnamesShown = listing.MaskedSurnamesShown;
        string? found = find is null ? null : TextNormalizer.Normalize(find);
        IQueryable<Guid> shownNames = PreferredNameIds();
        var parts =
            from r in listing.Matching(SurnameFacet)
            where !r.Masked || maskedSurnamesShown
            from n in db.PersonNames
            where n.PersonId == r.Id && (!r.Masked || shownNames.Contains(n.Id))
            from part in db.NameParts
            where part.PersonNameId == n.Id && SurnameTypes.Contains(part.Type) && part.SearchText != ""
                && (found == null || part.SearchText.Contains(found))
            select new { PersonId = r.Id, part.SearchText, part.Value };

        var counts = await parts
            .GroupBy(p => p.SearchText)
            .Select(g => new { Key = g.Key, Count = g.Select(p => p.PersonId).Distinct().Count() })
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Key)
            .Take(SurnameOptionLimit)
            .ToListAsync(ct);
        string[] keys = [.. counts.Select(c => c.Key)];
        var forms = await parts
            .Where(p => keys.Contains(p.SearchText))
            .GroupBy(p => new { p.SearchText, p.Value })
            .Select(g => new { g.Key.SearchText, g.Key.Value, Count = g.Count() })
            .ToListAsync(ct);
        Dictionary<string, string> shownAs = forms
            .GroupBy(f => f.SearchText)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(f => f.Count).ThenBy(f => f.Value, StringComparer.Ordinal).First().Value);

        return new SurnameOptionsResult([.. counts.Select(c => new SurnameOption(c.Count, new UntrustedSurname(shownAs[c.Key])))]);
    }

    private const string SearchFacet = "q";
    private const string SexFacet = "sex";
    private const string StatusFacet = "status";
    private const string SurnameFacet = "surname";

    // The rows the audience may see and the filters the query sets, each named by the facet whose counts leave it out.
    private async Task<Listing> ListingAsync(Actor actor, PersonListQuery query, CancellationToken ct)
    {
        // Only editors and admins read the derived life status, as on a person's page.
        bool readsStatus = actor.Audience == Audience.Full;
        if (!readsStatus && (query.Statuses is { Count: > 0 } || query.Sort == PersonListQuery.ByStatus))
        {
            throw PersonListQuery.Refused("Only editors and admins can filter or sort by whether a person is living.");
        }

        AudienceRules rules = await audience.ForAsync(actor, ct);
        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        Listing listing = new(Rows(rules, today), rules, readsStatus, today);
        string? normalized = query.Text is null ? null : ListRules.NormalizeQuery(query.Text);
        if (normalized is not null)
        {
            listing.Search = normalized;
            listing.Filters.Add((SearchFacet, Found(rules, normalized)));
        }

        if (query.Sexes is { Count: > 0 } sexes)
        {
            string[] wanted = [.. sexes];
            listing.Filters.Add((SexFacet, r => wanted.Contains(r.Sex)));
        }

        if (query.Statuses is { Count: > 0 } statuses)
        {
            bool living = statuses.Contains(LifeStatus.Living), deceased = statuses.Contains(LifeStatus.Deceased);
            listing.Filters.Add((StatusFacet, r => (living && r.Living) || (deceased && !r.Living)));
        }

        if (query.Surnames is { Count: > 0 } surnames)
        {
            listing.Filters.Add((SurnameFacet, HasSurname(surnames, listing.MaskedSurnamesShown, wanted: true)));
        }

        if (query.NotSurnames is { Count: > 0 } notSurnames)
        {
            listing.Filters.Add((SurnameFacet, HasSurname(notSurnames, listing.MaskedSurnamesShown, wanted: false)));
        }

        if (query.Born is { } born)
        {
            listing.Filters.Add(("born", Compose(r => r.BornYear, born.Keeps())));
        }

        if (query.Died is { } died)
        {
            listing.Filters.Add(("died", Compose(r => r.DiedYear, died.Keeps())));
        }

        // A count the audience may not see is no count, so it passes neither has nor none.
        void Presence(string facet, bool? has, Expression<Func<Row, int?>> count)
        {
            if (has is { } wanted)
            {
                listing.Filters.Add((facet, Compose(count, n => n != null && (wanted ? n > 0 : n == 0))));
            }
        }

        Presence("unsourced", query.HasUnsourcedFacts, r => r.UnsourcedFacts);
        Presence("parents", query.HasParents, r => r.Parents);
        Presence("citations", query.HasCitations, r => r.Citations);
        return listing;
    }

    // One row per person the audience may see, with what the list shows, filters and sorts by, as the audience sees it;
    // only these people when given. Each value is worked out for everyone at once, grouped by person and joined on, so
    // ordering the whole tree by one costs one pass over its table; a value a query does not read is not worked out.
    private IQueryable<Row> Rows(AudienceRules rules, DateOnly today, Guid[]? only = null)
    {
        Guid[] hidden = [.. rules.HiddenIds];
        Guid[] masked = [.. rules.MaskedIds];
        string[] maskedKeys = [.. masked.Select(id => rules.MaskedName(id)?.SortKey ?? "")];
        Guid[] factsProtected = [.. rules.FactsProtectedIds];
        Guid[] citationsProtected = [.. rules.CitationsProtectedIds];
        Guid[] unlinked = [.. rules.UnlinkedIds];

        IQueryable<Person> persons = db.Persons.AsNoTracking().Where(p => !hidden.Contains(p.Id));
        IQueryable<PersonName> names = db.PersonNames.AsNoTracking();
        IQueryable<FactParticipant> participants = db.FactParticipants.AsNoTracking();
        IQueryable<FactParticipant> ownParticipants = ReadQueries.OwnFactParticipants(db);
        IQueryable<CitationName> citationNames = db.CitationNames.AsNoTracking().Where(n => n.PersonId != null);
        IQueryable<Relationship> parentLinks = db.Relationships.AsNoTracking();
        if (only is not null)
        {
            persons = persons.Where(p => only.Contains(p.Id));
            names = names.Where(n => only.Contains(n.PersonId));
            participants = participants.Where(p => only.Contains(p.PersonId));
            ownParticipants = ownParticipants.Where(p => only.Contains(p.PersonId));
            citationNames = citationNames.Where(n => only.Contains(n.PersonId!.Value));
            parentLinks = parentLinks.Where(r => only.Contains(r.ToPersonId));
        }

        IQueryable<Guid> living = ReadQueries.LivingPersonIds(db, LifeStatus.Cutoff(today));
        IQueryable<CitationLink> shownLinks = ReadQueries.ShownCitationLinks(db);

        // The first name by order, then ID.
        var firstNames = names
            .GroupBy(n => n.PersonId)
            .Select(g => new
            {
                PersonId = g.Key,
                Name = EF.Functions.ArrayAgg(g.OrderBy(n => n.Order).ThenBy(n => n.Id).Select(n => n.NameAsWritten))[0],
                SortKey = EF.Functions.ArrayAgg(g.OrderBy(n => n.Order).ThenBy(n => n.Id).Select(n => n.SortKey))[0],
            });

        // The dates of a person's preferred facts: the first of their own facts of the type by order, then ID, as on
        // their page. A baptism stands in for a birth with no date, and a burial for a death.
        var lifeDates =
            from p in ownParticipants
            join f in db.Facts on p.FactId equals f.Id
            where LifeFactTypes.Contains(f.Type)
            group new { f.Type, f.Order, f.Id, f.SortDate } by p.PersonId into g
            select new
            {
                PersonId = g.Key,
                Birth = EF.Functions.ArrayAgg(g.Where(f => f.Type == Vocabulary.Birth).OrderBy(f => f.Order).ThenBy(f => f.Id).Select(f => f.SortDate))[0],
                Baptism = EF.Functions.ArrayAgg(g.Where(f => f.Type == Vocabulary.Baptism).OrderBy(f => f.Order).ThenBy(f => f.Id).Select(f => f.SortDate))[0],
                Death = EF.Functions.ArrayAgg(g.Where(f => f.Type == Vocabulary.Death).OrderBy(f => f.Order).ThenBy(f => f.Id).Select(f => f.SortDate))[0],
                Burial = EF.Functions.ArrayAgg(g.Where(f => f.Type == Vocabulary.Burial).OrderBy(f => f.Order).ThenBy(f => f.Id).Select(f => f.SortDate))[0],
            };

        // How many citations name the person.
        var citations = citationNames
            .Where(n => db.Citations.Any(c => c.Id == n.CitationId && db.Sources.Any(s => s.Id == c.SourceId)))
            .GroupBy(n => n.PersonId!.Value)
            .Select(g => new { PersonId = g.Key, Count = g.Select(n => n.CitationId).Distinct().Count() });

        // How many facts the person takes part in have no citation, of those the audience is shown: as on a person's page,
        // a fact whose participants in any role but parent all have their facts protected is not shown.
        IQueryable<FactParticipant> unsourcedParticipants = participants
            .Where(p => db.Facts.Any(f => f.Id == p.FactId) && !shownLinks.Any(l => l.FactId == p.FactId));
        if (factsProtected.Length > 0)
        {
            unsourcedParticipants = unsourcedParticipants.Where(p =>
                !db.FactParticipants.Any(o => o.FactId == p.FactId && o.Role != Vocabulary.Parent)
                || db.FactParticipants.Any(o => o.FactId == p.FactId && o.Role != Vocabulary.Parent && !factsProtected.Contains(o.PersonId)));
        }

        var unsourced = unsourcedParticipants
            .GroupBy(p => p.PersonId)
            .Select(g => new { PersonId = g.Key, Count = g.Select(p => p.FactId).Distinct().Count() });

        // How many parents the person has by relationships that are not disproven; a parent the audience may not see
        // is not counted.
        var parents = parentLinks
            .Where(r => r.Status != Vocabulary.Disproven && !unlinked.Contains(r.FromPersonId))
            .GroupBy(r => r.ToPersonId)
            .Select(g => new { PersonId = g.Key, Count = g.Select(r => r.FromPersonId).Distinct().Count() });

        return
            from p in persons
            join n in firstNames on p.Id equals n.PersonId into nameFound
            from n in nameFound.DefaultIfEmpty()
            join l in lifeDates on p.Id equals l.PersonId into lifeFound
            from l in lifeFound.DefaultIfEmpty()
            join c in citations on p.Id equals c.PersonId into citationsFound
            from c in citationsFound.DefaultIfEmpty()
            join u in unsourced on p.Id equals u.PersonId into unsourcedFound
            from u in unsourcedFound.DefaultIfEmpty()
            join r in parents on p.Id equals r.PersonId into parentsFound
            from r in parentsFound.DefaultIfEmpty()
            let isMasked = masked.Contains(p.Id)
            let factsShown = !factsProtected.Contains(p.Id)
            select new Row
            {
                Id = p.Id,
                Sex = p.Sex,
                CreatedAt = p.CreatedAt,
                Masked = isMasked,
                Name = isMasked ? null : n.Name,
                SortKey = isMasked ? maskedKeys[Array.IndexOf(masked, p.Id)] : n.SortKey,
                Living = living.Contains(p.Id),
                Born = factsShown ? l.Birth ?? l.Baptism : null,
                BornByBaptism = l.Birth == null,
                BornYear = factsShown && (l.Birth ?? l.Baptism) != null ? (l.Birth ?? l.Baptism)!.Value.Year : null,
                Died = factsShown ? l.Death ?? l.Burial : null,
                DiedByBurial = l.Death == null,
                DiedYear = factsShown && (l.Death ?? l.Burial) != null ? (l.Death ?? l.Burial)!.Value.Year : null,
                Citations = citationsProtected.Contains(p.Id) ? null : (int?)c.Count ?? 0,
                UnsourcedFacts = factsShown ? (int?)u.Count ?? 0 : null,
                Parents = unlinked.Contains(p.Id) ? null : (int?)r.Count ?? 0,
            };
    }

    // Whom a name search finds: unmasked people by any of their names or a citation name linked to them, and masked
    // people only by the name shown, as a person search finds them.
    private Expression<Func<Row, bool>> Found(AudienceRules rules, string normalized)
    {
        Guid[] maskedFound = [.. rules.MaskedIds.Where(id =>
            TextNormalizer.Normalize(rules.MaskedName(id)?.Display ?? "").Contains(normalized, StringComparison.Ordinal))];
        IQueryable<Guid> byName = db.PersonNames.Where(n => n.SearchText.Contains(normalized)).Select(n => n.PersonId);
        IQueryable<Guid> byCitationName = SearchService.MatchingCitationNames(db, normalized).Select(m => m.PersonId);
        return r => r.Masked ? maskedFound.Contains(r.Id) : byName.Contains(r.Id) || byCitationName.Contains(r.Id);
    }

    // Whether a person has, or has none of, these surnames, however they are cased or accented. A masked person has only
    // the surnames of the name the audience is shown, and none when it does not see their surname.
    private Expression<Func<Row, bool>> HasSurname(IEnumerable<string> surnames, bool maskedSurnamesShown, bool wanted)
    {
        string[] keys = [.. surnames.Select(TextNormalizer.Normalize).Where(k => k.Length > 0).Distinct()];
        IQueryable<PersonName> named =
            from n in db.PersonNames
            where db.NameParts.Any(part => part.PersonNameId == n.Id && SurnameTypes.Contains(part.Type) && keys.Contains(part.SearchText))
            select n;
        IQueryable<Guid> holders = named.Select(n => n.PersonId);
        IQueryable<Guid> shownNames = PreferredNameIds();
        IQueryable<Guid> maskedHolders = named.Where(n => shownNames.Contains(n.Id)).Select(n => n.PersonId);
        return r => (r.Masked ? maskedSurnamesShown && maskedHolders.Contains(r.Id) : holders.Contains(r.Id)) == wanted;
    }

    // Each person's preferred name: their first by order, then ID, the one a masked name is built from.
    private IQueryable<Guid> PreferredNameIds() =>
        db.PersonNames
            .GroupBy(n => n.PersonId)
            .Select(g => EF.Functions.ArrayAgg(g.OrderBy(n => n.Order).ThenBy(n => n.Id).Select(n => n.Id))[0]);

    // The order the query asks for. A missing value goes last in either direction, and people who tie, newest first.
    private static IQueryable<Row> Ordered(IQueryable<Row> rows, PersonListQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<Row> By<T>(Expression<Func<Row, T>> value, Expression<Func<Row, bool>>? missing = null)
        {
            IOrderedQueryable<Row> ordered = missing is null ? rows.OrderBy(r => 0) : rows.OrderBy(missing);
            ordered = descending ? ordered.ThenByDescending(value) : ordered.ThenBy(value);
            return ordered.ThenByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id);
        }

        return query.Sort switch
        {
            PersonListQuery.ByAdded => descending
                ? rows.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
                : rows.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id),
            PersonListQuery.ByName => By(r => r.SortKey, r => r.SortKey == null || r.SortKey == ""),
            PersonListQuery.BySex => By(
                r => r.Sex == Vocabulary.Female ? 0 : r.Sex == Vocabulary.Male ? 1 : 2,
                r => r.Sex == Vocabulary.Unknown),
            PersonListQuery.ByStatus => By(r => r.Living ? 0 : 1),
            PersonListQuery.ByBorn => By(r => r.Born, r => r.Born == null),
            PersonListQuery.ByDied => By(r => r.Died, r => r.Died == null),
            PersonListQuery.ByCitations => By(r => r.Citations, r => r.Citations == null),
            PersonListQuery.ByUnsourcedFacts => By(r => r.UnsourcedFacts, r => r.UnsourcedFacts == null),
            _ => By(r => r.Parents, r => r.Parents == null),
        };
    }

    // How many people the query keeps, and how many each option of the sex and status filters would keep, each counted
    // without its own filter. Sex and status have few values, so one count of the people every other filter keeps, by
    // sex and by whether they are living, gives all three; only editors and admins' counts are split by status.
    private static async Task<Tally> TallyAsync(Listing listing, PersonListQuery query, CancellationToken ct)
    {
        IQueryable<Row> others = listing.Matching(SexFacet, StatusFacet);
        List<Cell> cells = listing.ReadsStatus
            ? await others.GroupBy(r => new { r.Sex, r.Living }).Select(g => new Cell(g.Key.Sex, g.Key.Living, g.Count())).ToListAsync(ct)
            : await others.GroupBy(r => r.Sex).Select(g => new Cell(g.Key, false, g.Count())).ToListAsync(ct);

        IReadOnlyList<string> sexes = query.Sexes ?? [], statuses = query.Statuses ?? [];
        bool SexKept(Cell c) => sexes.Count == 0 || sexes.Contains(c.Sex);
        bool StatusKept(Cell c) => statuses.Count == 0 || statuses.Contains(c.Living ? LifeStatus.Living : LifeStatus.Deceased);

        Dictionary<string, int> sex = Vocabulary.Sexes.ToDictionary(s => s, s => cells.Where(c => c.Sex == s && StatusKept(c)).Sum(c => c.Count));
        Dictionary<string, int>? status = listing.ReadsStatus
            ? new()
            {
                [LifeStatus.Living] = cells.Where(c => c.Living && SexKept(c)).Sum(c => c.Count),
                [LifeStatus.Deceased] = cells.Where(c => !c.Living && SexKept(c)).Sum(c => c.Count),
            }
            : null;
        return new Tally(cells.Where(c => SexKept(c) && StatusKept(c)).Sum(c => c.Count), new PersonListFacets(sex, status));
    }

    private sealed record Cell(string Sex, bool Living, int Count);

    private sealed record Tally(int Total, PersonListFacets Facets);

    // For the people on the page whom the search found only through a citation name: how that citation wrote it.
    private async Task<Dictionary<Guid, (string? WrittenAs, string SourceTitle)>> WrittenAsAsync(Listing listing, List<PageRow> page, CancellationToken ct)
    {
        if (listing.Search is not { } normalized)
        {
            return [];
        }

        Guid[] unmasked = [.. page.Where(r => !r.Masked).Select(r => r.Id)];
        HashSet<Guid> byName = [.. await db.PersonNames.AsNoTracking()
            .Where(n => unmasked.Contains(n.PersonId) && n.SearchText.Contains(normalized))
            .Select(n => n.PersonId)
            .Distinct()
            .ToListAsync(ct)];
        return await SearchService.WrittenAsAsync(db, normalized, [.. unmasked.Where(id => !byName.Contains(id))], ct);
    }

    // value(row) tested by test, as one expression a query can translate.
    private static Expression<Func<Row, bool>> Compose<T>(Expression<Func<Row, T>> value, Expression<Func<T, bool>> test) =>
        Expression.Lambda<Func<Row, bool>>(
            ReplacingExpressionVisitor.Replace(test.Parameters[0], value.Body, test.Body),
            value.Parameters);

    private sealed class Listing(IQueryable<Row> rows, AudienceRules rules, bool readsStatus, DateOnly today)
    {
        public AudienceRules Rules { get; } = rules;

        public bool ReadsStatus { get; } = readsStatus;

        public DateOnly Today { get; } = today;

        public bool MaskedSurnamesShown { get; } = rules.Settings?.Surname == Settings.AudienceSettings.Full;

        // The normalised search text, when the query searches.
        public string? Search { get; set; }

        public List<(string Facet, Expression<Func<Row, bool>> Keeps)> Filters { get; } = [];

        // The rows every filter keeps, but those of the facets named, which are being counted.
        public IQueryable<Row> Matching(params string[] leftOut) =>
            Filters.Where(f => !leftOut.Contains(f.Facet)).Aggregate(rows, (query, filter) => query.Where(filter.Keeps));
    }

    // Set by member initialisation, not a constructor, so a query can filter and sort on it after the select.
    private sealed class Row
    {
        public Guid Id { get; init; }

        public string Sex { get; init; } = "";

        public DateTimeOffset CreatedAt { get; init; }

        // Whether the audience sees this person by a masked name, which the database does not hold.
        public bool Masked { get; init; }

        // The first name as written; null for a masked person, whose name is shown as the audience's rules give it.
        public string? Name { get; init; }

        public string? SortKey { get; init; }

        // Read only when the audience is editors and admins.
        public bool Living { get; init; }

        public DateOnly? Born { get; init; }

        public bool BornByBaptism { get; init; }

        public int? BornYear { get; init; }

        public DateOnly? Died { get; init; }

        public bool DiedByBurial { get; init; }

        public int? DiedYear { get; init; }

        public int? Citations { get; init; }

        public int? UnsourcedFacts { get; init; }

        public int? Parents { get; init; }
    }

    private sealed class PageRow
    {
        public Guid Id { get; init; }

        public string Sex { get; init; } = "";

        public DateTimeOffset CreatedAt { get; init; }

        public bool Masked { get; init; }

        public string? Name { get; init; }

        public DateOnly? Born { get; init; }

        public bool BornByBaptism { get; init; }

        public DateOnly? Died { get; init; }

        public bool DiedByBurial { get; init; }

        public int? Citations { get; init; }

        public int? UnsourcedFacts { get; init; }

        public int? Parents { get; init; }
    }
}
