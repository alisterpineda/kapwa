using System.Text.Json;

using Kapwa.Core.Dates;
using Kapwa.Core.Media;
using Kapwa.Core.Model;
using Kapwa.Core.Templates;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor
{
    private const string SourceRecordType = "source";
    internal const string CitationRecordType = "citation";
    private const string RecordPersonRecordType = "record_person";
    private const string EntryNameRecordType = "entry_name";
    private const string CitationLinkRecordType = "citation_link";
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
        [typeof(EntryName)] = EntryNameRecordType,
        [typeof(CitationLink)] = CitationLinkRecordType,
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

    internal static void CheckText(string? value, int max)
    {
        if (value is not null && (value.Length > max || value.Contains('\0')))
        {
            throw new BatchRejectedException(
                "invalid_text",
                $"Text holds at most {max} characters and no NUL character.");
        }
    }

    private static ParsedDate? CheckDate(string? date)
    {
        if (date is null)
        {
            return null;
        }

        if (date.Length > TextLimits.Short || !DateParser.TryParse(date, out ParsedDate parsed))
        {
            throw new BatchRejectedException("invalid_date", $"The date must be {DateParser.Grammar}.");
        }

        return parsed;
    }

    private static void SetDate(IDated row, string? date)
    {
        ParsedDate? parsed = CheckDate(date);
        row.Date = date;
        row.SortDate = parsed?.SortDate;
        row.SortDateEnd = parsed?.SortDateEnd;
        row.DateQualifier = parsed?.Qualifier;
        row.Calendar = Vocabulary.Gregorian;
    }

    internal static void CheckRequiredText(string? value, int max, string message)
    {
        CheckText(value, max);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new BatchRejectedException("invalid_text", message);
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

    // Checks the fields against the template the key names and returns that template, or null when there is no key.
    private static SourceTemplate? CheckTemplate(string? templateKey, string? fields, string level)
    {
        if (templateKey is null)
        {
            if (fields is not null)
            {
                throw new BatchRejectedException("invalid_fields", "Fields need a templateKey.");
            }

            return null;
        }

        SourceTemplate? template = SourceTemplates.Find(templateKey);
        if (template is null || template.Level != level)
        {
            throw new BatchRejectedException("unknown_template", $"The {level} template key must be one of: {string.Join(", ", SourceTemplates.All.Where(t => t.Level == level).Select(t => t.Key))}.");
        }

        if (fields is null)
        {
            return template;
        }

        using JsonDocument document = JsonDocument.Parse(fields);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (!template.Fields.Contains(property.Name))
            {
                throw new BatchRejectedException("invalid_fields", $"The template {template.Key} does not define the field {property.Name}.");
            }

            if (property.Value.ValueKind != JsonValueKind.String)
            {
                throw new BatchRejectedException("invalid_fields", $"The field {property.Name} must be a string.");
            }
        }

        return template;
    }

    internal static void CheckMember(string value, IReadOnlyList<string> terms, string code, string what)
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
            case CreateMediaOperation media:
                CheckMember(media.ContentType, MediaSniffer.ContentTypes, "unsupported_media_type", "The media type");
                CheckText(media.Caption, TextLimits.Long);
                if (media.ByteSize is < 1 or > MediaSniffer.MaxBytes)
                {
                    throw new BatchRejectedException("media_too_large", $"An image holds from 1 to {MediaSniffer.MaxBytes} bytes.");
                }

                if (media.Sha256 is not { Length: 64 } || !media.Sha256.All(char.IsAsciiHexDigitLower))
                {
                    throw new BatchRejectedException("invalid_media", "The hash must be 64 lowercase hex digits.");
                }

                break;
            case CreateRepositoryOperation repository:
                CheckRequiredText(repository.Name, TextLimits.Short, "A repository needs a name.");

                break;
            case CreateSourceOperation source:
                ValidateSource(source.Title, source.TemplateKey, source.Fields, source.Notes);
                break;
            case UpdateSourceOperation source:
                ValidateSource(source.Title, source.TemplateKey, source.Fields, source.Notes);
                break;
            case CreateCitationOperation citation:
                ValidateCitation(citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber, citation.Film, citation.ImageNumber, citation.Url, citation.TemplateKey, citation.Fields, citation.HasExternalId, citation.Notes);
                break;
            case UpdateCitationOperation citation:
                ValidateCitation(citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber, citation.Film, citation.ImageNumber, citation.Url, citation.TemplateKey, citation.Fields, citation.HasExternalId, citation.Notes);
                break;
            case CreateRecordPersonOperation recordPerson:
                CheckText(recordPerson.NameAsWritten, TextLimits.Short);
                CheckNotNegative(recordPerson.Position, "The position");
                break;
            case UpdateRecordPersonOperation recordPerson:
                CheckText(recordPerson.NameAsWritten, TextLimits.Short);
                break;
            case CreateEntryNameOperation entryName:
                CheckText(entryName.NameAsWritten, TextLimits.Short);
                CheckText(entryName.Description, TextLimits.Long);
                CheckNotNegative(entryName.Position, "The position");
                break;
            case UpdateEntryNameOperation entryName:
                CheckText(entryName.NameAsWritten, TextLimits.Short);
                CheckText(entryName.Description, TextLimits.Long);
                break;
            case CreateClaimOperation claim:
                ValidateClaim(claim.Type, claim.Quality, claim.Value, claim.Informant, claim.DateAsWritten, claim.PlaceAsWritten, claim.Date);
                CheckNotNegative(claim.Position, "The position");
                break;
            case UpdateClaimOperation claim:
                ValidateClaim(claim.Type, claim.Quality, claim.Value, claim.Informant, claim.DateAsWritten, claim.PlaceAsWritten, claim.Date);
                break;
            case CreateClaimParticipantOperation participant:
                ValidateParticipant(participant.Role, participant.RoleAsWritten);
                CheckNotNegative(participant.Position, "The position");
                break;
            case UpdateClaimParticipantOperation participant:
                ValidateParticipant(participant.Role, participant.RoleAsWritten);
                break;
        }
    }

    private static void ValidateSource(string title, string? templateKey, string? fields, string? notes)
    {
        CheckText(notes, TextLimits.Notes);
        CheckRequiredText(title, TextLimits.Short, "A source needs a title.");

        CheckText(templateKey, TextLimits.Short);
        CheckFields(fields);
        CheckTemplate(templateKey, fields, SourceTemplates.SourceLevel);
    }

    private static void ValidateCitation(string? book, string? folio, string? folioSide, string? entryNumber, string? film, string? imageNumber, string? url, string? templateKey, string? fields, bool hasExternalId, string? notes)
    {
        CheckText(notes, TextLimits.Notes);
        foreach (string? text in new[] { book, folio, folioSide, entryNumber, film, imageNumber, url, templateKey })
        {
            CheckText(text, TextLimits.Short);
        }

        CheckFields(fields);
        CheckTemplate(templateKey, fields, SourceTemplates.CitationLevel);
        if (folioSide is not null)
        {
            CheckMember(folioSide, Vocabulary.FolioSides, "invalid_value", "The folio side");
        }

        if (!hasExternalId && !HasAllLocators(film, imageNumber, entryNumber))
        {
            throw new BatchRejectedException("natural_key_required", "A citation needs an external ID, or a film, an image number and an entry number.");
        }
    }

    private static void ValidateClaim(string type, string quality, string? value, string? informant, string? dateAsWritten, string? placeAsWritten, string? date)
    {
        CheckMember(type, Vocabulary.ClaimTypes, "unknown_type", "The claim type");
        CheckMember(quality, Vocabulary.InformationQualities, "invalid_value", "The information quality");
        CheckText(value, TextLimits.Long);
        CheckText(informant, TextLimits.Long);
        CheckText(dateAsWritten, TextLimits.Short);
        CheckText(placeAsWritten, TextLimits.Short);
        CheckDate(date);
    }

    private static void ValidateParticipant(string role, string? roleAsWritten)
    {
        CheckMember(role, Vocabulary.Roles, "unknown_role", "The role");
        CheckText(roleAsWritten, TextLimits.Short);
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

    // The row an update names, loaded tracked.
    private async Task<T> LoadAsync<T>(RecordRef reference, BatchState state, CancellationToken ct)
        where T : TreeRecord
    {
        Guid id = await ResolveAsync<T>(reference, state, ct);
        return await db.Set<T>().SingleAsync(e => e.Id == id, ct);
    }

    private static object SourceValues(Source source) =>
        new { title = source.Title, templateKey = source.TemplateKey, templateVersion = source.TemplateVersion, fields = source.Fields, notes = source.Notes, repositoryId = source.RepositoryId, derivedFromSourceId = source.DerivedFromSourceId };

    private static object CitationValues(Citation citation) =>
        new
        {
            sourceId = citation.SourceId,
            book = citation.Book,
            folio = citation.Folio,
            folioSide = citation.FolioSide,
            entryNumber = citation.EntryNumber,
            film = citation.Film,
            imageNumber = citation.ImageNumber,
            url = citation.Url,
            accessDate = citation.AccessDate,
            templateKey = citation.TemplateKey,
            templateVersion = citation.TemplateVersion,
            fields = citation.Fields,
            notes = citation.Notes,
        };

    private static object RecordPersonValues(RecordPerson recordPerson) =>
        new { citationId = recordPerson.CitationId, position = recordPerson.Position, nameAsWritten = recordPerson.NameAsWritten };

    private static object EntryNameValues(EntryName entryName) =>
        new { citationId = entryName.CitationId, position = entryName.Position, nameAsWritten = entryName.NameAsWritten, description = entryName.Description, personId = entryName.PersonId };

    private static object ClaimValues(Claim claim) =>
        new
        {
            citationId = claim.CitationId,
            position = claim.Position,
            type = claim.Type,
            value = claim.Value,
            dateAsWritten = claim.DateAsWritten,
            placeAsWritten = claim.PlaceAsWritten,
            informant = claim.Informant,
            quality = claim.Quality,
            date = claim.Date,
            sortDate = claim.SortDate,
            sortDateEnd = claim.SortDateEnd,
            dateQualifier = claim.DateQualifier,
            calendar = claim.Calendar,
        };

    private static object ClaimParticipantValues(ClaimParticipant participant) =>
        new { claimId = participant.ClaimId, recordPersonId = participant.RecordPersonId, role = participant.Role, roleAsWritten = participant.RoleAsWritten, isPrincipal = participant.IsPrincipal, position = participant.Position };

    private async Task<Applied> ApplyEvidenceAsync(BatchOperation operation, BatchState state, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        switch (operation)
        {
            case CreateMediaOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    if (await db.Media.AnyAsync(m => m.CitationId == citationId && m.Sha256 == create.Sha256, ct))
                    {
                        throw MediaExists();
                    }

                    MediaItem media = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = now,
                        CitationId = citationId,
                        ContentType = create.ContentType,
                        ByteSize = create.ByteSize,
                        Sha256 = create.Sha256,
                        Caption = create.Caption,
                    };
                    db.Media.Add(media);
                    return Created(MediaRecordType, media.Id, new { citationId, contentType = media.ContentType, byteSize = media.ByteSize, sha256 = media.Sha256, caption = media.Caption });
                }

            case CreateRepositoryOperation create:
                {
                    if (await db.Repositories.AnyAsync(r => r.Name == create.Name, ct))
                    {
                        throw RepositoryExists();
                    }

                    Repository repository = new() { TreeId = state.TreeId, CreatedAt = now, Name = create.Name, SearchText = TextNormalizer.Normalize(create.Name) };
                    db.Repositories.Add(repository);
                    return Created(RepositoryRecordType, repository.Id, new { name = repository.Name });
                }

            case CreateSourceOperation create:
                {
                    Source source = new() { TreeId = state.TreeId, CreatedAt = now, Title = create.Title };
                    await SetSourceAsync(source, create.Title, create.TemplateKey, create.Fields, create.Repository, create.DerivedFrom, create.Notes, state, ct);
                    db.Sources.Add(source);
                    return Created(SourceRecordType, source.Id, SourceValues(source));
                }

            case UpdateSourceOperation update:
                {
                    Source source = await LoadAsync<Source>(update.Source, state, ct);
                    object before = SourceValues(source);
                    await SetSourceAsync(source, update.Title, update.TemplateKey, update.Fields, update.Repository, update.DerivedFrom, update.Notes, state, ct);
                    return Updated(SourceRecordType, source, before, SourceValues(source));
                }

            case CreateCitationOperation create:
                {
                    Guid sourceId = await ResolveAsync<Source>(create.Source, state, ct);
                    if (HasAllLocators(create.Film, create.ImageNumber, create.EntryNumber)
                        && await CitationCollidesAsync(sourceId, create.Film, create.ImageNumber, create.EntryNumber, null, ct))
                    {
                        throw CitationExists();
                    }

                    Citation citation = new() { TreeId = state.TreeId, CreatedAt = now, SourceId = sourceId };
                    SetCitation(citation, create.Book, create.Folio, create.FolioSide, create.EntryNumber, create.Film, create.ImageNumber, create.Url, create.AccessDate, create.TemplateKey, create.Fields, create.Notes);
                    db.Citations.Add(citation);
                    return Created(CitationRecordType, citation.Id, CitationValues(citation));
                }

            case UpdateCitationOperation update:
                {
                    Citation citation = await LoadAsync<Citation>(update.Citation, state, ct);
                    if (HasAllLocators(update.Film, update.ImageNumber, update.EntryNumber)
                        && await CitationCollidesAsync(citation.SourceId, update.Film, update.ImageNumber, update.EntryNumber, citation.Id, ct))
                    {
                        throw CitationExists();
                    }

                    object before = CitationValues(citation);
                    SetCitation(citation, update.Book, update.Folio, update.FolioSide, update.EntryNumber, update.Film, update.ImageNumber, update.Url, update.AccessDate, update.TemplateKey, update.Fields, update.Notes);
                    return Updated(CitationRecordType, citation, before, CitationValues(citation));
                }

            case CreateRecordPersonOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    RecordPerson recordPerson = new() { TreeId = state.TreeId, CreatedAt = now, CitationId = citationId, Position = create.Position, NameAsWritten = create.NameAsWritten };
                    db.RecordPersons.Add(recordPerson);
                    return Created(RecordPersonRecordType, recordPerson.Id, RecordPersonValues(recordPerson));
                }

            case UpdateRecordPersonOperation update:
                {
                    RecordPerson recordPerson = await LoadAsync<RecordPerson>(update.RecordPerson, state, ct);
                    object before = RecordPersonValues(recordPerson);
                    recordPerson.NameAsWritten = update.NameAsWritten;
                    return Updated(RecordPersonRecordType, recordPerson, before, RecordPersonValues(recordPerson));
                }

            case CreateEntryNameOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    Guid? personId = create.Person is { } person ? await ResolveAsync<Person>(person, state, ct) : null;
                    EntryName entryName = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = now,
                        CitationId = citationId,
                        Position = create.Position,
                        NameAsWritten = create.NameAsWritten,
                        Description = create.Description,
                        PersonId = personId,
                    };
                    db.EntryNames.Add(entryName);
                    return Created(EntryNameRecordType, entryName.Id, EntryNameValues(entryName));
                }

            case UpdateEntryNameOperation update:
                {
                    EntryName entryName = await LoadAsync<EntryName>(update.EntryName, state, ct);
                    object before = EntryNameValues(entryName);
                    entryName.NameAsWritten = update.NameAsWritten;
                    entryName.Description = update.Description;
                    return Updated(EntryNameRecordType, entryName, before, EntryNameValues(entryName));
                }

            case LinkEntryNameOperation link:
                {
                    EntryName entryName = await LoadAsync<EntryName>(link.EntryName, state, ct);
                    Guid personId = await ResolveAsync<Person>(link.Person, state, ct);
                    if (entryName.PersonId is not null)
                    {
                        throw EntryNameAlreadyLinked();
                    }

                    object before = EntryNameValues(entryName);
                    entryName.PersonId = personId;
                    return Updated(EntryNameRecordType, entryName, before, EntryNameValues(entryName), AuditOperationType.Link);
                }

            case CreateClaimOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    Claim claim = new() { TreeId = state.TreeId, CreatedAt = now, CitationId = citationId, Position = create.Position, Type = create.Type, Quality = create.Quality };
                    SetClaim(claim, create.Value, create.DateAsWritten, create.PlaceAsWritten, create.Informant, create.Date);
                    db.Claims.Add(claim);
                    return Created(ClaimRecordType, claim.Id, ClaimValues(claim));
                }

            case UpdateClaimOperation update:
                {
                    Claim claim = await LoadAsync<Claim>(update.Claim, state, ct);
                    if (claim.Type != update.Type && await HasSupportLinkAsync(claim.Id, ct))
                    {
                        throw ClaimInUse();
                    }

                    object before = ClaimValues(claim);
                    claim.Type = update.Type;
                    claim.Quality = update.Quality;
                    SetClaim(claim, update.Value, update.DateAsWritten, update.PlaceAsWritten, update.Informant, update.Date);
                    return Updated(ClaimRecordType, claim, before, ClaimValues(claim));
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
                        Position = create.Position,
                    };
                    db.ClaimParticipants.Add(participant);
                    return Created(ClaimParticipantRecordType, participant.Id, ClaimParticipantValues(participant));
                }

            case UpdateClaimParticipantOperation update:
                {
                    ClaimParticipant participant = await LoadAsync<ClaimParticipant>(update.Participant, state, ct);
                    Guid recordPersonId = await ResolveAsync<RecordPerson>(update.RecordPerson, state, ct);
                    if ((participant.RecordPersonId != recordPersonId || participant.Role != update.Role || participant.IsPrincipal != update.IsPrincipal)
                        && await HasSupportLinkAsync(participant.ClaimId, ct))
                    {
                        throw ClaimInUse();
                    }

                    object before = ClaimParticipantValues(participant);
                    participant.RecordPersonId = recordPersonId;
                    participant.Role = update.Role;
                    participant.RoleAsWritten = update.RoleAsWritten;
                    participant.IsPrincipal = update.IsPrincipal;
                    return Updated(ClaimParticipantRecordType, participant, before, ClaimParticipantValues(participant));
                }

            default:
                return await ApplyConclusionAsync(operation, state, ct);
        }
    }

    private async Task SetSourceAsync(Source source, string title, string? templateKey, string? fields, RecordRef? repository, RecordRef? derivedFrom, string? notes, BatchState state, CancellationToken ct)
    {
        source.RepositoryId = repository is { } repositoryReference ? await ResolveAsync<Repository>(repositoryReference, state, ct) : null;
        source.DerivedFromSourceId = derivedFrom is { } derivedFromReference ? await ResolveAsync<Source>(derivedFromReference, state, ct) : null;
        source.Title = title;
        source.TemplateKey = templateKey;
        source.Fields = fields;
        source.Notes = notes;
        source.TemplateVersion = CheckTemplate(templateKey, fields, SourceTemplates.SourceLevel)?.Version;
        source.SearchText = TextNormalizer.Normalize(title);
    }

    private static void SetCitation(Citation citation, string? book, string? folio, string? folioSide, string? entryNumber, string? film, string? imageNumber, string? url, DateOnly? accessDate, string? templateKey, string? fields, string? notes)
    {
        citation.Notes = notes;
        citation.Book = book;
        citation.Folio = folio;
        citation.FolioSide = folioSide;
        citation.EntryNumber = entryNumber;
        citation.Film = film;
        citation.ImageNumber = imageNumber;
        citation.Url = url;
        citation.AccessDate = accessDate;
        citation.TemplateKey = templateKey;
        citation.TemplateVersion = CheckTemplate(templateKey, fields, SourceTemplates.CitationLevel)?.Version;
        citation.Fields = fields;
    }

    private static void SetClaim(Claim claim, string? value, string? dateAsWritten, string? placeAsWritten, string? informant, string? date)
    {
        claim.Value = value;
        claim.DateAsWritten = dateAsWritten;
        claim.PlaceAsWritten = placeAsWritten;
        claim.Informant = informant;
        SetDate(claim, date);
    }

    // Whether a citation names its place in a register: the three locators that are its natural key without an external ID.
    internal static bool HasAllLocators(string? film, string? imageNumber, string? entryNumber) =>
        !string.IsNullOrWhiteSpace(film) && !string.IsNullOrWhiteSpace(imageNumber) && !string.IsNullOrWhiteSpace(entryNumber);

    // Whether another live citation of the source holds the same film, image number and entry number.
    private Task<bool> CitationCollidesAsync(Guid sourceId, string? film, string? imageNumber, string? entryNumber, Guid? exceptId, CancellationToken ct) =>
        CitationsAtLocators(db, sourceId, film, imageNumber, entryNumber).AnyAsync(c => c.Id != exceptId, ct);

    // The live citations of a source at a film, image number and entry number: the natural key of a citation with no external ID.
    internal static IQueryable<Citation> CitationsAtLocators(KapwaDbContext db, Guid sourceId, string? film, string? imageNumber, string? entryNumber) =>
        db.Citations.Where(c => c.SourceId == sourceId && c.Film == film && c.ImageNumber == imageNumber && c.EntryNumber == entryNumber);

    private Task<bool> HasSupportLinkAsync(Guid claimId, CancellationToken ct) =>
        db.SupportLinks.AnyAsync(l => l.ClaimId == claimId, ct);

    private static Applied Created(string recordType, Guid id, object after) =>
        new(AuditOperationType.Create, recordType, id, 1, null, JsonSerializer.Serialize(after));

    // Raises the row's version and reports the values before and after the change.
    private static Applied Updated(string recordType, TreeRecord row, object before, object after, AuditOperationType operationType = AuditOperationType.Update)
    {
        row.Version++;
        return new Applied(operationType, recordType, row.Id, row.Version, JsonSerializer.Serialize(before), JsonSerializer.Serialize(after));
    }

    private static BatchRejectedException EntryNameAlreadyLinked() =>
        new("already_linked", "The entry name is already linked to a person.");

    private static BatchRejectedException CitationExists() =>
        new("citation_exists", "The source already has a citation with this film, image number and entry number.");

    private static BatchRejectedException ClaimInUse() =>
        new("claim_in_use", "The claim supports a conclusion, so its type and its participants' record-person, role and principal flag cannot change.");
}