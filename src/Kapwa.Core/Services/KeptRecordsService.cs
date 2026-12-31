using Kapwa.Core.Reads;
using Kapwa.Core.Settings;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The records an account last opened and those it has pinned, which nobody else is told of. A shared password's session has no
// account, so its browser keeps them and only asks what they are called.
public sealed class KeptRecordsService(KapwaDbContext db, UserPreferences preferences, ReadAudience audience, TimeProvider clock)
{
    // The most records kept as last opened.
    private const int MaxRecent = 20;

    // The most pins a reader has among those they can read.
    private const int MaxPins = 50;

    // The most records one read names, which is every pin a browser may hold.
    private const int MaxNamed = 50;

    // The records the user last opened, newest first, as they may read them now.
    public async Task<IReadOnlyList<OpenedRecordView>> RecentAsync(Actor actor, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        List<OpenedRecord> opened = (await preferences.GetAsync<RecentPreferences>(actor.UserId, ct)).Records;
        // One stored twice counts as one, opened when it last was.
        Dictionary<RecordRef, DateTimeOffset> openedAt = opened.GroupBy(RefOf).ToDictionary(g => g.Key, g => g.Max(r => r.OpenedAt));
        return
        [
            .. (await RecordNames.ForAsync(db, rules, opened.Select(RefOf), ct))
                .Select(r => new OpenedRecordView(r.View, r.From.Max(from => openedAt[from]))),
        ];
    }

    // The records the user has pinned, newest first, as they may read them now.
    public async Task<IReadOnlyList<NamedRecordView>> PinsAsync(Actor actor, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        PinPreferences pins = await preferences.GetAsync<PinPreferences>(actor.UserId, ct);
        return [.. (await RecordNames.ForAsync(db, rules, pins.Records, ct)).Select(r => r.View)];
    }

    // What the records are called, each given as its type and ID with a colon between them, in the order given.
    public async Task<IReadOnlyList<AskedRecordView>> NamesAsync(Actor actor, IReadOnlyList<string> records, CancellationToken ct)
    {
        if (records.Count > MaxNamed)
        {
            throw new WriteRejectedException("invalid_value", $"Ask for at most {MaxNamed} records.");
        }

        RecordRef[] asked = [.. records.Select(Parse)];
        AudienceRules rules = await audience.ForAsync(actor, ct);
        return
        [
            .. (await RecordNames.ForAsync(db, rules, asked, ct))
                .Select(r => new AskedRecordView(r.View, [.. r.From.Select(from => from.Id)])),
        ];
    }

    // Puts the record in front of the others the user opened.
    public async Task OpenAsync(Actor actor, string? type, Guid id, CancellationToken ct)
    {
        RecordRef readable = await ReadableAsync(actor, type, id, ct);
        await preferences.UpdateAsync<RecentPreferences>(
            actor.UserId,
            async (recent, ct) =>
            {
                // It may have been merged since it was read, so it is followed again, together with those stored.
                Dictionary<RecordRef, RecordRef> kept = await RecordNames.KeptAsync(db, recent.Records.Select(RefOf).Append(readable), ct);
                RecordRef opened = kept[readable];
                recent.Records =
                [
                    new OpenedRecord(opened.Type, opened.Id, clock.GetUtcNow()),
                    .. recent.Records.Where(r => kept[RefOf(r)] != opened).Take(MaxRecent - 1),
                ];
            },
            ct);
    }

    // Puts the record in front of the user's pins, or leaves them as they are when it is among them. Pins on records that have
    // been deleted are dropped, while one the user cannot read now stays, since they may again.
    public async Task PinAsync(Actor actor, string? type, Guid id, CancellationToken ct)
    {
        RecordRef pinned = await ReadableAsync(actor, type, id, ct);
        AudienceRules rules = await audience.ForAsync(actor, ct);
        await preferences.UpdateAsync<PinPreferences>(
            actor.UserId,
            async (pins, ct) =>
            {
                Dictionary<RecordRef, RecordRef> kept = await RecordNames.KeptAsync(db, pins.Records, ct);
                HashSet<Guid> there = await UndeletedAsync([.. kept.Values.Select(r => r.Id)], ct);
                List<RecordRef> records = [.. pins.Records.Select(r => kept[r]).Where(r => there.Contains(r.Id)).Distinct()];
                if (!records.Contains(pinned))
                {
                    if ((await RecordNames.ForAsync(db, rules, records, ct)).Count >= MaxPins)
                    {
                        throw new WriteRejectedException(
                            "too_many_pins", $"You have {MaxPins} pins, the most there can be. Unpin a record to pin another.");
                    }

                    records.Insert(0, pinned);
                }

                pins.Records = records;
            },
            ct);
    }

    // Takes the record out of the user's pins, whichever ID it was pinned under. One that is not among them is no refusal.
    public async Task UnpinAsync(Actor actor, string type, Guid id, CancellationToken ct)
    {
        RecordRef given = new(CheckType(type), id);
        await preferences.UpdateAsync<PinPreferences>(
            actor.UserId,
            async (pins, ct) =>
            {
                Dictionary<RecordRef, RecordRef> kept = await RecordNames.KeptAsync(db, pins.Records.Append(given), ct);
                pins.Records.RemoveAll(r => kept[r] == kept[given]);
            },
            ct);
    }

    private static RecordRef RefOf(OpenedRecord record) => new(record.Type, record.Id);

    private static RecordRef Parse(string record) =>
        record.Split(':') is [var type, var id] && RecordTypes.WithPage.Contains(type) && Guid.TryParse(id, out Guid recordId)
            ? new RecordRef(type, recordId)
            : throw new WriteRejectedException("invalid_value", "Give each record as its type and ID, such as person:<id>.");

    private static string CheckType(string? type) =>
        type is not null && RecordTypes.WithPage.Contains(type)
            ? type
            : throw new WriteRejectedException("invalid_value", $"The type must be one of: {string.Join(", ", RecordTypes.WithPage)}.");

    // The record the ID leads to. Refuses one the actor cannot read.
    private async Task<RecordRef> ReadableAsync(Actor actor, string? type, Guid id, CancellationToken ct)
    {
        RecordRef given = new(CheckType(type), id);
        AudienceRules rules = await audience.ForAsync(actor, ct);
        return (await RecordNames.ForAsync(db, rules, [given], ct)) is [var found]
            ? new RecordRef(found.View.Type, found.View.Id)
            : throw new WriteRejectedException("record_not_found", "The record does not exist.");
    }

    // Those of the records that are there, also when the reader is not shown them.
    private async Task<HashSet<Guid>> UndeletedAsync(Guid[] ids, CancellationToken ct) =>
    [
        .. await PageRecords.Of(db)
            .IgnoreQueryFilters([QueryFilterNames.Private, QueryFilterNames.Memos])
            .Where(r => ids.Contains(r.Id))
            .Select(r => r.Id)
            .ToListAsync(ct),
    ];
}
