using System.Text.Json;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// The newest saves of tree records, read from the audit log: one change for each batch, without what the log holds of the
// records' values or of which app wrote them. It is for readers who read everything.
public sealed class ChangesService(KapwaDbContext db, ReadAudience audience)
{
    // The most changes one read gives.
    private const int MaxLimit = 20;

    // The words an action is given in.
    private const string Merged = "merged";
    private const string Added = "added";
    private const string Removed = "removed";
    private const string Changed = "changed";

    // The kinds of record a save can be about, which are those with a page, in the order they are looked for.
    private static readonly List<string> SubjectTypes =
    [
        .. RecordTypes.WithPage.OrderBy(type => type switch
        {
            RecordTypes.Citation => 0,
            RecordTypes.Person => 1,
            RecordTypes.Source => 2,
            RecordTypes.Repository => 3,
            RecordTypes.Place => 4,
            _ => 5,
        }),
    ];

    // The records a save is said to add or remove. The others are parts of one of these.
    private static readonly HashSet<string> CountedTypes =
        [.. SubjectTypes, RecordTypes.Fact, RecordTypes.Relationship, RecordTypes.Association, RecordTypes.PossibleMatch, RecordTypes.Media];

    // The newest changes first. A write by a migration or by the check for issues is none, and neither is a save of the
    // instance's settings or of an issue set aside.
    public async Task<IReadOnlyList<ChangeView>> LatestAsync(Actor actor, int limit, CancellationToken ct)
    {
        ListRules.CheckLimit(limit, MaxLimit);
        AudienceRules rules = await audience.ForAsync(actor, ct);

        IQueryable<AuditEntry> entries = db.AuditEntries.AsNoTracking()
            .Where(a => a.ClientId != Actor.MigrationClientId && a.ClientId != Actor.IssueCheckClientId
                && a.RecordType != RecordTypes.InstanceSetting && a.RecordType != RecordTypes.DismissedIssue);
        // A batch ID is a UUIDv7, so the order of the IDs is that of the saves.
        List<Guid> batchIds = await entries.Select(a => a.BatchId).Distinct().OrderByDescending(id => id).Take(limit).ToListAsync(ct);
        ILookup<Guid, AuditEntry> rows = (await entries.Where(a => batchIds.Contains(a.BatchId)).OrderBy(a => a.Sequence).ToListAsync(ct))
            .ToLookup(a => a.BatchId);

        List<Save> saves = [.. batchIds.Select(id => SaveOf([.. rows[id]]))];
        Owners owners = await OwnersAsync([.. saves.Where(s => s.Subject is null).SelectMany(s => s.Rows)], ct);
        saves = [.. saves.Select(s => s.Subject is null ? s with { Subject = OwnerOf(s.Rows, owners) } : s)];

        // The one merged is named as it was called, so it is not followed to the one kept.
        IEnumerable<RecordRef> named = saves.SelectMany(s => new[] { s.Action == Merged ? null : s.Subject, s.Into }).OfType<RecordRef>();
        Dictionary<RecordRef, NamedRecordView> names = (await RecordNames.ForAsync(db, rules, named, ct, includeDeleted: true))
            .SelectMany(r => r.From.Select(from => (from, r.View)))
            .ToDictionary(r => r.from, r => r.View);
        Guid[] userIds = [.. saves.Select(s => s.Rows[0].ActorUserId).Distinct()];
        Dictionary<Guid, string> users = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.UserName!, ct);

        return [.. saves.Select(View)];

        ChangeView View(Save save)
        {
            AuditEntry first = save.Rows[0];
            return new ChangeView(
                first.BatchId,
                first.Timestamp,
                // A session with no user reads under an ID that no user has.
                Yours: first.ActorUserId == actor.UserId,
                ThroughApp: first.ClientId != Actor.WebClientId,
                save.Action,
                save.Action == Merged ? MergedName(save) : NameOf(save.Subject),
                SubjectAdded: Has(save, AuditOperationType.Create),
                SubjectDeleted: Has(save, AuditOperationType.Delete),
                NameOf(save.Into),
                save.Counts,
                new UntrustedChangeText(users[first.ActorUserId]));
        }

        NamedRecordView? NameOf(RecordRef? record) => record is null ? null : names.GetValueOrDefault(record);

        static bool Has(Save save, AuditOperationType operation) =>
            save.Rows.Any(r => r.OperationType == operation && RefOf(r) == save.Subject);
    }

    // What the save did, by its audit rows. The subject is null when the save neither merged, created nor deleted a record with a
    // page, and is then the one its rows belong to.
    private static Save SaveOf(List<AuditEntry> rows)
    {
        if (rows.Find(r => r.OperationType == AuditOperationType.Merge) is { } merge)
        {
            string pointer = merge.RecordType == RecordTypes.Person ? nameof(Person.MergedIntoPersonId) : nameof(Place.MergedIntoPlaceId);
            return new Save(rows, Merged, RefOf(merge), new RecordRef(merge.RecordType, IdIn(merge, pointer)), []);
        }

        List<AuditEntry> created = Counted(AuditOperationType.Create);
        if (created.Count > 0)
        {
            // Places are added from the outermost in, so the last is the one meant and those before it are its path.
            AuditEntry? added = created.Where(HasPage).OrderBy(r => SubjectTypes.IndexOf(r.RecordType)).FirstOrDefault();
            if (added?.RecordType == RecordTypes.Place)
            {
                added = created.FindLast(r => r.RecordType == RecordTypes.Place);
            }

            return new Save(rows, Added, added is null ? null : RefOf(added), null, CountsOf(created));
        }

        List<AuditEntry> deleted = Counted(AuditOperationType.Delete);
        if (deleted.Count > 0)
        {
            // What hangs off a record is deleted before it.
            AuditEntry? removed = deleted.FindLast(HasPage);
            return new Save(rows, Removed, removed is null ? null : RefOf(removed), null, CountsOf(deleted));
        }

        return new Save(rows, Changed, null, null, []);

        List<AuditEntry> Counted(AuditOperationType operation) =>
            rows.FindAll(r => r.OperationType == operation && CountedTypes.Contains(r.RecordType));

        static bool HasPage(AuditEntry row) => SubjectTypes.Contains(row.RecordType);

        static Dictionary<string, int> CountsOf(List<AuditEntry> counted) =>
            counted.GroupBy(r => r.RecordType).ToDictionary(g => g.Key, g => g.Count());
    }

    // The record merged, by what it was called then. A person's names moved to the one kept in the same save, and a place keeps
    // its own.
    private static NamedRecordView MergedName(Save save)
    {
        RecordRef merged = save.Subject!;
        string? title = merged.Type == RecordTypes.Person
            ? RecordNames.NameBefore(save.Rows, merged.Id)
            : ValueIn(save.Rows.Find(r => r.OperationType == AuditOperationType.Merge)!, nameof(Place.Name)).GetString();
        return new NamedRecordView(merged.Type, merged.Id, null, null, true, new UntrustedRecordName(title, null));
    }

    // The first record with a page that the rows are of or belong to. A cited fact deleted from someone's page is about them and
    // not the citation, so the link to it counts only when nothing else does, and a fact is about the people it belongs to
    // before the parents it names.
    private static RecordRef? OwnerOf(List<AuditEntry> rows, Owners owners) =>
        rows.Select(r => (Row: r, Owner: OwnerOf(r, owners)))
            .Where(r => r.Owner is not null)
            .OrderBy(r => r.Row.RecordType == RecordTypes.CitationLink)
            .ThenBy(r => r.Row.RecordType == RecordTypes.FactParticipant
                && ValueIn(r.Row, nameof(FactParticipant.Role)).GetString() == Vocabulary.Parent)
            .ThenBy(r => SubjectTypes.IndexOf(r.Owner!.Type))
            .Select(r => r.Owner)
            .FirstOrDefault();

    private static RecordRef? OwnerOf(AuditEntry row, Owners owners)
    {
        return row.RecordType switch
        {
            string type when SubjectTypes.Contains(type) => RefOf(row),
            RecordTypes.PersonName or RecordTypes.ExternalId or RecordTypes.FactParticipant => By(RecordTypes.Person, nameof(PersonName.PersonId)),
            RecordTypes.NamePart => From(RecordTypes.Person, owners.NamePeople, IdIn(row, nameof(NamePart.PersonNameId))),
            RecordTypes.Fact => From(RecordTypes.Person, owners.FactPeople, row.RecordId),
            RecordTypes.Relationship => By(RecordTypes.Person, nameof(Relationship.ToPersonId)),
            RecordTypes.Association => By(RecordTypes.Person, nameof(Association.FromPersonId)),
            RecordTypes.PossibleMatch => By(RecordTypes.Person, nameof(PossibleMatch.FirstPersonId)),
            RecordTypes.CitationName or RecordTypes.CitationLink or RecordTypes.CitationHolding or RecordTypes.CitationTranslation
                or RecordTypes.CitationImage => By(RecordTypes.Citation, nameof(CitationName.CitationId)),
            RecordTypes.Holding or RecordTypes.Media => By(RecordTypes.Source, nameof(Holding.SourceId)),
            RecordTypes.SourceFileHolding => From(RecordTypes.Source, owners.FileSources, IdIn(row, nameof(SourceFileHolding.MediaId))),
            RecordTypes.PlaceName => By(RecordTypes.Place, nameof(PlaceName.PlaceId)),
            RecordTypes.MemoLink => By(RecordTypes.Memo, nameof(MemoLink.MemoId)),
            _ => null,
        };

        RecordRef By(string type, string property) => new(type, IdIn(row, property));

        static RecordRef? From(string type, Dictionary<Guid, Guid> owners, Guid id) =>
            owners.TryGetValue(id, out Guid owner) ? new RecordRef(type, owner) : null;
    }

    // The owners of the rows that hold only a part of the way to their record with a page. They are read whatever has been
    // deleted since.
    private async Task<Owners> OwnersAsync(List<AuditEntry> rows, CancellationToken ct)
    {
        Guid[] factIds = [.. rows.Where(r => r.RecordType == RecordTypes.Fact).Select(r => r.RecordId).Distinct()];
        Guid[] nameIds = IdsIn(RecordTypes.NamePart, nameof(NamePart.PersonNameId));
        Guid[] fileIds = IdsIn(RecordTypes.SourceFileHolding, nameof(SourceFileHolding.MediaId));

        List<FactParticipant> participants = await Deleted(db.FactParticipants).Where(p => factIds.Contains(p.FactId)).ToListAsync(ct);
        return new Owners(
            participants
                .OrderBy(p => p.DeletedAt is not null)
                .ThenBy(p => p.Role == Vocabulary.Parent)
                .ThenBy(p => p.Id)
                .GroupBy(p => p.FactId)
                .ToDictionary(g => g.Key, g => g.First().PersonId),
            await Deleted(db.PersonNames).Where(n => nameIds.Contains(n.Id)).ToDictionaryAsync(n => n.Id, n => n.PersonId, ct),
            await Deleted(db.Media).Where(m => fileIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.SourceId, ct));

        Guid[] IdsIn(string type, string property) =>
            [.. rows.Where(r => r.RecordType == type).Select(r => IdIn(r, property)).Distinct()];

        static IQueryable<T> Deleted<T>(IQueryable<T> records)
            where T : TreeRecord =>
            records.AsNoTracking().IgnoreQueryFilters([QueryFilterNames.SoftDelete]);
    }

    private static RecordRef RefOf(AuditEntry row) => new(row.RecordType, row.RecordId);

    private static Guid IdIn(AuditEntry row, string property) => ValueIn(row, property).GetGuid();

    // What the row's record held after the write, by the name of its property.
    private static JsonElement ValueIn(AuditEntry row, string property) =>
        AuditValues.Read(row.After!, property);

    // A save as its audit rows tell it, in the order they were written.
    private sealed record Save(List<AuditEntry> Rows, string Action, RecordRef? Subject, RecordRef? Into, Dictionary<string, int> Counts);

    // The person of each fact, the person of each name and the source of each file.
    private sealed record Owners(Dictionary<Guid, Guid> FactPeople, Dictionary<Guid, Guid> NamePeople, Dictionary<Guid, Guid> FileSources);
}
