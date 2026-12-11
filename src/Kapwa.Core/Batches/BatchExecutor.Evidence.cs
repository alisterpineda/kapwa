using System.Text.Json;

using Kapwa.Core.Dates;
using Kapwa.Core.Media;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor
{
    internal const string SourceRecordType = "source";
    internal const string CitationRecordType = "citation";
    internal const string CitationNameRecordType = "citation_name";
    internal const string CitationLinkRecordType = "citation_link";
    internal const string RepositoryRecordType = "repository";
    internal const string HoldingRecordType = "holding";
    internal const string PlaceRecordType = "place";
    internal const string PlaceNameRecordType = "place_name";
    internal const string NamePartRecordType = "name_part";
    internal const string ExternalIdRecordType = "external_id";
    internal const string MediaRecordType = "media";
    internal const string CitationHoldingRecordType = "citation_holding";

    // The record type each entity is audited and referenced as.
    private static readonly Dictionary<Type, string> RecordTypes = new()
    {
        [typeof(Source)] = SourceRecordType,
        [typeof(Citation)] = CitationRecordType,
        [typeof(CitationName)] = CitationNameRecordType,
        [typeof(CitationLink)] = CitationLinkRecordType,
        [typeof(CitationHolding)] = CitationHoldingRecordType,
        [typeof(Person)] = PersonRecordType,
        [typeof(PersonName)] = PersonNameRecordType,
        [typeof(Fact)] = FactRecordType,
        [typeof(FactParticipant)] = FactParticipantRecordType,
        [typeof(Relationship)] = RelationshipRecordType,
        [typeof(Repository)] = RepositoryRecordType,
        [typeof(Holding)] = HoldingRecordType,
        [typeof(Place)] = PlaceRecordType,
        [typeof(PlaceName)] = PlaceNameRecordType,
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

    private static void CheckRecordDate(string? dateAsWritten, string? date)
    {
        CheckText(dateAsWritten, TextLimits.Short);
        CheckDate(date);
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

    private static void CheckSha256(string sha256)
    {
        if (sha256 is not { Length: 64 } || !sha256.All(char.IsAsciiHexDigitLower))
        {
            throw new BatchRejectedException("invalid_media", "The hash must be 64 lowercase hex digits.");
        }
    }

    private static void ValidateEvidence(BatchOperation operation)
    {
        switch (operation)
        {
            case CreateMediaOperation media:
                CheckMember(media.ContentType, MediaSniffer.ContentTypes, "unsupported_media_type", "The media type");
                CheckText(media.Caption, TextLimits.Long);
                CheckText(media.FileName, TextLimits.Short);
                if (media.ByteSize is < 1 or > MediaSniffer.MaxBytes)
                {
                    throw new BatchRejectedException("media_too_large", $"An image holds from 1 to {MediaSniffer.MaxBytes} bytes.");
                }

                CheckSha256(media.Sha256);
                break;
            case CreateHoldingMediaOperation file:
                CheckRequiredText(file.ContentType, TextLimits.Short, "A file needs a content type.");
                CheckText(file.FileName, TextLimits.Short);
                CheckText(file.Caption, TextLimits.Long);
                if (file.ByteSize < 1)
                {
                    throw new BatchRejectedException("invalid_media", "A file holds at least 1 byte.");
                }

                CheckSha256(file.Sha256);
                break;
            case UpdateMediaOperation media:
                CheckText(media.Caption, TextLimits.Long);
                break;
            case CreateRepositoryOperation repository:
                ValidateRepository(repository.Name, repository.Notes, repository.Url);
                break;
            case UpdateRepositoryOperation repository:
                ValidateRepository(repository.Name, repository.Notes, repository.Url);
                break;
            case CreateHoldingOperation holding:
                ValidateHolding(holding.Note, holding.Url);
                break;
            case UpdateHoldingOperation holding:
                ValidateHolding(holding.Note, holding.Url);
                break;
            case CreateCitationHoldingOperation copy:
                ValidateCitationHolding(copy.Locator, copy.Url);
                break;
            case UpdateCitationHoldingOperation copy:
                ValidateCitationHolding(copy.Locator, copy.Url);
                break;
            case CreateSourceOperation source:
                ValidateSource(source.Title, source.Notes);
                CheckRecordDate(source.DateAsWritten, source.Date);
                break;
            case UpdateSourceOperation source:
                ValidateSource(source.Title, source.Notes);
                CheckRecordDate(source.DateAsWritten, source.Date);
                break;
            case CreateCitationOperation citation:
                ValidateCitation(citation.Locator, citation.Notes);
                CheckDate(citation.Date);
                break;
            case UpdateCitationOperation citation:
                ValidateCitation(citation.Locator, citation.Notes);
                CheckDate(citation.Date);
                break;
            case CreateCitationNameOperation citationName:
                CheckText(citationName.NameAsWritten, TextLimits.Short);
                CheckText(citationName.Notes, TextLimits.Notes);
                CheckNotNegative(citationName.Position, "The position");
                break;
            case UpdateCitationNameOperation citationName:
                CheckText(citationName.NameAsWritten, TextLimits.Short);
                CheckText(citationName.Notes, TextLimits.Notes);
                break;
        }
    }

    private static void ValidateRepository(string name, string? notes, string? url)
    {
        CheckText(notes, TextLimits.Notes);
        CheckText(url, TextLimits.Short);
        CheckRequiredText(name, TextLimits.Short, "A repository needs a name.");
    }

    internal static void ValidateHolding(string? note, string? url)
    {
        CheckText(note, TextLimits.Notes);
        CheckText(url, TextLimits.Short);
    }

    internal static void ValidateCitationHolding(string? locator, string? url)
    {
        CheckText(locator, TextLimits.Short);
        CheckText(url, TextLimits.Short);
    }

    private static void ValidateSource(string title, string? notes)
    {
        CheckText(notes, TextLimits.Notes);
        CheckRequiredText(title, TextLimits.Short, "A source needs a title.");
    }

    private static void ValidateCitation(string? locator, string? notes)
    {
        CheckText(notes, TextLimits.Notes);
        CheckText(locator, TextLimits.Short);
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
                // A merged place's ID stays in the hands of whoever read it before the merge: they are told where it went
                // rather than written there unasked.
                if (typeof(T) == typeof(Place) && await ReadQueries.MergedPlaceAsync(db, id, ct) is { } keptId)
                {
                    throw new BatchRejectedException("place_merged", $"The place {id} was merged into {keptId}. Use {keptId}.");
                }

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

    // A dated row's audit values: its own, then the columns of its date.
    private static Dictionary<string, object?> WithDate(Dictionary<string, object?> values, IDated row)
    {
        if (row is IRecordDated recordDated)
        {
            values["dateAsWritten"] = recordDated.DateAsWritten;
        }

        values["date"] = row.Date;
        values["sortDate"] = row.SortDate;
        values["sortDateEnd"] = row.SortDateEnd;
        values["dateQualifier"] = row.DateQualifier;
        values["calendar"] = row.Calendar;
        return values;
    }

    private static object SourceValues(Source source) =>
        WithDate(new() { ["title"] = source.Title, ["notes"] = source.Notes }, source);

    private static object RepositoryValues(Repository repository) =>
        new { name = repository.Name, notes = repository.Notes, url = repository.Url };

    private static object HoldingValues(Holding holding) =>
        new { sourceId = holding.SourceId, repositoryId = holding.RepositoryId, note = holding.Note, url = holding.Url };

    private static object CitationHoldingValues(CitationHolding copy) =>
        new { citationId = copy.CitationId, holdingId = copy.HoldingId, locator = copy.Locator, url = copy.Url };

    private static object CitationValues(Citation citation) =>
        WithDate(
            new()
            {
                ["sourceId"] = citation.SourceId,
                ["locator"] = citation.Locator,
                ["notes"] = citation.Notes,
            },
            citation);

    private static object MediaValues(MediaItem media) =>
        new { holdingId = media.HoldingId, citationHoldingId = media.CitationHoldingId, fileName = media.FileName, contentType = media.ContentType, byteSize = media.ByteSize, sha256 = media.Sha256, caption = media.Caption };

    private static string MediaSearchText(string? fileName, string? caption) =>
        TextNormalizer.Normalize(fileName ?? "") + "\n" + TextNormalizer.Normalize(caption ?? "");

    // Adds a media row on its owner, a citation copy or a holding, unless that owner already holds a live row with the same bytes.
    private async Task<Applied> AddMediaAsync(MediaItem media, CancellationToken ct)
    {
        if (await db.Media.AnyAsync(
            m => m.CitationHoldingId == media.CitationHoldingId && m.HoldingId == media.HoldingId && m.Sha256 == media.Sha256, ct))
        {
            throw MediaExists();
        }

        db.Media.Add(media);
        Dictionary<string, object?> after = new()
        {
            [media.HoldingId is null ? "citationHoldingId" : "holdingId"] = media.HoldingId ?? media.CitationHoldingId,
            ["contentType"] = media.ContentType,
            ["byteSize"] = media.ByteSize,
            ["sha256"] = media.Sha256,
            ["fileName"] = media.FileName,
            ["caption"] = media.Caption,
        };
        return Created(MediaRecordType, media.Id, after);
    }

    private static object CitationNameValues(CitationName citationName) =>
        new { citationId = citationName.CitationId, position = citationName.Position, nameAsWritten = citationName.NameAsWritten, notes = citationName.Notes, personId = citationName.PersonId };

    private async Task<Applied> ApplyEvidenceAsync(BatchOperation operation, BatchState state, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        switch (operation)
        {
            case CreateMediaOperation create:
                {
                    CitationHolding copy = await LoadAsync<CitationHolding>(create.CitationHolding, state, ct);
                    return await AddMediaAsync(
                        new MediaItem
                        {
                            CreatedAt = now,
                            CitationHoldingId = copy.Id,
                            ContentType = create.ContentType,
                            ByteSize = create.ByteSize,
                            Sha256 = create.Sha256,
                            Caption = create.Caption,
                            FileName = create.FileName,
                            SearchText = MediaSearchText(create.FileName, create.Caption),
                        },
                        ct);
                }

            case CreateHoldingMediaOperation create:
                {
                    Holding holding = await LoadAsync<Holding>(create.Holding, state, ct);
                    return await AddMediaAsync(
                        new MediaItem
                        {
                            CreatedAt = now,
                            HoldingId = holding.Id,
                            ContentType = create.ContentType,
                            ByteSize = create.ByteSize,
                            Sha256 = create.Sha256,
                            Caption = create.Caption,
                            FileName = create.FileName,
                            SearchText = MediaSearchText(create.FileName, create.Caption),
                        },
                        ct);
                }

            case UpdateMediaOperation update:
                {
                    MediaItem media = await LoadAsync<MediaItem>(update.Media, state, ct);
                    object before = MediaValues(media);
                    media.Caption = update.Caption;
                    media.SearchText = MediaSearchText(media.FileName, update.Caption);
                    return Updated(MediaRecordType, media, before, MediaValues(media));
                }

            case CreateRepositoryOperation create:
                {
                    if (await db.Repositories.AnyAsync(r => r.Name == create.Name, ct))
                    {
                        throw RepositoryExists();
                    }

                    Repository repository = new() { CreatedAt = now, Name = create.Name, Notes = create.Notes, Url = create.Url, SearchText = TextNormalizer.Normalize(create.Name) };
                    db.Repositories.Add(repository);
                    return Created(RepositoryRecordType, repository.Id, RepositoryValues(repository));
                }

            case UpdateRepositoryOperation update:
                {
                    Repository repository = await LoadAsync<Repository>(update.Repository, state, ct);
                    if (await db.Repositories.AnyAsync(r => r.Name == update.Name && r.Id != repository.Id, ct))
                    {
                        throw RepositoryExists();
                    }

                    object before = RepositoryValues(repository);
                    repository.Name = update.Name;
                    repository.Notes = update.Notes;
                    repository.Url = update.Url;
                    repository.SearchText = TextNormalizer.Normalize(update.Name);
                    return Updated(RepositoryRecordType, repository, before, RepositoryValues(repository));
                }

            case CreateHoldingOperation create:
                {
                    Guid sourceId = await ResolveAsync<Source>(create.Source, state, ct);
                    Guid repositoryId = await ResolveAsync<Repository>(create.Repository, state, ct);
                    if (await db.Holdings.AnyAsync(h => h.SourceId == sourceId && h.RepositoryId == repositoryId, ct))
                    {
                        throw HoldingExists();
                    }

                    Holding holding = new() { CreatedAt = now, SourceId = sourceId, RepositoryId = repositoryId, Note = create.Note, Url = create.Url };
                    db.Holdings.Add(holding);
                    return Created(HoldingRecordType, holding.Id, HoldingValues(holding));
                }

            case UpdateHoldingOperation update:
                {
                    Holding holding = await LoadAsync<Holding>(update.Holding, state, ct);
                    object before = HoldingValues(holding);
                    holding.Note = update.Note;
                    holding.Url = update.Url;
                    return Updated(HoldingRecordType, holding, before, HoldingValues(holding));
                }

            case CreateCitationHoldingOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    Guid holdingId = await ResolveAsync<Holding>(create.Holding, state, ct);
                    Guid citationSourceId = await db.Citations.Where(c => c.Id == citationId).Select(c => c.SourceId).SingleAsync(ct);
                    if (!await db.Holdings.AnyAsync(h => h.Id == holdingId && h.SourceId == citationSourceId, ct))
                    {
                        throw new BatchRejectedException("holding_not_of_source", "The repository does not hold the citation's source.");
                    }

                    if (await db.CitationHoldings.AnyAsync(c => c.CitationId == citationId && c.HoldingId == holdingId, ct))
                    {
                        throw CitationHoldingExists();
                    }

                    CitationHolding copy = new() { CreatedAt = now, CitationId = citationId, HoldingId = holdingId, Locator = create.Locator, Url = create.Url };
                    db.CitationHoldings.Add(copy);
                    return Created(CitationHoldingRecordType, copy.Id, CitationHoldingValues(copy));
                }

            case UpdateCitationHoldingOperation update:
                {
                    CitationHolding copy = await LoadAsync<CitationHolding>(update.CitationHolding, state, ct);
                    object before = CitationHoldingValues(copy);
                    copy.Locator = update.Locator;
                    copy.Url = update.Url;
                    return Updated(CitationHoldingRecordType, copy, before, CitationHoldingValues(copy));
                }

            case CreateSourceOperation create:
                {
                    Source source = new() { CreatedAt = now, Title = create.Title };
                    SetSource(source, create.Title, create.Notes, create.DateAsWritten, create.Date);
                    db.Sources.Add(source);
                    return Created(SourceRecordType, source.Id, SourceValues(source));
                }

            case UpdateSourceOperation update:
                {
                    Source source = await LoadAsync<Source>(update.Source, state, ct);
                    object before = SourceValues(source);
                    SetSource(source, update.Title, update.Notes, update.DateAsWritten, update.Date);
                    return Updated(SourceRecordType, source, before, SourceValues(source));
                }

            case CreateCitationOperation create:
                {
                    Guid sourceId = await ResolveAsync<Source>(create.Source, state, ct);
                    Citation citation = new() { CreatedAt = now, SourceId = sourceId };
                    SetCitation(citation, create.Locator, create.Notes, create.Date);
                    db.Citations.Add(citation);
                    return Created(CitationRecordType, citation.Id, CitationValues(citation));
                }

            case UpdateCitationOperation update:
                {
                    Citation citation = await LoadAsync<Citation>(update.Citation, state, ct);
                    object before = CitationValues(citation);
                    SetCitation(citation, update.Locator, update.Notes, update.Date);
                    return Updated(CitationRecordType, citation, before, CitationValues(citation));
                }

            case CreateCitationNameOperation create:
                {
                    Guid citationId = await ResolveAsync<Citation>(create.Citation, state, ct);
                    Guid? personId = create.Person is { } person ? await ResolveAsync<Person>(person, state, ct) : null;
                    CitationName citationName = new()
                    {
                        CreatedAt = now,
                        CitationId = citationId,
                        Position = create.Position,
                        Notes = create.Notes,
                        PersonId = personId,
                    };
                    SetCitationNameSpelling(citationName, create.NameAsWritten);
                    db.CitationNames.Add(citationName);
                    return Created(CitationNameRecordType, citationName.Id, CitationNameValues(citationName));
                }

            case UpdateCitationNameOperation update:
                {
                    CitationName citationName = await LoadAsync<CitationName>(update.CitationName, state, ct);
                    object before = CitationNameValues(citationName);
                    SetCitationNameSpelling(citationName, update.NameAsWritten);
                    citationName.Notes = update.Notes;
                    return Updated(CitationNameRecordType, citationName, before, CitationNameValues(citationName));
                }

            case LinkCitationNameOperation link:
                {
                    CitationName citationName = await LoadAsync<CitationName>(link.CitationName, state, ct);
                    Guid personId = await ResolveAsync<Person>(link.Person, state, ct);
                    if (citationName.PersonId is not null)
                    {
                        throw CitationNameAlreadyLinked();
                    }

                    object before = CitationNameValues(citationName);
                    citationName.PersonId = personId;
                    return Updated(CitationNameRecordType, citationName, before, CitationNameValues(citationName), AuditOperationType.Link);
                }

            default:
                return await ApplyConclusionAsync(operation, state, ct);
        }
    }

    private static void SetCitationNameSpelling(CitationName citationName, string? nameAsWritten)
    {
        citationName.NameAsWritten = nameAsWritten;
        citationName.SearchText = TextNormalizer.Normalize(nameAsWritten ?? "");
    }

    private static void SetSource(Source source, string title, string? notes, string? dateAsWritten, string? date)
    {
        source.Title = title;
        source.Notes = notes;
        source.DateAsWritten = dateAsWritten;
        SetDate(source, date);
        source.SearchText = TextNormalizer.Normalize(title);
    }

    private static void SetCitation(Citation citation, string? locator, string? notes, string? date)
    {
        citation.Locator = locator;
        citation.Notes = notes;
        SetDate(citation, date);
    }

    private static Applied Created(string recordType, Guid id, object after) =>
        new(AuditOperationType.Create, recordType, id, 1, null, JsonSerializer.Serialize(after));

    // Raises the row's version and reports the values before and after the change.
    private static Applied Updated(string recordType, TreeRecord row, object before, object after, AuditOperationType operationType = AuditOperationType.Update)
    {
        row.Version++;
        return new Applied(operationType, recordType, row.Id, row.Version, JsonSerializer.Serialize(before), JsonSerializer.Serialize(after));
    }

    private static BatchRejectedException CitationNameAlreadyLinked() =>
        new("already_linked", "The citation name is already linked to a person.");

    private static BatchRejectedException CitationHoldingExists() =>
        new("citation_holding_exists", "The citation already lists this repository.");
}