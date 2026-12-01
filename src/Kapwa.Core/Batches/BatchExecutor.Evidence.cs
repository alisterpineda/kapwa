using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor
{
    private const string SourceRecordType = "source";
    private const string CitationRecordType = "citation";
    private const string RecordPersonRecordType = "record_person";
    private const string ClaimRecordType = "claim";
    private const string ClaimParticipantRecordType = "claim_participant";
    private const string RepositoryRecordType = "repository";
    private const string PlaceRecordType = "place";
    private const string NamePartRecordType = "name_part";
    private const string ExternalIdRecordType = "external_id";
    private const string MediaRecordType = "media";

    // The record type each entity is audited and referenced as.
    private static readonly Dictionary<Type, string> RecordTypes = new()
    {
        [typeof(Source)] = SourceRecordType,
        [typeof(Citation)] = CitationRecordType,
        [typeof(RecordPerson)] = RecordPersonRecordType,
        [typeof(Claim)] = ClaimRecordType,
        [typeof(ClaimParticipant)] = ClaimParticipantRecordType,
        [typeof(Person)] = PersonRecordType,
        [typeof(PersonName)] = PersonNameRecordType,
        [typeof(Fact)] = FactRecordType,
        [typeof(FactParticipant)] = FactParticipantRecordType,
        [typeof(Relationship)] = RelationshipRecordType,
        [typeof(Repository)] = RepositoryRecordType,
        [typeof(Place)] = PlaceRecordType,
        [typeof(NamePart)] = NamePartRecordType,
        [typeof(ExternalId)] = ExternalIdRecordType,
        [typeof(MediaItem)] = MediaRecordType,
    };

    private static void CheckText(string? value, int max)
    {
        if (value is not null && (value.Length > max || value.Contains('\0')))
        {
            throw new BatchRejectedException(
                "invalid_text",
                $"Text holds at most {max} characters and no NUL character.");
        }
    }

    private static void CheckFields(string? fields)
    {
        if (fields is null)
        {
            return;
        }

        const string message = "Fields must be a JSON object of at most 65536 characters with no \\u0000 escape.";
        if (fields.Length > TextLimits.FieldsJson || fields.Contains("\\u0000", StringComparison.Ordinal))
        {
            throw new BatchRejectedException("invalid_fields", message);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(fields);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new BatchRejectedException("invalid_fields", message);
            }

            DecodeStrings(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new BatchRejectedException("invalid_fields", message);
        }
    }

    // Decodes every name and string value, which throws on text the parser lets through but the
    // database refuses, such as an escaped lone surrogate.
    private static void DecodeStrings(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    _ = property.Name;
                    DecodeStrings(property.Value);
                }

                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    DecodeStrings(item);
                }

                break;
            case JsonValueKind.String:
                _ = element.GetString();
                break;
        }
    }

    private static void CheckMember(string value, IReadOnlyList<string> terms, string code, string what)
    {
        if (!terms.Contains(value))
        {
            throw new BatchRejectedException(code, $"{what} must be one of: {string.Join(", ", terms)}.");
        }
    }

    private static void CheckNotNegative(int value, string what)
    {
        if (value < 0)
        {
            throw new BatchRejectedException("invalid_value", $"{what} must not be negative.");
        }
    }

    private static void ValidateEvidence(BatchOperation operation)
    {
        switch (operation)
        {
            case CreateSourceOperation source:
                CheckText(source.Title, TextLimits.Short);
                if (string.IsNullOrWhiteSpace(source.Title))
                {
                    throw new BatchRejectedException("invalid_text", "A source needs a title.");
                }

                CheckText(source.TemplateKey, TextLimits.Short);
                CheckFields(source.Fields);
                break;
            case CreateCitationOperation citation:
                foreach (string? text in new[] { citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber, citation.Film, citation.ImageNumber, citation.Url, citation.TemplateKey })
                {
                    CheckText(text, TextLimits.Short);
                }

                CheckFields(citation.Fields);
                if (citation.FolioSide is not null)
                {
                    CheckMember(citation.FolioSide, Vocabulary.FolioSides, "invalid_value", "The folio side");
                }

                if (string.IsNullOrWhiteSpace(citation.Film) || string.IsNullOrWhiteSpace(citation.ImageNumber) || string.IsNullOrWhiteSpace(citation.EntryNumber))
                {
                    throw new BatchRejectedException("natural_key_required", "A citation needs a film, an image number and an entry number.");
                }

                break;
            case CreateRecordPersonOperation recordPerson:
                CheckText(recordPerson.NameAsWritten, TextLimits.Short);
                CheckNotNegative(recordPerson.Position, "The position");
                break;
            case CreateClaimOperation claim:
                CheckMember(claim.Type, Vocabulary.ClaimTypes, "unknown_type", "The claim type");
                CheckMember(claim.Quality, Vocabulary.InformationQualities, "invalid_value", "The information quality");
                CheckNotNegative(claim.Position, "The position");
                CheckText(claim.Value, TextLimits.Long);
                CheckText(claim.Informant, TextLimits.Long);
                CheckText(claim.DateAsWritten, TextLimits.Short);
                CheckText(claim.PlaceAsWritten, TextLimits.Short);
                break;
            case CreateClaimParticipantOperation participant:
                CheckMember(participant.Role, Vocabulary.Roles, "unknown_role", "The role");
                CheckText(participant.RoleAsWritten, TextLimits.Short);
                break;
        }
    }

    private async Task<Guid> ResolveAsync<T>(RecordRef reference, BatchState state, CancellationToken ct)
        where T : TreeRecord
    {
        string recordType = RecordTypes[typeof(T)];
        if (reference.Id is { } id)
        {
            if (!await db.Set<T>().AnyAsync(e => e.Id == id, ct))
            {
                throw new BatchRejectedException("record_not_found", $"The {recordType} does not exist.");
            }

            return id;
        }

        return ResolveRef(reference, recordType, state);
    }

    // The ID an earlier operation of this batch gave the record a ref names, when that operation made this record type.
    private static Guid ResolveRef(RecordRef reference, string recordType, BatchState state)
    {
        if (reference.Ref is not null && state.Created.TryGetValue(reference.Ref, out (string RecordType, Guid Id) made) && made.RecordType == recordType)
        {
            return made.Id;
        }

        throw new BatchRejectedException("invalid_ref", $"The ref {reference.Ref} does not name an earlier {recordType} operation.");
    }

    private async Task<Applied> ApplyEvidenceAsync(BatchOperation operation, BatchState state, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        switch (operation)
        {
            case CreateSourceOperation create:
                {
                    Source source = new() { TreeId = state.TreeId, CreatedAt = now, Title = create.Title, TemplateKey = create.TemplateKey, Fields = create.Fields };
                    db.Sources.Add(source);
                    return Created(SourceRecordType, source.Id, new { title = source.Title, templateKey = source.TemplateKey, fields = source.Fields });
                }

            case CreateCitationOperation create:
                {
                    Guid sourceId = await ResolveAsync<Source>(create.Source, state, ct);
                    bool exists = await db.Citations.AnyAsync(
                        c => c.SourceId == sourceId && c.Film == create.Film && c.ImageNumber == create.ImageNumber && c.EntryNumber == create.EntryNumber,
                        ct);
                    if (exists)
                    {
                        throw CitationExists();
                    }

                    Citation citation = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = now,
                        SourceId = sourceId,
                        Book = create.Book,
                        Folio = create.Folio,
                        FolioSide = create.FolioSide,
                        EntryNumber = create.EntryNumber,
                        Film = create.Film,
                        ImageNumber = create.ImageNumber,
                        Url = create.Url,
                        AccessDate = create.AccessDate,
                        TemplateKey = create.TemplateKey,
                        Fields = create.Fields,
                    };
                    db.Citations.Add(citation);
                    return Created(
                        CitationRecordType,
                        citation.Id,
                        new
                        {
                            sourceId,
                            book = citation.Book,
                            folio = citation.Folio,
                            folioSide = citation.FolioSide,
                            entryNumber = citation.EntryNumber,
                            film = citation.Film,
                            imageNumber = citation.ImageNumber,
                            url = citation.Url,
                            accessDate = citation.AccessDate,
                            templateKey = citation.TemplateKey,
                            fields = citation.Fields,
                        });
                }

            case CreateRecordPersonOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    RecordPerson recordPerson = new() { TreeId = state.TreeId, CreatedAt = now, CitationId = citationId, Position = create.Position, NameAsWritten = create.NameAsWritten };
                    db.RecordPersons.Add(recordPerson);
                    return Created(RecordPersonRecordType, recordPerson.Id, new { citationId, position = recordPerson.Position, nameAsWritten = recordPerson.NameAsWritten });
                }

            case CreateClaimOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    Claim claim = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = now,
                        CitationId = citationId,
                        Position = create.Position,
                        Type = create.Type,
                        Value = create.Value,
                        DateAsWritten = create.DateAsWritten,
                        PlaceAsWritten = create.PlaceAsWritten,
                        Informant = create.Informant,
                        Quality = create.Quality,
                    };
                    db.Claims.Add(claim);
                    return Created(
                        ClaimRecordType,
                        claim.Id,
                        new
                        {
                            citationId,
                            position = claim.Position,
                            type = claim.Type,
                            value = claim.Value,
                            dateAsWritten = claim.DateAsWritten,
                            placeAsWritten = claim.PlaceAsWritten,
                            informant = claim.Informant,
                            quality = claim.Quality,
                        });
                }

            case CreateClaimParticipantOperation create:
                {
                    Guid claimId = await ResolveAsync<Claim>(create.Claim, state, ct);
                    Guid recordPersonId = await ResolveAsync<RecordPerson>(create.RecordPerson, state, ct);
                    ClaimParticipant participant = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = now,
                        ClaimId = claimId,
                        RecordPersonId = recordPersonId,
                        Role = create.Role,
                        RoleAsWritten = create.RoleAsWritten,
                        IsPrincipal = create.IsPrincipal,
                    };
                    db.ClaimParticipants.Add(participant);
                    return Created(
                        ClaimParticipantRecordType,
                        participant.Id,
                        new { claimId, recordPersonId, role = participant.Role, roleAsWritten = participant.RoleAsWritten, isPrincipal = participant.IsPrincipal });
                }

            default:
                return await ApplyConclusionAsync(operation, state, ct);
        }
    }

    private static Applied Created(string recordType, Guid id, object after) =>
        new(AuditOperationType.Create, recordType, id, 1, null, JsonSerializer.Serialize(after));

    private static BatchRejectedException CitationExists() =>
        new("citation_exists", "The source already has a citation with this film, image number and entry number.");
}