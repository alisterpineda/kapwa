using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// What more than one read service needs to build its views the same way.
internal static class ReadQueries
{
    // The memo links that are about any of the people: to one of them, to a fact they are on in any role or to a
    // relationship with them at either end.
    public static IQueryable<MemoLink> MemoLinksAbout(KapwaDbContext db, Guid[] personIds) =>
        db.MemoLinks.Where(l => (l.PersonId != null && personIds.Contains(l.PersonId.Value))
            || db.FactParticipants.Any(p => p.FactId == l.FactId && personIds.Contains(p.PersonId))
            || db.Relationships.Any(r => r.Id == l.RelationshipId && (personIds.Contains(r.FromPersonId) || personIds.Contains(r.ToPersonId))));

    // The number the next citation a memo links to takes: one past the highest the memo has given, removed links included,
    // so a number is never given twice.
    public static async Task<int> NextCitationNumberAsync(KapwaDbContext db, Guid memoId, CancellationToken ct) =>
        (await db.MemoLinks
            .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
            .Where(l => l.MemoId == memoId)
            .MaxAsync(l => l.Number, ct) ?? 0) + 1;

    // Each person's first name as written, by the names' order; a person with no name has no item.
    public static async Task<Dictionary<Guid, string?>> FirstNamesAsync(KapwaDbContext db, Guid[] personIds, CancellationToken ct)
    {
        List<PersonName> names = await db.PersonNames.AsNoTracking()
            .Where(n => personIds.Contains(n.PersonId))
            .OrderBy(n => n.Order)
            .ToListAsync(ct);
        return names.GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => (string?)g.First().NameAsWritten);
    }

    // Each person's couples, worked out by Couples.Of from their own facts of a type that begins or ends a couple.
    internal static async Task<Dictionary<Guid, IReadOnlyList<CoupleGroup>>> CouplesAsync(KapwaDbContext db, Guid[] personIds, CancellationToken ct)
    {
        string[] coupleTypes = [.. Vocabulary.CoupleFactTypes];
        var own = await OwnFactParticipants(db, personIds)
            .Join(db.Facts.AsNoTracking().Where(f => coupleTypes.Contains(f.Type)), p => p.FactId, f => f.Id, (p, f) => new { p.PersonId, Fact = f })
            .ToListAsync(ct);
        Guid[] factIds = own.Select(o => o.Fact.Id).Distinct().ToArray();
        var participants = await db.FactParticipants.AsNoTracking()
            .Where(p => factIds.Contains(p.FactId) && db.Persons.Any(q => q.Id == p.PersonId))
            .Select(p => new { p.FactId, p.PersonId, p.Role })
            .ToListAsync(ct);
        ILookup<Guid, (Guid PersonId, string Role)> participantsOf = participants
            .ToLookup(p => p.FactId, p => (p.PersonId, p.Role));

        return own
            .GroupBy(o => o.PersonId)
            .ToDictionary(
                g => g.Key,
                g => Couples.Of(
                    g.Key,
                    g.Select(o => o.Fact).DistinctBy(f => f.Id).Select(f =>
                        Couples.FactOf(g.Key, f.Id, f.Type, f.Value, ViewDate(f), f.Order, participantsOf[f.Id]))));
    }

    // The facts these people take part in, in any role, as a person's read lists them.
    public static IQueryable<Fact> FactsOf(KapwaDbContext db, Guid[] personIds) =>
        db.Facts.AsNoTracking()
            .Where(f => db.FactParticipants.Any(p => p.FactId == f.Id && personIds.Contains(p.PersonId)));

    // The relationships these people are on either side of, whatever their status, as a person's read lists them.
    public static IQueryable<Relationship> RelationshipsOf(KapwaDbContext db, Guid[] personIds) =>
        db.Relationships.AsNoTracking()
            .Where(r => personIds.Contains(r.FromPersonId) || personIds.Contains(r.ToPersonId));

    // The citations a read shows: those that are there with their source, since a private source hides the citations under it.
    public static IQueryable<Citation> ShownCitations(KapwaDbContext db) =>
        db.Citations.AsNoTracking().Where(c => db.Sources.Any(s => s.Id == c.SourceId));

    // The citations every audience that may read any can read: neither private nor under a private source.
    public static IQueryable<Citation> OpenCitations(KapwaDbContext db) =>
        ShownCitations(db).Where(c => !c.IsPrivate && db.Sources.Any(s => s.Id == c.SourceId && !s.IsPrivate));

    // The citation links a read shows: those of the citations it shows, the same ones CitationsWithSourcesAsync finds.
    public static IQueryable<CitationLink> ShownCitationLinks(KapwaDbContext db)
    {
        IQueryable<Citation> shown = ShownCitations(db);
        return db.CitationLinks.AsNoTracking().Where(l => shown.Any(c => c.Id == l.CitationId));
    }

    // A source's live holdings with the name of the repository each is at, oldest first.
    public static async Task<IReadOnlyList<HoldingView>> HoldingsOfAsync(KapwaDbContext db, Guid sourceId, CancellationToken ct)
    {
        var rows = await db.Holdings.AsNoTracking()
            .Where(h => h.SourceId == sourceId)
            .Join(db.Repositories.AsNoTracking(), h => h.RepositoryId, r => r.Id, (h, r) => new { h.Id, h.CreatedAt, h.RepositoryId, r.Name, h.Note, h.Url })
            .OrderBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .ToListAsync(ct);
        return rows.Select(x => new HoldingView(x.Id, x.RepositoryId, new UntrustedHoldingText(x.Name, x.Note, x.Url))).ToList();
    }

    // A source's live files in the natural order of their names, each with the holdings it lists.
    public static async Task<IReadOnlyList<MediaView>> SourceFilesOfAsync(KapwaDbContext db, Guid sourceId, CancellationToken ct)
    {
        List<MediaItem> media = await db.Media.AsNoTracking()
            .Where(m => m.SourceId == sourceId)
            .ToListAsync(ct);
        ILookup<Guid, Guid> holdingsOfFile = await HoldingIdsOfAsync(db, media.Select(m => m.Id).ToArray(), ct);
        return media
            .OrderBy(m => m.Name, Comparer<string?>.Create((a, b) => CompareFileNames(a, b)))
            .ThenBy(m => m.CreatedAt)
            .ThenBy(m => m.Id)
            .Select(m => MediaViewOf(m, holdingsOfFile[m.Id].ToList()))
            .ToList();
    }

    // The holdings each of these files lists, by the live links, in the order the links were made.
    public static async Task<ILookup<Guid, Guid>> HoldingIdsOfAsync(KapwaDbContext db, Guid[] mediaIds, CancellationToken ct)
    {
        var links = await db.SourceFileHoldings.AsNoTracking()
            .Where(l => mediaIds.Contains(l.MediaId))
            .OrderBy(l => l.CreatedAt)
            .ThenBy(l => l.Id)
            .Select(l => new { l.MediaId, l.HoldingId })
            .ToListAsync(ct);
        return links.ToLookup(l => l.MediaId, l => l.HoldingId);
    }

    // The live source files, each with its source; citation images are not among them.
    public static IQueryable<SourceFileRow> SourceFiles(KapwaDbContext db) =>
        from m in db.Media.AsNoTracking()
        join s in db.Sources on m.SourceId equals s.Id
        select new SourceFileRow { Media = m, Source = s };

    // Source files as search hits, the same in the list of files uploaded last and in the file search: each lists the repositories of its live holdings by name, and none when it lists no holding.
    public static async Task<List<SearchHit>> FileHitsAsync(KapwaDbContext db, IQueryable<SourceFileRow> page, CancellationToken ct)
    {
        List<SourceFileRow> rows = await page.ToListAsync(ct);
        ILookup<Guid, (Guid Id, string Name)> repositoriesOf = await RepositoriesOfFilesAsync(db, rows.Select(r => r.Media.Id).ToArray(), ct);
        return rows.Select(f =>
        {
            List<(Guid Id, string Name)> repositories = repositoriesOf[f.Media.Id].ToList();
            return new SearchHit(
                f.Media.Id,
                null,
                null,
                new UntrustedSearchHit(f.Media.Name, null, null, null, null, f.Media.OriginalFileName, f.Source.Title, repositories.Select(r => r.Name).ToList()),
                f.Media.ContentType,
                f.Media.ByteSize,
                f.Source.Id,
                repositories.Select(r => r.Id).ToList());
        }).ToList();
    }

    // The live repositories each source file came from, ordered by name then ID, deduplicated per file.
    public static async Task<ILookup<Guid, (Guid Id, string Name)>> RepositoriesOfFilesAsync(KapwaDbContext db, Guid[] mediaIds, CancellationToken ct)
    {
        var links = await (
            from l in db.SourceFileHoldings.AsNoTracking()
            join h in db.Holdings.AsNoTracking() on l.HoldingId equals h.Id
            join r in db.Repositories.AsNoTracking() on h.RepositoryId equals r.Id
            where mediaIds.Contains(l.MediaId)
            select new { l.MediaId, RepositoryId = r.Id, r.Name })
            .ToListAsync(ct);
        return links
            .Select(l => (l.MediaId, Repository: (l.RepositoryId, l.Name)))
            .Distinct()
            .OrderBy(l => l.Repository.Name, StringComparer.Ordinal)
            .ThenBy(l => l.Repository.RepositoryId)
            .ToLookup(l => l.MediaId, l => l.Repository);
    }

    // Facts with no participant in a role other than parent among the masked people: a fact shared with one is left off place views.
    public static IQueryable<Fact> VisiblePlaceFacts(KapwaDbContext db, IQueryable<Fact> facts, Guid[] maskedIds) =>
        maskedIds.Length == 0
            ? facts
            : facts.Where(f => !db.FactParticipants.Any(p => p.FactId == f.Id && p.Role != Vocabulary.Parent && maskedIds.Contains(p.PersonId)));

    // The places whose coordinates the audience is given, going by the facts to look among, or null when it is given every place's. An
    // audience that does not see everyone is told where a place is only when it sees a fact there or at a place inside it: coordinates
    // with no such fact could be a living person's home.
    public static async Task<Guid[]?> LocatedPlaceIdsAsync(KapwaDbContext db, AudienceRules rules, IQueryable<Fact> among, CancellationToken ct)
    {
        if (!rules.Masks)
        {
            return null;
        }

        Guid[] factPlaceIds = await VisiblePlaceFacts(db, among.Where(f => f.PlaceId != null), [.. rules.LivingIds])
            .Select(f => f.PlaceId!.Value)
            .Distinct()
            .ToArrayAsync(ct);
        return await PlaceBranches.AtOrAbove(db, factPlaceIds).ToArrayAsync(ct);
    }

    // The order a place's facts are listed in: by date, either way, with the undated last.
    public static IOrderedQueryable<Fact> InPlaceOrder(IQueryable<Fact> facts, bool descending)
    {
        IOrderedQueryable<Fact> dated = facts.OrderBy(f => f.SortDate == null);
        return (descending ? dated.ThenByDescending(f => f.SortDate) : dated.ThenBy(f => f.SortDate))
            .ThenBy(f => f.Type)
            .ThenBy(f => f.Order)
            .ThenBy(f => f.Id);
    }

    // The facts at a place and at every place below it.
    public static IQueryable<Fact> FactsWithin(KapwaDbContext db, Guid placeId)
    {
        IQueryable<PlaceBelow> below = PlaceBranches.Below(db, placeId);
        return db.Facts.AsNoTracking().Where(f => f.PlaceId == placeId || below.Any(b => (Guid?)b.PlaceId == f.PlaceId));
    }

    // Distinct non-parent participants per place across the given visible facts.
    public static IQueryable<PlacePersonCount> PlacePersonCounts(KapwaDbContext db, IQueryable<Fact> visibleFacts) =>
        db.FactParticipants.AsNoTracking()
            .Where(p => p.Role != Vocabulary.Parent)
            .Join(visibleFacts.Where(f => f.PlaceId != null), p => p.FactId, f => f.Id, (p, f) => new { PlaceId = f.PlaceId!.Value, p.PersonId })
            .GroupBy(x => x.PlaceId)
            .Select(g => new PlacePersonCount { PlaceId = g.Key, Count = g.Select(x => x.PersonId).Distinct().Count() });

    public sealed class PlacePersonCount
    {
        public Guid PlaceId { get; init; }

        public int Count { get; init; }
    }

    public sealed class SourceFileRow
    {
        public required MediaItem Media { get; init; }

        public required Source Source { get; init; }
    }

    // A source file's view: it names its source and the holdings it came from, and no citation.
    public static MediaView MediaViewOf(MediaItem m, IReadOnlyList<Guid> holdingIds) =>
        new(m.Id, null, null, m.SourceId, holdingIds, m.ContentType, m.ByteSize, m.Sha256, new UntrustedMediaText(m.Name, m.OriginalFileName, m.Notes));

    // A citation image's view: it names its citation and the copy it was taken from, and no source or holdings.
    public static MediaView MediaViewOf(CitationImage i) =>
        new(i.Id, i.CitationId, i.CitationHoldingId, null, [], i.ContentType, i.ByteSize, i.Sha256, new UntrustedMediaText(i.Name, i.OriginalFileName, null));

    // Natural order of names; a file with no name comes last.
    private static int CompareFileNames(string? a, string? b) =>
        a is null || b is null ? (a is null ? (b is null ? 0 : 1) : -1) : RegisterOrder.CompareNatural(a, b);

    // Each readable person's sex; a person who is not readable has no item.
    public static async Task<Dictionary<Guid, string>> SexesAsync(KapwaDbContext db, Guid[] personIds, CancellationToken ct) =>
        await db.Persons.AsNoTracking()
            .Where(p => personIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Sex, ct);

    public static DateView? ViewDate(IDated row) =>
        row is { Date: { } date, SortDate: { } sortDate, DateQualifier: { } qualifier }
            ? new DateView(date, sortDate, row.SortDateEnd, qualifier, row.Calendar)
            : null;

    // The date a citation's record was made: the citation's own normalised date, else its source's, else none.
    public static DateView? RecordDate(Citation citation, Source source) => ViewDate(citation) ?? ViewDate(source);

    // The same date of each citation a read shows, as normalised text, for a query that needs nothing else of the citation.
    public static IQueryable<CitationRecordDate> RecordDates(KapwaDbContext db) =>
        from c in ShownCitations(db)
        join s in db.Sources.AsNoTracking() on c.SourceId equals s.Id
        select new CitationRecordDate { CitationId = c.Id, Date = c.SortDate != null ? c.Date : s.Date };

    public sealed class CitationRecordDate
    {
        public Guid CitationId { get; init; }

        public string? Date { get; init; }
    }

    // The participant rows that make facts these persons' own: a fact is a person's own unless the person is on it as a parent.
    public static IQueryable<FactParticipant> OwnFactParticipants(KapwaDbContext db, Guid[] personIds) =>
        OwnFactParticipants(db).Where(p => personIds.Contains(p.PersonId));

    // The participant rows that make facts their person's own, for every person.
    public static IQueryable<FactParticipant> OwnFactParticipants(KapwaDbContext db) =>
        db.FactParticipants.AsNoTracking()
            .Where(p => !db.FactParticipants.Any(q => q.FactId == p.FactId && q.PersonId == p.PersonId && q.Role == Vocabulary.Parent));

    public sealed class PersonLifeStatus
    {
        public Guid PersonId { get; init; }

        public string Status { get; init; } = LifeStatus.Unknown;
    }

    // Every person's status, as LifeStatus.Of gives it from their stored life. The cutoff is the day 110 years back.
    public static IQueryable<PersonLifeStatus> LifeStatuses(KapwaDbContext db, DateOnly cutoff) =>
        from person in db.Persons.AsNoTracking()
        join l in db.PersonLives on person.Id equals l.PersonId into found
        from l in found.DefaultIfEmpty()
        select new PersonLifeStatus
        {
            PersonId = person.Id,
            Status = l.DeathReason != null || l.BornBy < cutoff ? LifeStatus.Deceased
                : l.BornBy != null && LifeStatus.OwnBirthTypes.Contains(l.BornByReason) ? LifeStatus.Living
                : LifeStatus.Unknown,
        };

    // The people shown as the living are: everyone not known to have died, so those whose status is unknown are among them.
    // Someone with no death or burial is known to have when their birth is more than 110 years back (before the cutoff), by
    // their own birth or baptism or, only with infersDeaths, by what it was inferred from. With a recentDeathCutoff (the day
    // the recent-deaths number of years back) they also include each person whose death is recent: its last day is on or after
    // that cutoff, or it has none and the birth is not that long ago.
    public static IQueryable<Guid> ShownAsLivingIds(KapwaDbContext db, DateOnly cutoff, DateOnly? recentDeathCutoff, bool infersDeaths)
    {
        IQueryable<PersonLife> bornLongAgo = db.PersonLives.Where(l =>
            l.BornBy < cutoff && (infersDeaths || LifeStatus.OwnBirthTypes.Contains(l.BornByReason)));
        IQueryable<PersonLife> shownInFull = recentDeathCutoff is { } recent
            ? db.PersonLives.Where(l => l.DiedBy != null ? l.DiedBy < recent : bornLongAgo.Any(b => b.PersonId == l.PersonId))
            : db.PersonLives.Where(l => l.DeathReason != null || bornLongAgo.Any(b => b.PersonId == l.PersonId));
        return db.Persons.AsNoTracking().Where(p => !shownInFull.Any(l => l.PersonId == p.Id)).Select(p => p.Id);
    }

    // The derived life status of each of these people.
    public static async Task<Dictionary<Guid, LifeStatusView>> LifeStatusesAsync(KapwaDbContext db, Guid[] personIds, DateOnly today, CancellationToken ct)
    {
        Dictionary<Guid, PersonLife> lives = await db.PersonLives.AsNoTracking()
            .Where(l => personIds.Contains(l.PersonId))
            .ToDictionaryAsync(l => l.PersonId, ct);
        return await db.Persons.AsNoTracking()
            .Where(p => personIds.Contains(p.Id))
            .Select(p => p.Id)
            .ToDictionaryAsync(id => id, id => LifeStatus.Of(lives.GetValueOrDefault(id), today), ct);
    }

    // Each person's preferred birth and death: the first fact of the type by order, then ID, that is the person's own.
    public static Task<Dictionary<Guid, (Fact? Birth, Fact? Death)>> PreferredLifeFactsAsync(KapwaDbContext db, Guid[] personIds, CancellationToken ct) =>
        PreferredFactPairsAsync(db, personIds, Vocabulary.Birth, Vocabulary.Death, ct);

    // Each person's preferred baptism and burial, chosen as their birth and death are.
    public static Task<Dictionary<Guid, (Fact? Baptism, Fact? Burial)>> PreferredStandInFactsAsync(KapwaDbContext db, Guid[] personIds, CancellationToken ct) =>
        PreferredFactPairsAsync(db, personIds, Vocabulary.Baptism, Vocabulary.Burial, ct);

    // Each person's preferred fact of each of two types, read in one query.
    private static async Task<Dictionary<Guid, (Fact?, Fact?)>> PreferredFactPairsAsync(
        KapwaDbContext db, Guid[] personIds, string firstType, string secondType, CancellationToken ct)
    {
        var rows = await OwnFactParticipants(db, personIds)
            .Join(
                db.Facts.AsNoTracking().Where(f => f.Type == firstType || f.Type == secondType),
                p => p.FactId,
                f => f.Id,
                (p, f) => new { p.PersonId, Fact = f })
            .ToListAsync(ct);
        return rows
            .GroupBy(r => r.PersonId)
            .ToDictionary(
                g => g.Key,
                g => (
                    First(g.Select(r => r.Fact), firstType),
                    First(g.Select(r => r.Fact), secondType)));

        static Fact? First(IEnumerable<Fact> facts, string type) =>
            facts.Where(f => f.Type == type).OrderBy(f => f.Order).ThenBy(f => f.Id).FirstOrDefault();
    }

    // The dates of a person's preferred birth and death that have a normalised date; none when neither has.
    public static LifeDatesView? ViewLife(Fact? birth, Fact? death)
    {
        DateView? born = birth is null ? null : ViewDate(birth);
        DateView? died = death is null ? null : ViewDate(death);
        return born is null && died is null ? null : new LifeDatesView(born, died);
    }

    // A related person as a page shows them, from the names, sexes and preferred life facts read for a set of people.
    public static RelatedPersonView ViewRelated(
        Guid id,
        Dictionary<Guid, string?> firstNames,
        Dictionary<Guid, string> sexes,
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives) =>
        new(
            id,
            sexes.GetValueOrDefault(id),
            new UntrustedName(firstNames.GetValueOrDefault(id)),
            lives.TryGetValue(id, out (Fact? Birth, Fact? Death) found) ? ViewLife(found.Birth, found.Death) : null);

    // These people as related persons, by ID, for a read that needs nothing else of them. Whoever shows them masks them.
    public static async Task<Dictionary<Guid, RelatedPersonView>> RelatedPeopleAsync(KapwaDbContext db, IEnumerable<Guid> personIds, CancellationToken ct)
    {
        Guid[] ids = personIds.Distinct().ToArray();
        Dictionary<Guid, string?> firstNames = await FirstNamesAsync(db, ids, ct);
        Dictionary<Guid, string> sexes = await SexesAsync(db, ids, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await PreferredLifeFactsAsync(db, ids, ct);
        return ids.ToDictionary(id => id, id => ViewRelated(id, firstNames, sexes, lives));
    }

    // Where in its source a citation's record is: its place in the source and its copies.
    public static CitationLocatorView ViewLocator(Citation citation, ILookup<Guid, CitationHoldingView> copies) =>
        new(new UntrustedLocatorText(citation.Locator), copies[citation.Id].ToList());

    // The live copies of these citations at their repositories, by citation, ordered by repository name then ID.
    public static async Task<ILookup<Guid, CitationHoldingView>> CopiesAsync(KapwaDbContext db, Guid[] citationIds, CancellationToken ct)
    {
        var rows = await (
            from c in db.CitationHoldings.AsNoTracking()
            join h in db.Holdings.AsNoTracking() on c.HoldingId equals h.Id
            join r in db.Repositories.AsNoTracking() on h.RepositoryId equals r.Id
            where citationIds.Contains(c.CitationId)
            orderby r.Name, c.Id
            select new { c.CitationId, c.Id, c.HoldingId, h.RepositoryId, RepositoryName = r.Name, c.Locator, c.Url, HoldingUrl = h.Url })
            .ToListAsync(ct);
        return rows.ToLookup(
            x => x.CitationId,
            x => new CitationHoldingView(x.Id, x.HoldingId, x.RepositoryId, new UntrustedCitationHoldingText(x.RepositoryName, x.Locator, x.Url, x.HoldingUrl)));
    }

    // The relationships that give these parents a child and are not disproven, by order then ID.
    public static IQueryable<Relationship> ChildRelationships(KapwaDbContext db, Guid[] parentIds) =>
        db.Relationships.AsNoTracking()
            .Where(r => parentIds.Contains(r.FromPersonId) && r.Status != Vocabulary.Disproven)
            .OrderBy(r => r.Order)
            .ThenBy(r => r.Id);

    // The relationships of every type that give these children a parent who is still a person.
    public static async Task<List<Relationship>> ParentTiesAsync(KapwaDbContext db, Guid[] childIds, CancellationToken ct) =>
        await ParentRelationships(db, childIds)
            .Where(r => db.Persons.Any(p => p.Id == r.FromPersonId))
            .ToListAsync(ct);

    // The child ties a walk of descendants follows: of a type the walk follows, to a child who is still a person.
    public static async Task<List<Relationship>> FollowedChildTiesAsync(KapwaDbContext db, Guid[] parentIds, CancellationToken ct)
    {
        List<Relationship> ties = await ChildRelationships(db, parentIds)
            .Where(r => db.Persons.Any(p => p.Id == r.ToPersonId))
            .ToListAsync(ct);
        return ties.Where(r => Lineage.Follows(r.RelationshipType)).ToList();
    }

    // People in the order siblings and children are listed: by birth with the undated last, then by name, then by ID.
    public static IOrderedEnumerable<T> OrderByBirth<T>(IEnumerable<T> people, Func<T, LifeDatesView?> life, Func<T, string?> name, Func<T, Guid> id) =>
        people
            .OrderBy(p => life(p)?.Birth is null ? 1 : 0)
            .ThenBy(p => life(p)?.Birth?.SortDate)
            .ThenBy(name, StringComparer.Ordinal)
            .ThenBy(id);

    // The relationships that give these children a parent and are not disproven, by order then ID.
    public static IQueryable<Relationship> ParentRelationships(KapwaDbContext db, Guid[] childIds) =>
        db.Relationships.AsNoTracking()
            .Where(r => childIds.Contains(r.ToPersonId) && r.Status != Vocabulary.Disproven)
            .OrderBy(r => r.Order)
            .ThenBy(r => r.Id);

    // What a fact says: its text, its participants with their sex and first names, its date and its place when the place is readable.
    public static CitedFactView ViewFact(
        Fact fact, IEnumerable<FactParticipant> participants, Dictionary<Guid, string?> firstNames, Dictionary<Guid, string> sexes, Dictionary<Guid, Place> places) =>
        new(
            new UntrustedFactText(fact.Value, fact.Notes, fact.Fields?.MilitaryForce, fact.Fields?.Unit, fact.Fields?.Rank),
            participants
                .Where(p => p.FactId == fact.Id)
                .Select(p => new FactParticipantView(p.PersonId, p.Role, sexes.GetValueOrDefault(p.PersonId), new UntrustedParticipantText(p.RoleAsWritten, firstNames.GetValueOrDefault(p.PersonId))))
                .ToList(),
            ViewDate(fact),
            fact.PlaceId is { } placeId && places.TryGetValue(placeId, out Place? place) ? ViewPlace(place) : null);

    public static PlaceView ViewPlace(Place place) => new(place.Id, place.ParentPlaceId, new UntrustedPlaceName(place.Name));

    // These facts as a read shows them, in the order given: what each says, its participants with their life dates,
    // its place, its citation links with their locators and record events, and whether it is unsourced.
    public static async Task<IReadOnlyList<FactView>> FactViewsAsync(KapwaDbContext db, IReadOnlyList<Fact> facts, CancellationToken ct)
    {
        Guid[] factIds = facts.Select(f => f.Id).ToArray();
        List<FactParticipant> participants = await db.FactParticipants.AsNoTracking()
            .Where(p => factIds.Contains(p.FactId))
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        Guid[] personIds = participants.Select(p => p.PersonId).Distinct().ToArray();
        Dictionary<Guid, string?> firstNames = await FirstNamesAsync(db, personIds, ct);
        Dictionary<Guid, string> sexes = await SexesAsync(db, personIds, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await PreferredLifeFactsAsync(db, personIds, ct);

        List<CitationLink> links = await db.CitationLinks.AsNoTracking()
            .Where(l => l.FactId != null && factIds.Contains(l.FactId.Value))
            .ToListAsync(ct);
        Guid[] citationIds = links.Select(l => l.CitationId).Distinct().ToArray();
        Dictionary<Guid, (Citation Citation, Source Source)> cited = await CitationsWithSourcesAsync(db, citationIds, ct);
        Dictionary<Guid, string> recordEvents = await RecordEventsAsync(db, citationIds, ct);
        ILookup<Guid, CitationHoldingView> copies = await CopiesAsync(db, citationIds, ct);
        CitedNames named = await CitedNamesAsync(db, citationIds, ct);

        Guid[] placeIds = facts.Where(f => f.PlaceId is not null).Select(f => f.PlaceId!.Value).Distinct().ToArray();
        Dictionary<Guid, Place> places = await db.Places.AsNoTracking()
            .Where(p => placeIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        return facts
            .Select(f =>
            {
                CitedFactView said = ViewFact(f, participants, firstNames, sexes, places);
                List<CitationLink> factLinks = [.. links.Where(l => l.FactId == f.Id)];
                return new FactView(
                    f.Id,
                    f.Type,
                    Vocabulary.FactKindOf(f.Type),
                    said.Untrusted,
                    said.Participants.Select(p => p with { Life = lives.TryGetValue(p.PersonId, out (Fact? Birth, Fact? Death) found) ? ViewLife(found.Birth, found.Death) : null }).ToList(),
                    said.Date,
                    said.Place,
                    f.Order,
                    // Any link counts, so a fact cited only by a citation the reader may not see is not called unsourced.
                    factLinks.Count == 0,
                    ViewCitationLinks(factLinks, cited, recordEvents, copies, named));
            })
            .ToList();
    }

    // The names shown with each citation, in the order the citation writes them.
    public const int NamesPerCitation = 4;

    // The views of these citation links whose citation and source are readable, by citation, then position, then ID.
    public static List<CitationLinkView> ViewCitationLinks(
        IEnumerable<CitationLink> links,
        Dictionary<Guid, (Citation Citation, Source Source)> cited,
        Dictionary<Guid, string> recordEvents,
        ILookup<Guid, CitationHoldingView> copies,
        CitedNames named) =>
        links
            .Where(l => cited.ContainsKey(l.CitationId))
            .OrderBy(l => l.CitationId)
            .ThenBy(l => l.Position)
            .ThenBy(l => l.Id)
            .Select(l =>
            {
                (Citation citation, Source source) = cited[l.CitationId];
                return new CitationLinkView(
                    l.Id,
                    citation.Id,
                    source.Id,
                    new UntrustedCitationLinkText(source.Title, named.Names[citation.Id].Take(NamesPerCitation).ToList()),
                    RecordDate(citation, source),
                    ViewLocator(citation, copies),
                    recordEvents.GetValueOrDefault(citation.Id),
                    named.Persons[citation.Id].ToList());
            })
            .ToList();

    // The live place a merged place's ID leads to, following merges in a chain; null when the ID is of no merged place,
    // or the chain ends at a place deleted without a merge. With orDeleted such a chain leads to that place.
    public static Task<Guid?> MergedPlaceAsync(KapwaDbContext db, Guid placeId, CancellationToken ct, bool orDeleted = false) =>
        MergedRecordAsync<Place>(db, placeId, p => p.MergedIntoPlaceId, orDeleted, ct);

    // The live person a merged person's ID leads to, as for a merged place.
    public static Task<Guid?> MergedPersonAsync(KapwaDbContext db, Guid personId, CancellationToken ct, bool orDeleted = false) =>
        MergedRecordAsync<Person>(db, personId, p => p.MergedIntoPersonId, orDeleted, ct);

    // The person an ID stands for: itself while live, or the person kept when it was merged; null when it leads to nobody.
    public static async Task<Guid?> LivePersonAsync(KapwaDbContext db, Guid personId, CancellationToken ct) =>
        await db.Persons.AnyAsync(p => p.Id == personId, ct) ? personId : await MergedPersonAsync(db, personId, ct);

    // The person to store when one is chosen: null for nobody, and for a merged person's ID the person kept. Refuses an ID that
    // leads to nobody.
    public static async Task<Guid?> ChosenPersonAsync(KapwaDbContext db, Guid? personId, CancellationToken ct) =>
        personId is not { } given
            ? null
            : await LivePersonAsync(db, given, ct) ?? throw new WriteRejectedException("record_not_found", "The person does not exist.");

    // Follows the pointer each merged record holds to the record kept, up to the first that is not deleted. When the last one
    // was deleted later, the ID leads to nothing, or with orDeleted to that one.
    private static async Task<Guid?> MergedRecordAsync<T>(
        KapwaDbContext db, Guid recordId, Func<T, Guid?> mergedInto, bool orDeleted, CancellationToken ct)
        where T : TreeRecord
    {
        HashSet<Guid> seen = [];
        Guid id = recordId;
        while (seen.Add(id))
        {
            T? row = await db.Set<T>().AsNoTracking()
                .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .FirstOrDefaultAsync(r => r.Id == id, ct);
            if (row is null)
            {
                return null;
            }

            if (row.DeletedAt is null)
            {
                return id == recordId ? null : id;
            }

            if (mergedInto(row) is not { } next)
            {
                return orDeleted && id != recordId ? id : null;
            }

            id = next;
        }

        return null;
    }

    // The places above one, from the given parent up to the root.
    public static async Task<List<Place>> PlacesUpFromAsync(KapwaDbContext db, Guid? parentId, CancellationToken ct) =>
        parentId is { } id ? (await PlaceChainsUpFromAsync(db, [id], ct))[id] : [];

    // The names of the places above each of these parents, the parent itself first and the root last, keyed by the parent's ID.
    public static async Task<Dictionary<Guid, IReadOnlyList<string>>> NamesUpFromAsync(KapwaDbContext db, IEnumerable<Guid?> parentIds, CancellationToken ct) =>
        (await PlaceChainsUpFromAsync(db, parentIds, ct)).ToDictionary(c => c.Key, c => (IReadOnlyList<string>)c.Value.Select(p => p.Name).ToList());

    // The names of each of these places and those above it, up to but not including the one they are within, keyed by
    // the place's ID.
    public static async Task<Dictionary<Guid, IReadOnlyList<string>>> PathsWithinAsync(KapwaDbContext db, IEnumerable<Guid> placeIds, Guid withinPlaceId, CancellationToken ct) =>
        (await PlaceChainsUpFromAsync(db, placeIds.Select(id => (Guid?)id), ct))
            .ToDictionary(c => c.Key, c => (IReadOnlyList<string>)c.Value.TakeWhile(p => p.Id != withinPlaceId).Select(p => p.Name).ToList());

    // The places above each of these parents, the parent itself first and the root last, keyed by the parent's ID. Loads
    // one level of the hierarchy per query, so many places cost as many queries as the deepest is deep.
    public static async Task<Dictionary<Guid, List<Place>>> PlaceChainsUpFromAsync(KapwaDbContext db, IEnumerable<Guid?> parentIds, CancellationToken ct)
    {
        Dictionary<Guid, Place> known = [];
        HashSet<Guid> wanted = parentIds.OfType<Guid>().ToHashSet();
        while (wanted.Count > 0)
        {
            Guid[] level = wanted.ToArray();
            List<Place> found = await db.Places.AsNoTracking().Where(p => level.Contains(p.Id)).ToListAsync(ct);
            found.ForEach(p => known[p.Id] = p);
            wanted = found.Where(p => p.ParentPlaceId is { } id && !known.ContainsKey(id)).Select(p => p.ParentPlaceId!.Value).ToHashSet();
        }

        return parentIds.OfType<Guid>().Distinct().ToDictionary(start => start, start => PlacesUpFrom(start, known, p => p.ParentPlaceId).ToList());
    }

    // The place with this ID among those known and the places above it, nearest first. The visited set stops the walk at a
    // cycle, which should never be stored.
    public static IEnumerable<T> PlacesUpFrom<T>(Guid? placeId, IReadOnlyDictionary<Guid, T> known, Func<T, Guid?> parentOf)
    {
        HashSet<Guid> seen = [];
        while (placeId is { } id && seen.Add(id) && known.TryGetValue(id, out T? place))
        {
            yield return place;
            placeId = parentOf(place);
        }
    }

    // Each citation that is still readable together with its source; a citation whose source is not readable is left out.
    public static async Task<Dictionary<Guid, (Citation Citation, Source Source)>> CitationsWithSourcesAsync(KapwaDbContext db, Guid[] citationIds, CancellationToken ct)
    {
        List<Citation> citations = await db.Citations.AsNoTracking()
            .Where(c => citationIds.Contains(c.Id))
            .ToListAsync(ct);
        Guid[] sourceIds = citations.Select(c => c.SourceId).Distinct().ToArray();
        Dictionary<Guid, Source> sources = await db.Sources.AsNoTracking()
            .Where(s => sourceIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);
        return citations
            .Where(c => sources.ContainsKey(c.SourceId))
            .ToDictionary(c => c.Id, c => (c, sources[c.SourceId]));
    }

    // The names these citations write and the persons those names are linked to, by citation.
    public static async Task<CitedNames> CitedNamesAsync(KapwaDbContext db, Guid[] citationIds, CancellationToken ct)
    {
        IQueryable<CitationName> names = db.CitationNames.Where(n => citationIds.Contains(n.CitationId));
        return new CitedNames(await NamesByCitationAsync(names, ct), await PersonsByCitationAsync(names, ct));
    }

    // The names the given citation names write, by citation, in the order each citation writes them.
    public static async Task<ILookup<Guid, string>> NamesByCitationAsync(IQueryable<CitationName> citationNames, CancellationToken ct)
    {
        var names = await citationNames.AsNoTracking()
            .Where(n => n.NameAsWritten != null)
            .OrderBy(n => n.Position)
            .ThenBy(n => n.Id)
            .Select(n => new { n.CitationId, n.NameAsWritten })
            .ToListAsync(ct);
        return names.ToLookup(n => n.CitationId, n => n.NameAsWritten!);
    }

    // The persons the given citation names are linked to, by citation, each once.
    public static async Task<ILookup<Guid, Guid>> PersonsByCitationAsync(IQueryable<CitationName> citationNames, CancellationToken ct)
    {
        var links = await citationNames.AsNoTracking()
            .Where(n => n.PersonId != null)
            .Select(n => new { n.CitationId, PersonId = n.PersonId!.Value })
            .Distinct()
            .ToListAsync(ct);
        return links.ToLookup(n => n.CitationId, n => n.PersonId);
    }

    // The type of each citation's first fact link, by position, whose fact is of an event type (Vocabulary.EventFactTypes);
    // a citation with no such link has no item.
    public static async Task<Dictionary<Guid, string>> RecordEventsAsync(KapwaDbContext db, Guid[] citationIds, CancellationToken ct)
    {
        string[] eventTypes = Vocabulary.EventFactTypes.ToArray();
        var rows = await db.CitationLinks.AsNoTracking()
            .Where(l => citationIds.Contains(l.CitationId) && l.FactId != null)
            .Join(db.Facts.Where(f => eventTypes.Contains(f.Type)), l => l.FactId, f => f.Id, (l, f) => new { l.CitationId, l.Position, LinkId = l.Id, f.Type })
            .OrderBy(x => x.Position)
            .ThenBy(x => x.LinkId)
            .ToListAsync(ct);
        return rows
            .GroupBy(x => x.CitationId)
            .ToDictionary(g => g.Key, g => g.First().Type);
    }

    // Each citation's record event, as RecordEventsAsync picks it, with the people it is about: the participants other than
    // parents of every fact of that type the citation cites, in link then participant order, each once. A citation with no
    // event fact has no item.
    public static async Task<Dictionary<Guid, RecordEventPeople>> RecordEventPeopleAsync(KapwaDbContext db, Guid[] citationIds, CancellationToken ct)
    {
        Dictionary<Guid, string> types = await RecordEventsAsync(db, citationIds, ct);
        var rows = await db.CitationLinks.AsNoTracking()
            .Where(l => citationIds.Contains(l.CitationId) && l.FactId != null)
            .Join(db.Facts, l => l.FactId, f => f.Id, (l, f) => new { l.CitationId, l.Position, LinkId = l.Id, f.Type, f.Id })
            .Join(db.FactParticipants.Where(p => p.Role != Vocabulary.Parent), x => x.Id, p => p.FactId, (x, p) => new { x.CitationId, x.Position, x.LinkId, x.Type, p.PersonId, ParticipantId = p.Id })
            .OrderBy(x => x.Position)
            .ThenBy(x => x.LinkId)
            .ThenBy(x => x.ParticipantId)
            .ToListAsync(ct);
        return types.ToDictionary(
            t => t.Key,
            t => new RecordEventPeople(
                t.Value,
                [.. rows.Where(r => r.CitationId == t.Key && r.Type == t.Value).Select(r => r.PersonId).Distinct()]));
    }
}

// A citation's record event type and the people it is about.
public sealed record RecordEventPeople(string Type, IReadOnlyList<Guid> PersonIds);

// The names citations write and the persons those names are linked to, by citation.
internal sealed record CitedNames(ILookup<Guid, string> Names, ILookup<Guid, Guid> Persons);
