using System.Text.Json;

using Kapwa.Core.Model;
using Kapwa.Core.Services;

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
                CheckText(citationLink.Quote, TextLimits.Long);
                CheckText(citationLink.Note, TextLimits.Long);
                if ((citationLink.Fact is null) == (citationLink.Relationship is null))
                {
                    throw new BatchRejectedException("invalid_value", "A citation link names exactly one of a fact and a relationship.");
                }

                break;
            case UpdateCitationLinkOperation citationLink:
                CheckText(citationLink.Quote, TextLimits.Long);
                CheckText(citationLink.Note, TextLimits.Long);
                break;
            case CreateExternalIdOperation externalId:
                CheckMember(externalId.RecordType, [PersonRecordType, CitationRecordType], "invalid_value", "The external ID's record type");
                CheckExternalId(externalId.System, externalId.Value);
                break;
        }
    }

    private async Task<Applied> ApplyLinkAsync(BatchOperation operation, BatchState state, CancellationToken ct)
    {
        switch (operation)
        {
            case CreateCitationLinkOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    Guid? factId = create.Fact is { } fact ? await ResolveAsync<Fact>(fact, state, ct) : null;
                    Guid? relationshipId = create.Relationship is { } relationship ? await ResolveAsync<Relationship>(relationship, state, ct) : null;
                    CitationLink link = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = clock.GetUtcNow(),
                        CitationId = citationId,
                        Position = create.Position,
                        FactId = factId,
                        RelationshipId = relationshipId,
                        Quote = create.Quote,
                        Note = create.Note,
                        CreatedTarget = create.CreatedTarget,
                    };
                    db.CitationLinks.Add(link);
                    return new Applied(AuditOperationType.Link, CitationLinkRecordType, link.Id, 1, null, JsonSerializer.Serialize(CitationLinkValues(link)));
                }

            case UpdateCitationLinkOperation update:
                {
                    CitationLink link = await LoadAsync<CitationLink>(update.CitationLink, state, ct);
                    object before = CitationLinkValues(link);
                    link.Quote = update.Quote;
                    link.Note = update.Note;
                    return Updated(CitationLinkRecordType, link, before, CitationLinkValues(link));
                }

            case CreateExternalIdOperation create:
                {
                    Guid recordId = create.RecordType == PersonRecordType
                        ? await ResolveAsync<Person>(create.Record, state, ct)
                        : await ResolveAsync<Citation>(create.Record, state, ct);
                    if (await db.ExternalIds.AnyAsync(e => e.System == create.System && e.Value == create.Value, ct))
                    {
                        throw ExternalIdExists();
                    }

                    ExternalId externalId = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = clock.GetUtcNow(),
                        RecordType = create.RecordType,
                        RecordId = recordId,
                        System = create.System,
                        Value = create.Value,
                    };
                    db.ExternalIds.Add(externalId);
                    return Created(ExternalIdRecordType, externalId.Id, new { recordType = externalId.RecordType, recordId, system = externalId.System, value = externalId.Value });
                }

            default:
                throw new BatchRejectedException("unknown_operation", "The operation type is not supported.");
        }
    }

    private static object CitationLinkValues(CitationLink link) =>
        new { citationId = link.CitationId, position = link.Position, factId = link.FactId, relationshipId = link.RelationshipId, quote = link.Quote, note = link.Note, createdTarget = link.CreatedTarget };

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

    private static BatchRejectedException MediaExists() =>
        new("media_exists", "The citation already holds this image.");
}