using System.Linq.Expressions;
using System.Text.RegularExpressions;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    private delegate Task Deleter(TreeWrites writes, Guid id, CancellationToken ct);

    // How each record type that can be deleted is deleted. A type with no item here cannot be.
    private static readonly Dictionary<string, Deleter> Deleters = new()
    {
        [RecordTypes.Person] = (w, id, ct) => w.DeleteRowAsync<Person>(id, w.PersonInUseAsync, ct),
        [RecordTypes.PersonName] = (w, id, ct) => w.DeleteRowAsync<PersonName>(id, w.PersonNameInUseAsync, ct),
        [RecordTypes.NamePart] = (w, id, ct) => w.DeleteRowAsync<NamePart>(id, null, ct),
        [RecordTypes.Fact] = (w, id, ct) => w.DeleteRowAsync<Fact>(id, w.FactInUseAsync, ct),
        [RecordTypes.FactParticipant] = (w, id, ct) => w.DeleteRowAsync<FactParticipant>(id, null, ct),
        [RecordTypes.Relationship] = (w, id, ct) => w.DeleteRowAsync<Relationship>(id, w.RelationshipInUseAsync, ct),
        [RecordTypes.Association] = (w, id, ct) => w.DeleteRowAsync<Association>(id, w.AssociationInUseAsync, ct),
        [RecordTypes.PossibleMatch] = (w, id, ct) => w.DeleteRowAsync<PossibleMatch>(id, null, ct),
        [RecordTypes.CitationName] = (w, id, ct) => w.DeleteRowAsync<CitationName>(id, null, ct),
        [RecordTypes.CitationLink] = (w, id, ct) => w.DeleteRowAsync<CitationLink>(id, null, ct),
        [RecordTypes.CitationTranslation] = (w, id, ct) => w.DeleteRowAsync<CitationTranslation>(id, null, ct),
        [RecordTypes.ExternalId] = (w, id, ct) => w.DeleteRowAsync<ExternalId>(id, null, ct),
        [RecordTypes.Place] = (w, id, ct) => w.DeleteRowAsync<Place>(id, w.PlaceInUseAsync, ct),
        [RecordTypes.PlaceName] = (w, id, ct) => w.DeleteRowAsync<PlaceName>(id, null, ct),
        [RecordTypes.Citation] = (w, id, ct) => w.DeleteRowAsync<Citation>(id, w.CitationInUseAsync, ct),
        [RecordTypes.SourceFileHolding] = (w, id, ct) => w.DeleteRowAsync<SourceFileHolding>(id, null, ct),
        [RecordTypes.Media] = (w, id, ct) => w.DeleteFileAsync(id, ct),
        [RecordTypes.CitationImage] = (w, id, ct) => w.DeleteRowAsync<CitationImage>(id, null, ct),
        [RecordTypes.CitationHolding] = async (w, id, ct) =>
        {
            await w.ClearMediaCopyAsync(id, ct);
            await w.DeleteRowAsync<CitationHolding>(id, null, ct);
        },
        [RecordTypes.Source] = (w, id, ct) => w.DeleteRowAsync<Source>(id, w.SourceInUseAsync, ct),
        [RecordTypes.Holding] = (w, id, ct) => w.DeleteRowAsync<Holding>(id, w.HoldingInUseAsync, ct),
        [RecordTypes.Repository] = (w, id, ct) => w.DeleteRowAsync<Repository>(id, w.RepositoryInUseAsync, ct),
        [RecordTypes.Memo] = (w, id, ct) => w.DeleteMemoAsync(id, ct),
        [RecordTypes.MemoLink] = (w, id, ct) => w.DeleteRowAsync<MemoLink>(id, null, ct),
    };

    private static readonly string[] DeletableRecordTypes = [.. Deleters.Keys];

    public Task<Guid> CreateCitationLinkAsync(Guid citation, int position, Guid? fact, Guid? relationship, bool createdTarget, CancellationToken ct) =>
        CreateCitationLinkAsync(citation, position, fact, relationship, null, createdTarget, ct);

    public async Task<Guid> CreateCitationLinkAsync(
        Guid citation, int position, Guid? fact, Guid? relationship, Guid? association, bool createdTarget, CancellationToken ct)
    {
        RequireRun();
        CheckNotNegative(position, "The position");
        CheckOneCitationTarget(fact, relationship, association);

        Guid citationId = await ResolveAsync<Citation>(citation, ct);
        (Guid? factId, Guid? relationshipId, Guid? associationId) = await ResolveCitationTargetAsync(fact, relationship, association, ct);
        await CheckNotCitedAsync(citationId, factId, relationshipId, associationId, null, ct);

        CitationLink link = new()
        {
            CreatedAt = clock.GetUtcNow(),
            CitationId = citationId,
            Position = position,
            FactId = factId,
            RelationshipId = relationshipId,
            AssociationId = associationId,
            CreatedTarget = createdTarget,
        };
        db.CitationLinks.Add(link);
        await db.SaveChangesAsync(ct);
        return link.Id;
    }

    // Points a citation link at another target; its citation and position stay.
    public async Task MoveCitationLinkAsync(Guid citationLinkId, Guid? fact, Guid? relationship, Guid? association, CancellationToken ct)
    {
        RequireRun();
        CheckOneCitationTarget(fact, relationship, association);

        CitationLink link = await LoadAsync<CitationLink>(citationLinkId, ct);
        (Guid? factId, Guid? relationshipId, Guid? associationId) = await ResolveCitationTargetAsync(fact, relationship, association, ct);
        await CheckNotCitedAsync(link.CitationId, factId, relationshipId, associationId, link.Id, ct);
        link.FactId = factId;
        link.RelationshipId = relationshipId;
        link.AssociationId = associationId;
        MarkUpdated(link);
        await db.SaveChangesAsync(ct);
    }

    private static void CheckOneCitationTarget(Guid? fact, Guid? relationship, Guid? association)
    {
        if (new[] { fact, relationship, association }.Count(target => target is not null) != 1)
        {
            throw new WriteRejectedException("invalid_value", "A citation link names exactly one of a fact, a relationship and an association.");
        }
    }

    private async Task<(Guid? Fact, Guid? Relationship, Guid? Association)> ResolveCitationTargetAsync(
        Guid? fact, Guid? relationship, Guid? association, CancellationToken ct) =>
        (fact is { } factId ? await ResolveAsync<Fact>(factId, ct) : null,
            relationship is { } relationshipId ? await ResolveAsync<Relationship>(relationshipId, ct) : null,
            association is { } associationId ? await ResolveAsync<Association>(associationId, ct) : null);

    // Refused with already_cited when a live link of this citation, other than the one named, has this target.
    private async Task CheckNotCitedAsync(
        Guid citationId, Guid? factId, Guid? relationshipId, Guid? associationId, Guid? except, CancellationToken ct)
    {
        if (await db.CitationLinks.AnyAsync(
            l => l.CitationId == citationId && l.FactId == factId && l.RelationshipId == relationshipId && l.AssociationId == associationId
                && l.Id != except,
            ct))
        {
            throw factId is not null ? FactAlreadyCited() : relationshipId is not null ? RelationshipAlreadyCited() : AssociationAlreadyCited();
        }
    }

    public async Task<Guid> CreateExternalIdAsync(Guid person, string system, string value, CancellationToken ct)
    {
        RequireRun();
        CheckExternalId(system, value);

        Guid personId = await ResolveAsync<Person>(person, ct);
        await CheckExternalIdFreeAsync(personId, system, value, null, ct);

        ExternalId externalId = new()
        {
            CreatedAt = clock.GetUtcNow(),
            PersonId = personId,
            System = system,
            Value = value,
        };
        db.ExternalIds.Add(externalId);
        await db.SaveChangesAsync(ct);
        return externalId.Id;
    }

    // Gives an external ID a new system and value; its person stays.
    public async Task UpdateExternalIdAsync(Guid externalIdId, string system, string value, CancellationToken ct)
    {
        RequireRun();
        CheckExternalId(system, value);

        ExternalId externalId = await LoadAsync<ExternalId>(externalIdId, ct);
        await CheckExternalIdFreeAsync(externalId.PersonId, system, value, externalIdId, ct);
        externalId.System = system;
        externalId.Value = value;
        MarkUpdated(externalId);
        await db.SaveChangesAsync(ct);
    }

    public async Task MoveExternalIdAsync(Guid externalIdId, Guid person, CancellationToken ct)
    {
        RequireRun();

        ExternalId externalId = await LoadAsync<ExternalId>(externalIdId, ct);
        Guid personId = await ResolveAsync<Person>(person, ct);
        await CheckExternalIdFreeAsync(personId, externalId.System, externalId.Value, externalIdId, ct);
        externalId.PersonId = personId;
        MarkUpdated(externalId);
        await db.SaveChangesAsync(ct);
    }

    // Refused with external_id_exists when a live external ID of this person, other than the one named, has this system and value.
    private async Task CheckExternalIdFreeAsync(Guid personId, string system, string value, Guid? except, CancellationToken ct)
    {
        if (await db.ExternalIds.AnyAsync(e => e.PersonId == personId && e.System == system && e.Value == value && e.Id != except, ct))
        {
            throw ExternalIdExists();
        }
    }

    public async Task UnlinkCitationNameAsync(Guid citationNameId, CancellationToken ct)
    {
        RequireRun();

        CitationName citationName = await LoadAsync<CitationName>(citationNameId, ct);
        if (citationName.PersonId is null)
        {
            throw CitationNameNotLinked();
        }

        citationName.PersonId = null;
        MarkUpdated(citationName);
        await db.SaveChangesAsync(ct);
    }

    // Soft-deletes the record of a type that can be deleted, refused while a live row still points at it. Memos'
    // links to it do not hold it: they are removed first, and a refusal rolls their removal back with the run.
    public async Task DeleteAsync(string recordType, Guid id, CancellationToken ct)
    {
        RequireRun();
        CheckDeletableType(recordType);

        if (MemoLinksTo.TryGetValue(recordType, out Func<Guid, Expression<Func<MemoLink, bool>>>? linksTo))
        {
            await DeleteRowsAsync(linksTo(id), ct);
        }

        await Deleters[recordType](this, id, ct);
    }

    internal static void CheckDeletableType(string recordType) =>
        CheckMember(recordType, DeletableRecordTypes, "invalid_value", "The record type");

    // A file goes with the links that list its holdings, so a removed file leaves no live link.
    private async Task DeleteFileAsync(Guid id, CancellationToken ct)
    {
        await DeleteRowsAsync<SourceFileHolding>(l => l.MediaId == id, ct);
        await DeleteRowAsync<MediaItem>(id, null, ct);
    }

    // Soft-deletes the live rows that match, oldest first, for rows that nothing else can be using.
    private async Task DeleteRowsAsync<T>(Expression<Func<T, bool>> which, CancellationToken ct)
        where T : TreeRecord
    {
        List<Guid> ids = await db.Set<T>().Where(which).OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Select(r => r.Id).ToListAsync(ct);
        foreach (Guid id in ids)
        {
            await DeleteRowAsync<T>(id, null, ct);
        }
    }

    // Rows deleted earlier in the run are already saved, so the query filter hides them from the in-use check.
    private async Task DeleteRowAsync<T>(Guid id, Func<T, Task<bool>>? inUse, CancellationToken ct)
        where T : TreeRecord
    {
        T row = await LoadAsync<T>(id, ct);
        if (inUse is not null && await inUse(row))
        {
            throw new WriteRejectedException("record_in_use", $"The {RecordTypes.For(typeof(T))} is still used by other records and cannot be deleted.");
        }

        if (row is PersonName name)
        {
            run.PersonsWhoLostAName.Add(name.PersonId);
        }

        row.DeletedAt = clock.GetUtcNow();
        MarkUpdated(row);
        await db.SaveChangesAsync(ct);
    }

    private async Task<bool> PersonInUseAsync(Person person) =>
        await db.PersonNames.AnyAsync(n => n.PersonId == person.Id)
        || await db.FactParticipants.AnyAsync(p => p.PersonId == person.Id)
        || await db.Relationships.AnyAsync(r => r.FromPersonId == person.Id || r.ToPersonId == person.Id)
        || await db.Associations.AnyAsync(a => a.FromPersonId == person.Id || a.ToPersonId == person.Id)
        || await db.PossibleMatches.AnyAsync(m => m.FirstPersonId == person.Id || m.SecondPersonId == person.Id)
        || await db.ExternalIds.AnyAsync(e => e.PersonId == person.Id)
        || await db.CitationNames.AnyAsync(e => e.PersonId == person.Id);

    private Task<bool> PersonNameInUseAsync(PersonName name) =>
        db.NameParts.AnyAsync(p => p.PersonNameId == name.Id);

    private Task<bool> RelationshipInUseAsync(Relationship relationship) =>
        db.CitationLinks.AnyAsync(l => l.RelationshipId == relationship.Id);

    private Task<bool> AssociationInUseAsync(Association association) =>
        db.CitationLinks.AnyAsync(l => l.AssociationId == association.Id);

    // The live rows that hang off a citation, by record type. A citation is in use while any is left, so deleting a citation deletes each of them first.
    internal static readonly IReadOnlyList<(string RecordType, Func<KapwaDbContext, Guid, IQueryable<Guid>> Ids)> CitationDependents =
    [
        (RecordTypes.CitationLink, (db, citationId) => db.CitationLinks.Where(l => l.CitationId == citationId).Select(l => l.Id)),
        (RecordTypes.CitationName, (db, citationId) => db.CitationNames.Where(e => e.CitationId == citationId).Select(e => e.Id)),
        (RecordTypes.CitationImage, (db, citationId) => db.CitationImages.Where(i => i.CitationId == citationId).Select(i => i.Id)),
        (RecordTypes.CitationHolding, (db, citationId) => db.CitationHoldings.Where(c => c.CitationId == citationId).Select(c => c.Id)),
        (RecordTypes.CitationTranslation, (db, citationId) => db.CitationTranslations.Where(t => t.CitationId == citationId).Select(t => t.Id)),
    ];

    private async Task<bool> CitationInUseAsync(Citation citation)
    {
        foreach ((_, Func<KapwaDbContext, Guid, IQueryable<Guid>> ids) in CitationDependents)
        {
            if (await ids(db, citation.Id).AnyAsync())
            {
                return true;
            }
        }

        return false;
    }

    // True while the source has a live citation or a live file, which is what keeps a source from being deleted with its holdings.
    internal async Task<bool> SourceHasCitationsOrFilesAsync(Guid sourceId, CancellationToken ct) =>
        await db.Citations.AnyAsync(c => c.SourceId == sourceId, ct)
        || await db.Media.AnyAsync(m => m.SourceId == sourceId, ct);

    private async Task<bool> SourceInUseAsync(Source source) =>
        await SourceHasCitationsOrFilesAsync(source.Id, CancellationToken.None)
        || await db.Holdings.AnyAsync(h => h.SourceId == source.Id);

    private async Task<bool> HoldingInUseAsync(Holding holding) =>
        await db.CitationHoldings.AnyAsync(c => c.HoldingId == holding.Id)
        || await db.SourceFileHoldings.AnyAsync(l => l.HoldingId == holding.Id);

    private async Task<bool> PlaceInUseAsync(Place place) =>
        await db.Facts.AnyAsync(f => f.PlaceId == place.Id)
        || await db.Places.AnyAsync(p => p.ParentPlaceId == place.Id)
        || await db.PlaceNames.AnyAsync(n => n.PlaceId == place.Id);

    private Task<bool> RepositoryInUseAsync(Repository repository) =>
        db.Holdings.AnyAsync(h => h.RepositoryId == repository.Id);

    private async Task<bool> FactInUseAsync(Fact fact) =>
        await db.FactParticipants.AnyAsync(p => p.FactId == fact.Id)
        || await db.CitationLinks.AnyAsync(l => l.FactId == fact.Id);

    private static WriteRejectedException FactAlreadyCited() => new("already_cited", "The citation already cites this fact.");

    private static WriteRejectedException RelationshipAlreadyCited() => new("already_cited", "The citation already cites this relationship.");

    private static WriteRejectedException AssociationAlreadyCited() => new("already_cited", "The citation already cites this association.");

    // An external ID's system and value, checked as the write that creates it checks them: a FamilySearch value must be a
    // tree person ID as FamilySearch writes it, so a pasted link or a lower-case ID is refused.
    internal static void CheckExternalId(string system, string? value)
    {
        CheckMember(system, Vocabulary.ExternalIdSystems, "invalid_value", "The external ID system");
        CheckRequiredText(value, TextLimits.Short, "An external ID needs a value.");
        if (system == Vocabulary.FamilySearch && !FamilySearchPersonId().IsMatch(value!))
        {
            throw new WriteRejectedException(
                "invalid_value", "A FamilySearch ID is " + Vocabulary.FamilySearchIdShape + ", such as LZ6M-QX4, not a link.");
        }
    }

    [GeneratedRegex(Vocabulary.FamilySearchIdPattern)]
    private static partial Regex FamilySearchPersonId();

    private static WriteRejectedException ExternalIdExists() =>
        new("external_id_exists", "This person already has this external ID.");
}
