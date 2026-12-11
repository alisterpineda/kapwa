
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor
{
    private static void ValidateLinks(BatchOperation operation)
    {
        switch (operation)
        {
            case CreateCitationLinkOperation citationLink:
                CheckNotNegative(citationLink.Position, "The position");
                if ((citationLink.Fact is null) == (citationLink.Relationship is null))
                {
                    throw new BatchRejectedException("invalid_value", "A citation link names exactly one of a fact and a relationship.");
                }

                break;
            case DeleteRecordOperation delete:
                CheckMember(delete.RecordType, DeletableRecordTypes, "invalid_value", "The record type");
                break;
            case CreateExternalIdOperation externalId:
                CheckMember(externalId.RecordType, [RecordTypes.Person], "invalid_value", "The external ID's record type");
                CheckExternalId(externalId.System, externalId.Value);
                break;
        }
    }

    private delegate Task<Applied> Deleter(BatchExecutor executor, RecordRef record, BatchState state, CancellationToken ct);

    // How each record type that can be deleted is deleted. A type with no item here cannot be.
    private static readonly Dictionary<string, Deleter> Deleters = new()
    {
        [RecordTypes.Person] = (e, r, s, ct) => e.DeleteAsync<Person>(r, s, e.PersonInUseAsync, ct),
        [RecordTypes.PersonName] = (e, r, s, ct) => e.DeleteAsync<PersonName>(r, s, e.PersonNameInUseAsync, ct),
        [RecordTypes.NamePart] = (e, r, s, ct) => e.DeleteAsync<NamePart>(r, s, null, ct),
        [RecordTypes.Fact] = (e, r, s, ct) => e.DeleteAsync<Fact>(r, s, e.FactInUseAsync, ct),
        [RecordTypes.FactParticipant] = (e, r, s, ct) => e.DeleteAsync<FactParticipant>(r, s, null, ct),
        [RecordTypes.Relationship] = (e, r, s, ct) => e.DeleteAsync<Relationship>(r, s, e.RelationshipInUseAsync, ct),
        [RecordTypes.CitationName] = (e, r, s, ct) => e.DeleteAsync<CitationName>(r, s, null, ct),
        [RecordTypes.CitationLink] = (e, r, s, ct) => e.DeleteAsync<CitationLink>(r, s, null, ct),
        [RecordTypes.ExternalId] = (e, r, s, ct) => e.DeleteAsync<ExternalId>(r, s, null, ct),
        [RecordTypes.Place] = (e, r, s, ct) => e.DeleteAsync<Place>(r, s, e.PlaceInUseAsync, ct),
        [RecordTypes.PlaceName] = (e, r, s, ct) => e.DeleteAsync<PlaceName>(r, s, null, ct),
        [RecordTypes.Citation] = (e, r, s, ct) => e.DeleteAsync<Citation>(r, s, e.CitationInUseAsync, ct),
        [RecordTypes.Media] = (e, r, s, ct) => e.DeleteAsync<MediaItem>(r, s, null, ct),
        [RecordTypes.CitationHolding] = (e, r, s, ct) => e.DeleteAsync<CitationHolding>(r, s, e.CitationHoldingInUseAsync, ct),
        [RecordTypes.Holding] = (e, r, s, ct) => e.DeleteAsync<Holding>(r, s, e.HoldingInUseAsync, ct),
        [RecordTypes.Repository] = (e, r, s, ct) => e.DeleteAsync<Repository>(r, s, e.RepositoryInUseAsync, ct),
    };

    private static readonly string[] DeletableRecordTypes = [.. Deleters.Keys];

    private async Task<Applied> ApplyLinkAsync(BatchOperation operation, BatchState state, CancellationToken ct)
    {
        switch (operation)
        {
            case CreateCitationLinkOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    Guid? factId = create.Fact is { } fact ? await ResolveAsync<Fact>(fact, state, ct) : null;
                    Guid? relationshipId = create.Relationship is { } relationship ? await ResolveAsync<Relationship>(relationship, state, ct) : null;
                    if (await db.CitationLinks.AnyAsync(l => l.CitationId == citationId && l.FactId == factId && l.RelationshipId == relationshipId, ct))
                    {
                        throw factId is not null ? FactAlreadyCited() : RelationshipAlreadyCited();
                    }

                    CitationLink link = new()
                    {
                        CreatedAt = clock.GetUtcNow(),
                        CitationId = citationId,
                        Position = create.Position,
                        FactId = factId,
                        RelationshipId = relationshipId,
                        CreatedTarget = create.CreatedTarget,
                    };
                    db.CitationLinks.Add(link);
                    return Created(link);
                }

            case CreateExternalIdOperation create:
                {
                    Guid recordId = await ResolveAsync<Person>(create.Record, state, ct);
                    if (await db.ExternalIds.AnyAsync(e => e.System == create.System && e.Value == create.Value, ct))
                    {
                        throw ExternalIdExists();
                    }

                    ExternalId externalId = new()
                    {
                        CreatedAt = clock.GetUtcNow(),
                        RecordType = create.RecordType,
                        RecordId = recordId,
                        System = create.System,
                        Value = create.Value,
                    };
                    db.ExternalIds.Add(externalId);
                    return Created(externalId);
                }

            case DeleteRecordOperation delete:
                return await Deleters[delete.RecordType](this, delete.Record, state, ct);

            case UnlinkCitationNameOperation unlink:
                {
                    CitationName citationName = await LoadAsync<CitationName>(unlink.CitationName, state, ct);
                    if (citationName.PersonId is null)
                    {
                        throw new BatchRejectedException("not_linked", "The citation name is not linked to a person.");
                    }

                    citationName.PersonId = null;
                    return Updated(citationName);
                }

            default:
                throw new BatchRejectedException("unknown_operation", "The operation type is not supported.");
        }
    }

    // Soft-deletes a row, refused while a live row still points at it. Rows deleted earlier in the batch are
    // already saved, so the query filter hides them from the check.
    private async Task<Applied> DeleteAsync<T>(RecordRef reference, BatchState state, Func<T, Task<bool>>? inUse, CancellationToken ct)
        where T : TreeRecord
    {
        T row = await LoadAsync<T>(reference, state, ct);
        if (inUse is not null && await inUse(row))
        {
            throw new BatchRejectedException("record_in_use", $"The {RecordTypes.For(typeof(T))} is still used by other records and cannot be deleted.");
        }

        if (row is PersonName name)
        {
            run.PersonsWhoLostAName.Add(name.PersonId);
        }

        row.DeletedAt = clock.GetUtcNow();
        return Updated(row);
    }

    private async Task<bool> PersonInUseAsync(Person person) =>
        await db.PersonNames.AnyAsync(n => n.PersonId == person.Id)
        || await db.FactParticipants.AnyAsync(p => p.PersonId == person.Id)
        || await db.Relationships.AnyAsync(r => r.FromPersonId == person.Id || r.ToPersonId == person.Id)
        || await db.ExternalIds.AnyAsync(e => e.RecordType == RecordTypes.Person && e.RecordId == person.Id)
        || await db.CitationNames.AnyAsync(e => e.PersonId == person.Id);

    private Task<bool> PersonNameInUseAsync(PersonName name) =>
        db.NameParts.AnyAsync(p => p.PersonNameId == name.Id);

    private Task<bool> RelationshipInUseAsync(Relationship relationship) =>
        db.CitationLinks.AnyAsync(l => l.RelationshipId == relationship.Id);

    // The live rows that hang off a citation, by record type. A citation is in use while any is left, so deleting a citation deletes each of them first.
    internal static readonly IReadOnlyList<(string RecordType, Func<KapwaDbContext, Guid, IQueryable<Guid>> Ids)> CitationDependents =
    [
        (RecordTypes.CitationLink, (db, citationId) => db.CitationLinks.Where(l => l.CitationId == citationId).Select(l => l.Id)),
        (RecordTypes.CitationName, (db, citationId) => db.CitationNames.Where(e => e.CitationId == citationId).Select(e => e.Id)),
        (RecordTypes.Media, (db, citationId) => db.Media.Where(m => db.CitationHoldings.Any(c => c.Id == m.CitationHoldingId && c.CitationId == citationId)).Select(m => m.Id)),
        (RecordTypes.CitationHolding, (db, citationId) => db.CitationHoldings.Where(c => c.CitationId == citationId).Select(c => c.Id)),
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

    private Task<bool> CitationHoldingInUseAsync(CitationHolding copy) =>
        db.Media.AnyAsync(m => m.CitationHoldingId == copy.Id);

    private async Task<bool> HoldingInUseAsync(Holding holding) =>
        await db.CitationHoldings.AnyAsync(c => c.HoldingId == holding.Id)
        || await db.Media.AnyAsync(m => m.HoldingId == holding.Id);

    private async Task<bool> PlaceInUseAsync(Place place) =>
        await db.Facts.AnyAsync(f => f.PlaceId == place.Id)
        || await db.Places.AnyAsync(p => p.ParentPlaceId == place.Id)
        || await db.PlaceNames.AnyAsync(n => n.PlaceId == place.Id);

    private Task<bool> RepositoryInUseAsync(Repository repository) =>
        db.Holdings.AnyAsync(h => h.RepositoryId == repository.Id);

    private async Task<bool> FactInUseAsync(Fact fact) =>
        await db.FactParticipants.AnyAsync(p => p.FactId == fact.Id)
        || await db.CitationLinks.AnyAsync(l => l.FactId == fact.Id);

    private static BatchRejectedException FactAlreadyCited() => new("already_cited", "The citation already cites this fact.");

    private static BatchRejectedException RelationshipAlreadyCited() => new("already_cited", "The citation already cites this relationship.");

    // An external ID's system and value, checked as the operation that creates it checks them.
    internal static void CheckExternalId(string system, string? value)
    {
        CheckMember(system, Vocabulary.ExternalIdSystems, "invalid_value", "The external ID system");
        CheckRequiredText(value, TextLimits.Short, "An external ID needs a value.");
    }

    private static BatchRejectedException ExternalIdExists() =>
        new("external_id_exists", "The tree already has an external ID with this system and value.");

    private static BatchRejectedException RepositoryExists() =>
        new("repository_exists", "The tree already has a repository with this name.");

    private static BatchRejectedException HoldingExists() =>
        new("holding_exists", "The source already lists this repository.");

    private static BatchRejectedException MediaExists() =>
        new("media_exists", "The citation already holds this image.");
}