using System.Globalization;

using Kapwa.Core.Dates;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// What the home page's widgets read of the tree, and the starting person an admin chooses for it.
public sealed class HomeService(
    KapwaDbContext db, InstanceSettings settings, UserPreferences preferences, ReadAudience audience,
    PedigreeService pedigrees, DescendantsService descendants, TimeProvider clock)
{
    public const string OwnFamily = "own";
    public const string StartingFamily = "starting";
    public const string NoFamily = "none";

    // The reader with their parents and grandparents.
    private const int OwnGenerations = 3;

    // The starting person's children and grandchildren.
    private const int StartingGenerations = 2;

    private const int MaxDayEvents = 5;

    // A person is introduced by one of these facts.
    private static readonly string[] MeetingFactTypes =
        [Vocabulary.Birth, Vocabulary.Baptism, Vocabulary.Marriage, Vocabulary.Death, Vocabulary.Burial];

    // The starting person: the one stored while live, the person kept when that one was merged, or null. Only an admin reads
    // this, so nobody is masked.
    public async Task<RelatedPersonView?> StartingPersonAsync(CancellationToken ct) =>
        await StartingPersonIdAsync(ct) is { } personId ? (await ReadQueries.RelatedPeopleAsync(db, [personId], ct))[personId] : null;

    // Stores the starting person, or with null that there is none. A merged person's ID chooses the person kept.
    public async Task SetStartingPersonAsync(Actor actor, Guid? personId, CancellationToken ct)
    {
        Guid? person = await ReadQueries.ChosenPersonAsync(db, personId, ct);
        await settings.UpdateAsync<HomeSettings>(actor, home => home.StartingPersonId = person, ct);
    }

    // The family the reader's home page shows, with selfPersonId as the person they say they are: their own, or else the
    // starting person's. A reader from whom living people are masked is never shown their own, which would mostly be masked.
    // Nor is a starting person shown to a reader who sees them masked.
    public async Task<HomeFamilyView> FamilyAsync(Actor actor, Guid? selfPersonId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        if (selfPersonId is { } self && !rules.Masks && await pedigrees.GetAsync(actor, self, OwnGenerations, ct) is { } own)
        {
            return new HomeFamilyView(OwnFamily, null, false, own, null);
        }

        bool asksWho = selfPersonId is null && !rules.Masks && await MayAskAsync(actor, ct);
        return await StartingPersonIdAsync(ct) is { } start && !rules.IsMasked(start)
            && await descendants.GetAsync(actor, start, StartingGenerations, ct) is { } starting
                ? new HomeFamilyView(StartingFamily, await SurnameAsync(start, ct), asksWho, null, starting)
                : new HomeFamilyView(NoFamily, null, asksWho, null, null);
    }

    // The tree's events whose exact date falls on the day's month and day in an earlier year. The day is the reader's own,
    // written YYYY-MM-DD, or the server's UTC date when none is given. An event with a masked person among those it belongs to
    // is left out, so nobody in the view is masked. Accounts of one event, of the same type, people and date, count once.
    public async Task<HomeDayView> OnThisDayAsync(Actor actor, string? date, CancellationToken ct)
    {
        DateOnly day = DayOf(date);
        AudienceRules rules = await audience.ForAsync(actor, ct);
        string[] eventTypes = [.. Vocabulary.EventFactTypes];
        List<Fact> dated = await db.Facts.AsNoTracking()
            .Where(f => eventTypes.Contains(f.Type) && f.DateQualifier == Vocabulary.Exact && f.SortDate != null
                && f.SortDate.Value.Month == day.Month && f.SortDate.Value.Day == day.Day && f.SortDate.Value.Year < day.Year)
            .ToListAsync(ct);

        // A year or a month alone is stored as its first day.
        List<Fact> facts = [.. dated.Where(f => DateParser.TryParseWrittenDays(f.Date!, out DateSpan days) && days.Earliest == days.Latest)];
        Guid[] factIds = [.. facts.Select(f => f.Id)];
        ILookup<Guid, Guid> peopleOf = (await db.FactParticipants.AsNoTracking()
                .Where(p => factIds.Contains(p.FactId) && p.Role != Vocabulary.Parent)
                .OrderBy(p => p.Id)
                .Select(p => new { p.FactId, p.PersonId })
                .ToListAsync(ct))
            .ToLookup(p => p.FactId, p => p.PersonId);
        List<(Fact Fact, Guid[] People)> events =
        [
            .. facts
                .Select(f => (Fact: f, People: peopleOf[f.Id].Distinct().ToArray()))
                .Where(e => e.People.Length > 0 && rules.ShareOf(e.People) == FactShare.Whole)
                .OrderBy(e => e.Fact.Order).ThenBy(e => e.Fact.Id)
                .DistinctBy(e => (e.Fact.Type, e.Fact.SortDate, string.Join(',', e.People.Order())))
                .OrderBy(e => e.Fact.SortDate).ThenBy(e => e.Fact.Id),
        ];

        (Fact Fact, Guid[] People)[] shown = [.. events.Take(MaxDayEvents)];
        Dictionary<Guid, RelatedPersonView> people = await ReadQueries.RelatedPeopleAsync(db, shown.SelectMany(e => e.People), ct);
        Guid[] placeIds = [.. shown.Select(e => e.Fact.PlaceId).OfType<Guid>().Distinct()];
        Dictionary<Guid, string> places = await db.Places.AsNoTracking()
            .Where(p => placeIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return new HomeDayView(
            events.Count,
            [
                .. shown.Select(e => new HomeEventView(
                    e.Fact.Id,
                    e.Fact.Type,
                    ReadQueries.ViewDate(e.Fact)!,
                    [.. e.People.Select(id => people[id])],
                    e.Fact.PlaceId is { } placeId && places.TryGetValue(placeId, out string? name) ? new UntrustedPlaceName(name) : null)),
            ]);
    }

    // The person the reader meets on the day, given as for OnThisDayAsync: a different one each day, in turn, of the reader's
    // ancestors when selfPersonId says who they are and one can be introduced, or else of everyone who can. That is anyone who
    // has died and has a birth, baptism, marriage, death or burial of their own, apart from the reader and whoever is masked
    // for them. An ancestor they have only through a possible match does not count as one. Null when there is nobody.
    public async Task<Guid?> SomeoneToMeetAsync(Actor actor, string? date, Guid? selfPersonId, CancellationToken ct)
    {
        DateOnly day = DayOf(date);
        AudienceRules rules = await audience.ForAsync(actor, ct);
        DateOnly today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        Guid[] masked = [.. rules.LivingIds];
        IQueryable<Guid> eligible = ReadQueries.LifeStatuses(db, LifeStatus.Cutoff(today))
            .Where(s => s.Status == LifeStatus.Deceased && s.PersonId != selfPersonId && !masked.Contains(s.PersonId)
                && db.FactParticipants.Any(p => p.PersonId == s.PersonId && p.Role != Vocabulary.Parent
                    && db.Facts.Any(f => f.Id == p.FactId && MeetingFactTypes.Contains(f.Type))))
            .Select(s => s.PersonId);
        if (selfPersonId is { } self && await pedigrees.RecordedAsync(actor, self, PedigreeService.MaxGenerations, ct) is { } own)
        {
            Guid[] ancestors = [.. own.Slots.Where(s => s.Number > 1).Select(s => s.PersonId).Distinct()];
            if (await OfTheDayAsync(eligible.Where(id => ancestors.Contains(id)), day, ct) is { } ancestor)
            {
                return ancestor;
            }
        }

        return await OfTheDayAsync(eligible, day, ct);
    }

    // The one of these people whose turn it is on the day, or null when there are none.
    private static async Task<Guid?> OfTheDayAsync(IQueryable<Guid> people, DateOnly day, CancellationToken ct)
    {
        int count = await people.CountAsync(ct);
        return count == 0
            ? null
            : await people.OrderBy(id => id).Skip(day.DayNumber % count).Select(id => (Guid?)id).FirstOrDefaultAsync(ct);
    }

    private DateOnly DayOf(string? date)
    {
        if (date is null)
        {
            return DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        }

        return DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day)
            ? day
            : throw new WriteRejectedException("invalid_value", "The date must be written YYYY-MM-DD.");
    }

    private async Task<Guid?> StartingPersonIdAsync(CancellationToken ct) =>
        (await settings.GetAsync<HomeSettings>(ct)).StartingPersonId is { } stored ? await ReadQueries.LivePersonAsync(db, stored, ct) : null;

    // Whether the actor has a session and has neither answered the question of who they are nor closed it. Nothing is stored
    // for a shared password's session, so it reads as neither.
    private async Task<bool> MayAskAsync(Actor actor, CancellationToken ct) =>
        actor != Actor.Public && !(await preferences.GetAsync<SelfPreferences>(actor.UserId, ct)).HomeCardClosed;

    // The first surname in the person's preferred name, or null when it has none.
    private async Task<string?> SurnameAsync(Guid personId, CancellationToken ct)
    {
        string[] surnameTypes = [.. Vocabulary.WholeSurnamePartTypes];
        IQueryable<Guid> preferred = db.PersonNames
            .Where(n => n.PersonId == personId)
            .OrderBy(n => n.Order).ThenBy(n => n.Id)
            .Select(n => n.Id)
            .Take(1);
        return await db.NameParts.AsNoTracking()
            .Where(p => preferred.Contains(p.PersonNameId) && surnameTypes.Contains(p.Type))
            .OrderBy(p => p.Position)
            .Select(p => p.Value)
            .FirstOrDefaultAsync(ct);
    }
}
