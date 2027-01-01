using Kapwa.Core.Media;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    public async Task<Guid> CreateCitationImageAsync(
        Guid citationId, Guid? citationHolding, string contentType, long byteSize, string sha256, string? name, string? originalFileName, CancellationToken ct)
    {
        RequireRun();
        CheckMember(contentType, MediaSniffer.ContentTypes, "unsupported_media_type", "The media type");
        CheckText(name, TextLimits.Short);
        CheckText(originalFileName, TextLimits.Short);
        if (byteSize is < 1 or > MediaSniffer.MaxBytes)
        {
            throw new WriteRejectedException("media_too_large", $"An image holds from 1 to {MediaSniffer.MaxBytes} bytes.");
        }

        CheckSha256(sha256);

        Citation citation = await LoadAsync<Citation>(citationId, ct);
        Guid? copyId = null;
        if (citationHolding is { } named)
        {
            CitationHolding copy = await LoadAsync<CitationHolding>(named, ct);
            if (copy.CitationId != citation.Id)
            {
                throw new WriteRejectedException("record_not_found", "The citation has no such repository copy.");
            }

            copyId = copy.Id;
        }

        if (await db.CitationImages.AnyAsync(i => i.CitationId == citation.Id && i.Sha256 == sha256, ct))
        {
            throw CitationImageExists();
        }

        CitationImage image = new()
        {
            CreatedAt = clock.GetUtcNow(),
            CitationId = citation.Id,
            CitationHoldingId = copyId,
            ContentType = contentType,
            ByteSize = byteSize,
            Sha256 = sha256,
            OriginalFileName = originalFileName,
        };
        Rename(image, name);
        db.CitationImages.Add(image);
        await db.SaveChangesAsync(ct);
        return image.Id;
    }

    // Keeps a file on a source, listing the holding it came from when one is given. With no name it is called by its original file name.
    public async Task<Guid> CreateSourceFileAsync(
        Guid sourceId, Guid? holdingId, string contentType, long byteSize, string sha256, string? name, string? originalFileName, CancellationToken ct)
    {
        RequireRun();
        CheckRequiredText(contentType, TextLimits.Short, "A file needs a content type.");
        CheckText(name, TextLimits.Short);
        CheckText(originalFileName, TextLimits.Short);
        if (byteSize < 1)
        {
            throw new WriteRejectedException("invalid_media", "A file holds at least 1 byte.");
        }

        CheckSha256(sha256);

        Source source = await LoadAsync<Source>(sourceId, ct);
        Holding? holding = holdingId is { } named ? await LoadHoldingOfSourceAsync(named, source.Id, ct) : null;
        MediaItem file = new()
        {
            CreatedAt = clock.GetUtcNow(),
            SourceId = source.Id,
            ContentType = contentType,
            ByteSize = byteSize,
            Sha256 = sha256,
            OriginalFileName = originalFileName,
        };
        Rename(file, name);
        Guid mediaId = await AddMediaAsync(file, ct);
        if (holding is not null)
        {
            AddFileHolding(mediaId, holding.Id);
            await db.SaveChangesAsync(ct);
        }

        return mediaId;
    }

    // Adds a holding of the file's source to the file's list; nothing is written when the list already has it.
    public async Task LinkFileHoldingAsync(Guid mediaId, Guid holdingId, CancellationToken ct)
    {
        RequireRun();
        MediaItem media = await LoadAsync<MediaItem>(mediaId, ct);
        Holding holding = await LoadHoldingOfSourceAsync(holdingId, media.SourceId, ct);
        if (await db.SourceFileHoldings.AnyAsync(l => l.MediaId == mediaId && l.HoldingId == holding.Id, ct))
        {
            return;
        }

        AddFileHolding(mediaId, holding.Id);
        await db.SaveChangesAsync(ct);
    }

    // Makes the file's list of holdings exactly the ones given, all of its source: the missing ones are added and the others are taken off.
    public async Task SetFileHoldingsAsync(Guid mediaId, IReadOnlyList<Guid> holdingIds, CancellationToken ct)
    {
        RequireRun();
        MediaItem media = await LoadAsync<MediaItem>(mediaId, ct);
        Guid sourceId = media.SourceId;
        List<Guid> wanted = holdingIds.Distinct().ToList();
        foreach (Guid holdingId in wanted)
        {
            await LoadHoldingOfSourceAsync(holdingId, sourceId, ct);
        }

        List<SourceFileHolding> links = await db.SourceFileHoldings.Where(l => l.MediaId == mediaId).OrderBy(l => l.CreatedAt).ThenBy(l => l.Id).ToListAsync(ct);
        foreach (SourceFileHolding link in links.Where(l => !wanted.Contains(l.HoldingId)))
        {
            await DeleteAsync(RecordTypes.SourceFileHolding, link.Id, ct);
        }

        foreach (Guid holdingId in wanted.Where(w => links.All(l => l.HoldingId != w)))
        {
            AddFileHolding(mediaId, holdingId);
        }

        await db.SaveChangesAsync(ct);
    }

    // Lists a holding on a file; the caller has checked the holding is of the file's source, and saves.
    private void AddFileHolding(Guid mediaId, Guid holdingId) =>
        db.SourceFileHoldings.Add(new SourceFileHolding { CreatedAt = clock.GetUtcNow(), MediaId = mediaId, HoldingId = holdingId });

    private async Task<Holding> LoadHoldingOfSourceAsync(Guid holdingId, Guid sourceId, CancellationToken ct)
    {
        Holding holding = await LoadAsync<Holding>(holdingId, ct);
        return holding.SourceId == sourceId
            ? holding
            : throw new WriteRejectedException("record_not_found", "The source has no such holding.");
    }

    // Renames a source file and sets its notes; no name calls it by its original file name again. Its bytes, original file name
    // and source stay as they are.
    public async Task UpdateMediaAsync(Guid mediaId, string? name, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckText(name, TextLimits.Short);
        CheckText(notes, TextLimits.Notes);

        MediaItem media = await LoadAsync<MediaItem>(mediaId, ct);
        Rename(media, name);
        media.Notes = notes;
        MarkUpdated(media);
        await db.SaveChangesAsync(ct);
    }

    // Changes what a citation image says about itself: its name, or none to call it by its original file name again, and the copy
    // it was taken from, or none. The copy is checked by the caller; the bytes, original file name and citation stay as they are.
    public async Task UpdateCitationImageAsync(Guid imageId, string? name, Guid? citationHoldingId, CancellationToken ct)
    {
        RequireRun();
        CheckText(name, TextLimits.Short);

        CitationImage image = await LoadAsync<CitationImage>(imageId, ct);
        Rename(image, name);
        image.CitationHoldingId = citationHoldingId;
        MarkUpdated(image);
        await db.SaveChangesAsync(ct);
    }

    // Lets go of a copy in the live images that name it: each stays on its citation and names no copy.
    private async Task ClearMediaCopyAsync(Guid copyId, CancellationToken ct)
    {
        List<CitationImage> images = await db.CitationImages.Where(i => i.CitationHoldingId == copyId).ToListAsync(ct);
        foreach (CitationImage image in images)
        {
            image.CitationHoldingId = null;
            MarkUpdated(image);
        }

        if (images.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<Guid> CreateRepositoryAsync(string name, string? notes, string? url, CancellationToken ct)
    {
        RequireRun();
        ValidateRepository(name, notes, url);

        if (await db.Repositories.AnyAsync(r => r.Name == name, ct))
        {
            throw RepositoryExists();
        }

        Repository repository = new() { CreatedAt = clock.GetUtcNow(), Name = name, Notes = notes, Url = url, SearchText = TextNormalizer.Normalize(name) };
        db.Repositories.Add(repository);
        await db.SaveChangesAsync(ct);
        return repository.Id;
    }

    public async Task UpdateRepositoryAsync(Guid repositoryId, string name, string? notes, string? url, CancellationToken ct)
    {
        RequireRun();
        ValidateRepository(name, notes, url);

        Repository repository = await LoadAsync<Repository>(repositoryId, ct);
        if (await db.Repositories.AnyAsync(r => r.Name == name && r.Id != repository.Id, ct))
        {
            throw RepositoryExists();
        }

        repository.Name = name;
        repository.Notes = notes;
        repository.Url = url;
        repository.SearchText = TextNormalizer.Normalize(name);
        MarkUpdated(repository);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> CreateHoldingAsync(Guid source, Guid repository, string? note, string? url, CancellationToken ct)
    {
        RequireRun();
        ValidateHolding(note, url);

        Guid sourceId = await ResolveAsync<Source>(source, ct);
        Guid repositoryId = await ResolveAsync<Repository>(repository, ct);
        if (await db.Holdings.AnyAsync(h => h.SourceId == sourceId && h.RepositoryId == repositoryId, ct))
        {
            throw HoldingExists();
        }

        Holding holding = new() { CreatedAt = clock.GetUtcNow(), SourceId = sourceId, RepositoryId = repositoryId, Note = note, Url = url };
        db.Holdings.Add(holding);
        await db.SaveChangesAsync(ct);
        return holding.Id;
    }

    // The source's holding at a repository, made with no note and no link when the source does not hold it there yet: where a copy
    // of one of the source's citations at that repository belongs.
    public async Task<Guid> HoldingAtAsync(Guid sourceId, Guid repositoryId, CancellationToken ct)
    {
        RequireRun();

        Guid? held = await db.Holdings
            .Where(h => h.SourceId == sourceId && h.RepositoryId == repositoryId)
            .Select(h => (Guid?)h.Id)
            .SingleOrDefaultAsync(ct);
        return held ?? await CreateHoldingAsync(sourceId, repositoryId, null, null, ct);
    }

    public async Task UpdateHoldingAsync(Guid holdingId, string? note, string? url, CancellationToken ct)
    {
        RequireRun();
        ValidateHolding(note, url);

        Holding holding = await LoadAsync<Holding>(holdingId, ct);
        holding.Note = note;
        holding.Url = url;
        MarkUpdated(holding);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> CreateCitationHoldingAsync(Guid citation, Guid holding, string? locator, string? url, CancellationToken ct)
    {
        RequireRun();
        ValidateCitationHolding(locator, url);

        Guid citationId = await ResolveAsync<Citation>(citation, ct);
        Guid holdingId = await ResolveAsync<Holding>(holding, ct);
        Guid citationSourceId = await db.Citations.Where(c => c.Id == citationId).Select(c => c.SourceId).SingleAsync(ct);
        if (!await db.Holdings.AnyAsync(h => h.Id == holdingId && h.SourceId == citationSourceId, ct))
        {
            throw new WriteRejectedException("holding_not_of_source", "The repository does not hold the citation's source.");
        }

        if (await db.CitationHoldings.AnyAsync(c => c.CitationId == citationId && c.HoldingId == holdingId, ct))
        {
            throw CitationHoldingExists();
        }

        CitationHolding copy = new() { CreatedAt = clock.GetUtcNow(), CitationId = citationId, HoldingId = holdingId, Locator = locator, Url = url };
        db.CitationHoldings.Add(copy);
        await db.SaveChangesAsync(ct);
        return copy.Id;
    }

    public async Task UpdateCitationHoldingAsync(Guid citationHoldingId, string? locator, string? url, CancellationToken ct)
    {
        RequireRun();
        ValidateCitationHolding(locator, url);

        CitationHolding copy = await LoadAsync<CitationHolding>(citationHoldingId, ct);
        copy.Locator = locator;
        copy.Url = url;
        MarkUpdated(copy);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> CreateSourceAsync(SourceValues values, CancellationToken ct)
    {
        RequireRun();
        ValidateSource(values.Title, values.Notes);
        CheckDate(values.Date);

        Source source = new() { CreatedAt = clock.GetUtcNow(), Title = values.Title };
        SetSource(source, values);
        db.Sources.Add(source);
        await db.SaveChangesAsync(ct);
        return source.Id;
    }

    public async Task UpdateSourceAsync(Guid sourceId, SourceValues values, CancellationToken ct)
    {
        RequireRun();
        ValidateSource(values.Title, values.Notes);
        CheckDate(values.Date);

        Source source = await LoadAsync<Source>(sourceId, ct);
        SetSource(source, values);
        MarkUpdated(source);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Guid> CreateCitationAsync(Guid source, CitationValues values, CancellationToken ct)
    {
        RequireRun();
        ValidateCitation(values);
        CheckDate(values.Date);

        Guid sourceId = await ResolveAsync<Source>(source, ct);
        Citation citation = new() { CreatedAt = clock.GetUtcNow(), SourceId = sourceId };
        SetCitation(citation, values);
        db.Citations.Add(citation);
        await db.SaveChangesAsync(ct);
        return citation.Id;
    }

    public async Task UpdateCitationAsync(Guid citationId, CitationValues values, CancellationToken ct)
    {
        RequireRun();
        ValidateCitation(values);
        CheckDate(values.Date);

        Citation citation = await LoadAsync<Citation>(citationId, ct);
        if (values.Transcription is null && await db.CitationTranslations.AnyAsync(t => t.CitationId == citationId, ct))
        {
            throw new WriteRejectedException(
                "translation_needs_transcription", "Remove the citation's translations before emptying its transcription.");
        }

        if (!string.Equals(citation.Transcription, values.Transcription, StringComparison.Ordinal))
        {
            citation.TranscriptionRevision++;
        }

        SetCitation(citation, values);
        MarkUpdated(citation);
        await db.SaveChangesAsync(ct);
    }

    // Puts a citation under another source, with its live copies: each copy moves to the new source's holding at the same
    // repository, which is made with no note and no link when the source lacks one, so a copy is always at a holding of
    // its citation's source. The source the citation leaves and its holdings are not touched.
    public async Task MoveCitationAsync(Guid citationId, Guid source, CancellationToken ct)
    {
        RequireRun();

        Citation citation = await LoadAsync<Citation>(citationId, ct);
        Guid sourceId = await ResolveAsync<Source>(source, ct);
        if (citation.SourceId == sourceId)
        {
            return;
        }

        List<CitationHolding> copies = await db.CitationHoldings.Where(c => c.CitationId == citationId).ToListAsync(ct);
        foreach (CitationHolding copy in copies)
        {
            Guid repositoryId = await db.Holdings.Where(h => h.Id == copy.HoldingId).Select(h => h.RepositoryId).SingleAsync(ct);
            copy.HoldingId = await HoldingAtAsync(sourceId, repositoryId, ct);
            MarkUpdated(copy);
        }

        citation.SourceId = sourceId;
        MarkUpdated(citation);
        await db.SaveChangesAsync(ct);
    }

    // A translation's language in lower case, refusing one that is not accepted.
    internal static string CanonicalLanguage(string? language) =>
        Languages.TryCanonical(language, out string canonical)
            ? canonical
            : throw new WriteRejectedException("invalid_language", "A translation's language is " + Vocabulary.TranslationLanguageMeaning + ".");

    // Saves each translation a citation is given, in the order given.
    internal async Task SetCitationTranslationsAsync(Guid citationId, IEnumerable<(string Language, string Text)> translations, CancellationToken ct)
    {
        foreach ((string language, string text) in translations)
        {
            await SetCitationTranslationAsync(citationId, language, text, ct);
        }
    }

    // Saves a translation of a citation's transcription in one language, as matching the transcription as it now stands.
    // A language the citation already has gets the text in place of the old one.
    public async Task<Guid> SetCitationTranslationAsync(Guid citationId, string language, string text, CancellationToken ct)
    {
        RequireRun();
        string canonical = CanonicalLanguage(language);
        CheckRequiredText(text, TextLimits.Notes, "A translation needs text.");

        Citation citation = await LoadAsync<Citation>(citationId, ct);
        if (citation.Transcription is null)
        {
            throw new WriteRejectedException("translation_needs_transcription", "A translation needs the citation to have a transcription.");
        }

        CitationTranslation? translation = await db.CitationTranslations.SingleOrDefaultAsync(
            t => t.CitationId == citationId && t.Language == canonical, ct);
        if (translation is null)
        {
            translation = new() { CreatedAt = clock.GetUtcNow(), CitationId = citationId, Language = canonical, Text = text };
            db.CitationTranslations.Add(translation);
        }
        else if (string.Equals(translation.Text, text, StringComparison.Ordinal) && translation.TranscriptionRevision == citation.TranscriptionRevision)
        {
            return translation.Id;
        }
        else
        {
            translation.Text = text;
            MarkUpdated(translation);
        }

        translation.SearchText = TextNormalizer.Normalize(text);
        translation.TranscriptionRevision = citation.TranscriptionRevision;
        await db.SaveChangesAsync(ct);
        return translation.Id;
    }

    public async Task<Guid> CreateCitationNameAsync(Guid citation, int position, string? nameAsWritten, string? notes, string? role, Guid? person, CancellationToken ct)
    {
        RequireRun();
        CheckText(nameAsWritten, TextLimits.Short);
        CheckText(notes, TextLimits.Notes);
        CheckOptionalMember(role, Vocabulary.CitationNameRoles, "invalid_value", "The citation name role");
        CheckNotNegative(position, "The position");

        Guid citationId = await ResolveAsync<Citation>(citation, ct);
        Guid? personId = person is { } named ? await ResolveAsync<Person>(named, ct) : null;
        CitationName citationName = new()
        {
            CreatedAt = clock.GetUtcNow(),
            CitationId = citationId,
            Position = position,
            Role = role,
            PersonId = personId,
        };
        SetCitationNameTexts(citationName, nameAsWritten, notes);
        db.CitationNames.Add(citationName);
        await db.SaveChangesAsync(ct);
        return citationName.Id;
    }

    public async Task UpdateCitationNameAsync(Guid citationNameId, string? nameAsWritten, string? notes, string? role, CancellationToken ct)
    {
        RequireRun();
        CheckText(nameAsWritten, TextLimits.Short);
        CheckText(notes, TextLimits.Notes);
        CheckOptionalMember(role, Vocabulary.CitationNameRoles, "invalid_value", "The citation name role");

        CitationName citationName = await LoadAsync<CitationName>(citationNameId, ct);
        SetCitationNameTexts(citationName, nameAsWritten, notes);
        citationName.Role = role;
        MarkUpdated(citationName);
        await db.SaveChangesAsync(ct);
    }

    public async Task LinkCitationNameAsync(Guid citationNameId, Guid person, CancellationToken ct)
    {
        RequireRun();

        CitationName citationName = await LoadAsync<CitationName>(citationNameId, ct);
        Guid personId = await ResolveAsync<Person>(person, ct);
        if (citationName.PersonId is not null)
        {
            throw CitationNameAlreadyLinked();
        }

        citationName.PersonId = personId;
        MarkUpdated(citationName);
        await db.SaveChangesAsync(ct);
    }

    // Gives a linked name to another person; a name linked to nobody is linked, not moved.
    public async Task MoveCitationNameAsync(Guid citationNameId, Guid person, CancellationToken ct)
    {
        RequireRun();

        CitationName citationName = await LoadAsync<CitationName>(citationNameId, ct);
        if (citationName.PersonId is null)
        {
            throw CitationNameNotLinked();
        }

        citationName.PersonId = await ResolveAsync<Person>(person, ct);
        MarkUpdated(citationName);
        await db.SaveChangesAsync(ct);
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

    private static void ValidateCitation(CitationValues values)
    {
        CheckText(values.Notes, TextLimits.Notes);
        CheckText(values.Locator, TextLimits.Short);
        CheckText(values.Transcription, TextLimits.Notes);
        if (values.Transcription is not null && string.IsNullOrWhiteSpace(values.Transcription))
        {
            throw new WriteRejectedException("invalid_text", "A transcription needs text; leave it out to have none.");
        }
    }

    // Gives a file or image its name, its original file name when none is given, and the search text that finds it by either.
    private static void Rename(MediaItem file, string? name) =>
        (file.Name, file.SearchText) = NameAndSearchText(name, file.OriginalFileName);

    private static void Rename(CitationImage image, string? name) =>
        (image.Name, image.SearchText) = NameAndSearchText(name, image.OriginalFileName);

    private static (string? Name, string SearchText) NameAndSearchText(string? name, string? originalFileName)
    {
        string? shown = name ?? originalFileName;
        return (shown, TextNormalizer.FileSearchText(shown, originalFileName));
    }

    // Adds a file to its source, unless the source already holds a live file with the same bytes.
    private async Task<Guid> AddMediaAsync(MediaItem media, CancellationToken ct)
    {
        if (await db.Media.AnyAsync(m => m.SourceId == media.SourceId && m.Sha256 == media.Sha256, ct))
        {
            throw SourceFileExists();
        }

        db.Media.Add(media);
        await db.SaveChangesAsync(ct);
        return media.Id;
    }

    private static void SetCitationNameTexts(CitationName citationName, string? nameAsWritten, string? notes)
    {
        citationName.NameAsWritten = nameAsWritten;
        citationName.SearchText = TextNormalizer.Normalize(nameAsWritten ?? "");
        citationName.Notes = notes;
        citationName.NotesSearchText = TextNormalizer.Normalize(notes ?? "");
    }

    private static void SetSource(Source source, SourceValues values)
    {
        source.Title = values.Title;
        source.Notes = values.Notes;
        source.IsPrivate = values.IsPrivate;
        SetDate(source, values.Date);
        source.SearchText = TextNormalizer.Normalize(values.Title);
    }

    private static void SetCitation(Citation citation, CitationValues values)
    {
        citation.Locator = values.Locator;
        citation.Notes = values.Notes;
        citation.IsPrivate = values.IsPrivate;
        citation.Transcription = values.Transcription;
        citation.TranscriptionSearchText = TextNormalizer.Normalize(values.Transcription ?? "");
        SetDate(citation, values.Date);
    }

    private static WriteRejectedException CitationNameNotLinked() =>
        new("not_linked", "The citation name is not linked to a person.");

    private static WriteRejectedException CitationNameAlreadyLinked() =>
        new("already_linked", "The citation name is already linked to a person.");

    private static WriteRejectedException CitationHoldingExists() =>
        new("citation_holding_exists", "The citation already lists this repository.");

    private static WriteRejectedException RepositoryExists() =>
        new("repository_exists", "The tree already has a repository with this name.");

    private static WriteRejectedException HoldingExists() =>
        new("holding_exists", "The source already lists this repository.");

    private static WriteRejectedException SourceFileExists() =>
        new("media_exists", "The source already holds this file.");

    private static WriteRejectedException CitationImageExists() =>
        new("media_exists", "The citation already holds this image.");
}
