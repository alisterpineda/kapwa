using System.Security.Cryptography;

using Kapwa.Core.Media;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PersonPhotoService(KapwaDbContext db, TreeWriter writer, TreeWrites writes, IMediaStorage storage, MediaLimits limits, IReadProjection projection, ReadAudience audience)
{
    public const int MaxPhotoPixels = 1024;
    public const int DefaultChoices = 60;
    public const int MaxChoices = 100;

    private sealed record Candidate(Guid Id, bool IsImage, string Sha256, DateTimeOffset CreatedAt, Guid SourceId, Guid? CitationId);

    // Saves the photo and what it was taken from in one write run; null when the person does not exist.
    // Every check comes before the photo is stored or anything is written.
    public async Task<PhotoSaved?> SaveAsync(Actor actor, Guid personId, PhotoUpload upload, CancellationToken ct)
    {
        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            await writes.RefuseMergedPersonAsync(personId, ct);
            return null;
        }

        if (upload.Photo.Length > MediaLimits.PersonPhotoBytes)
        {
            throw new WriteRejectedException("media_too_large", $"A photo is at most {MediaLimits.PersonPhotoBytes} bytes.");
        }

        (int Width, int Height)? size = MediaSniffer.Detect(upload.Photo) == "image/jpeg" ? MediaSniffer.JpegSize(upload.Photo) : null;
        if (size is not { } pixels || pixels.Width != pixels.Height || pixels.Width > MaxPhotoPixels)
        {
            throw new WriteRejectedException("invalid_media", $"The photo must be a square JPEG of at most {MaxPhotoPixels} pixels a side.");
        }

        int named = (upload.FromMediaId is null ? 0 : 1) + (upload.FromCitationImageId is null ? 0 : 1) + (upload.Original is null ? 0 : 1);
        if (named != 1)
        {
            throw new WriteRejectedException("invalid_value", "Name exactly one of fromMediaId, fromCitationImageId or an original.");
        }

        if (!InUnit(upload.FrameLeft, upload.FrameWidth) || !InUnit(upload.FrameTop, upload.FrameHeight))
        {
            throw new WriteRejectedException("invalid_value", "The frame must lie within the original, each value from 0 to 1.");
        }

        string key = Convert.ToHexStringLower(SHA256.HashData(upload.Photo));
        PhotoFrameView frame = new(upload.FrameLeft, upload.FrameTop, upload.FrameWidth, upload.FrameHeight);

        if (upload.Original is not null)
        {
            return await SaveWithOriginalAsync(actor, personId, upload, key, frame, ct);
        }

        Guid? sourceId = null;
        if (upload.FromMediaId is { } mediaId)
        {
            sourceId = await db.Media.AsNoTracking().Where(m => m.Id == mediaId).Select(m => (Guid?)m.SourceId).FirstOrDefaultAsync(ct)
                ?? throw new WriteRejectedException("record_not_found", "The file does not exist.");

            // Only a file the picker offers can be framed again.
            if (!await FramableFiles().AnyAsync(m => m.Id == mediaId, ct))
            {
                throw new WriteRejectedException("invalid_media", $"A photo is taken from a JPEG, PNG or WebP image of at most {MediaLimits.PhotoOriginalBytes} bytes.");
            }
        }
        else if (!await db.CitationImages.AnyAsync(i => i.Id == upload.FromCitationImageId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The citation image does not exist.");
        }

        await storage.SaveAsync(key, upload.Photo, ct);
        await writer.RunAsync(actor, ct => writes.SetPersonPhotoAsync(personId, key, upload.FromMediaId, upload.FromCitationImageId, frame, ct), ct);
        return new PhotoSaved(key, sourceId);
    }

    // The original becomes a file on the named source, or on a new one made from the title, in the same write run as the photo.
    // The choice of source and the original's size and type are checked before any row is written.
    private async Task<PhotoSaved> SaveWithOriginalAsync(Actor actor, Guid personId, PhotoUpload upload, string key, PhotoFrameView frame, CancellationToken ct)
    {
        string? title = string.IsNullOrWhiteSpace(upload.SourceTitle) ? null : upload.SourceTitle.Trim();
        if ((upload.SourceId is null) == (title is null))
        {
            throw new WriteRejectedException("invalid_value", "Name exactly one of sourceId or sourceTitle for the original.");
        }

        if (upload.SourceId is { } existing && !await db.Sources.AnyAsync(s => s.Id == existing, ct))
        {
            throw new WriteRejectedException("record_not_found", "The source does not exist.");
        }

        string? fileName = MediaService.CleanFileName(upload.OriginalFileName);
        long maxBytes = Math.Min(MediaLimits.PhotoOriginalBytes, limits.MaxHoldingFileBytes);

        // The type is read from the original's first bytes before it is stored, so a refused original leaves nothing behind.
        byte[] head = new byte[16];
        int headLength = await upload.Original!.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
        string contentType = MediaSniffer.Detect(head.AsSpan(0, headLength))
            ?? throw new WriteRejectedException("invalid_media", "The original must be a JPEG, PNG or WebP image.");
        StoredFile stored = await storage.SaveStreamAsync(new PrefixedStream(head.AsMemory(0, headLength), upload.Original), maxBytes, ct)
            ?? throw new WriteRejectedException("media_too_large", $"An original is at most {maxBytes} bytes.");
        await storage.SaveAsync(key, upload.Photo, ct);

        (_, (Guid SourceId, Guid MediaId) filed) = await writer.RunAsync(
            actor,
            async ct =>
            {
                Guid sourceId = upload.SourceId ?? await writes.CreateSourceAsync(new(title!), ct);
                Guid mediaId = (await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.SourceId == sourceId && m.Sha256 == stored.Sha256, ct))?.Id
                    ?? await writes.CreateSourceFileAsync(sourceId, null, contentType, stored.ByteSize, stored.Sha256, null, fileName, ct);
                await writes.SetPersonPhotoAsync(personId, key, mediaId, null, frame, ct);
                return (sourceId, mediaId);
            },
            ct);
        return new PhotoSaved(key, filed.SourceId);
    }

    // The source files a photo can be taken from: the picker offers these, and a save names one of them.
    private IQueryable<MediaItem> FramableFiles() =>
        db.Media.AsNoTracking().Where(m => MediaSniffer.ContentTypes.Contains(m.ContentType) && m.ByteSize <= MediaLimits.PhotoOriginalBytes);

    // The files and citation images a photo can be taken from, best first, each set of bytes once; null when the person does not exist.
    // The search and the hash filter first, then the order, then the first row of each set of bytes, then the page.
    public async Task<PhotoChoicesResult?> ChoicesAsync(Actor actor, Guid personId, string? q, string? sha256, int? limit, CancellationToken ct)
    {
        int take = limit ?? DefaultChoices;
        if (take is < 1 or > MaxChoices)
        {
            throw new WriteRejectedException("invalid_value", $"The limit must be from 1 to {MaxChoices}.");
        }

        if (sha256 is not null && (sha256.Length != 64 || !sha256.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'))))
        {
            throw new WriteRejectedException("invalid_value", "The sha256 must be 64 lowercase hex characters.");
        }

        string? normalized = string.IsNullOrEmpty(q) ? null : ListRules.NormalizeQuery(q);
        var person = await db.Persons.AsNoTracking()
            .Where(p => p.Id == personId)
            .Select(p => new { p.PhotoFromMediaId, p.PhotoFromCitationImageId })
            .FirstOrDefaultAsync(ct);
        if (person is null)
        {
            return null;
        }

        IQueryable<Guid> namingCitations = db.CitationNames.Where(n => n.PersonId == personId).Select(n => n.CitationId);
        IQueryable<Guid> namedSources = db.Citations.Where(c => namingCitations.Contains(c.Id)).Select(c => c.SourceId);

        IQueryable<MediaItem> files = FramableFiles();
        IQueryable<CitationImage> images = db.CitationImages.AsNoTracking()
            .Where(i => MediaSniffer.ContentTypes.Contains(i.ContentType) && i.ByteSize <= MediaLimits.PhotoOriginalBytes);
        if (sha256 is not null)
        {
            files = files.Where(m => m.Sha256 == sha256);
            images = images.Where(i => i.Sha256 == sha256);
        }

        // Joining to the source and the citation keeps out what sits on a removed one.
        var fileQuery = files.Join(db.Sources, m => m.SourceId, s => s.Id, (m, s) => new { m, s });
        var imageQuery = images
            .Join(db.Citations, i => i.CitationId, c => c.Id, (i, c) => new { i, c })
            .Join(db.Sources, x => x.c.SourceId, s => s.Id, (x, s) => new { x.i, x.c, s });
        if (normalized is not null)
        {
            fileQuery = fileQuery.Where(x => x.m.SearchText.Contains(normalized) || x.s.SearchText.Contains(normalized));
            imageQuery = imageQuery.Where(x => x.i.SearchText.Contains(normalized) || x.s.SearchText.Contains(normalized));
        }

        List<(Candidate Row, int Rank)> candidates = [];
        foreach (var x in await fileQuery
            .Select(x => new { x.m.Id, x.m.Sha256, x.m.CreatedAt, x.m.SourceId, Named = namedSources.Contains(x.m.SourceId) })
            .ToListAsync(ct))
        {
            int rank = x.Id == person.PhotoFromMediaId ? 0 : x.Named ? 2 : 3;
            candidates.Add((new Candidate(x.Id, false, x.Sha256, x.CreatedAt, x.SourceId, null), rank));
        }

        foreach (var x in await imageQuery
            .Select(x => new { x.i.Id, x.i.Sha256, x.i.CreatedAt, SourceId = x.s.Id, x.i.CitationId, Named = namingCitations.Contains(x.i.CitationId) })
            .ToListAsync(ct))
        {
            int rank = x.Id == person.PhotoFromCitationImageId ? 0 : x.Named ? 1 : 3;
            candidates.Add((new Candidate(x.Id, true, x.Sha256, x.CreatedAt, x.SourceId, x.CitationId), rank));
        }

        List<Candidate> page = candidates
            .OrderBy(c => c.Rank)
            .ThenByDescending(c => c.Row.CreatedAt)
            .ThenBy(c => c.Row.Id)
            .Select(c => c.Row)
            .DistinctBy(c => c.Sha256)
            .Take(take + 1)
            .ToList();
        bool truncated = page.Count > take;
        page = page.Take(take).ToList();

        Guid[] fileIds = page.Where(c => !c.IsImage).Select(c => c.Id).ToArray();
        Guid[] imageIds = page.Where(c => c.IsImage).Select(c => c.Id).ToArray();
        Guid[] sourceIds = page.Select(c => c.SourceId).Distinct().ToArray();
        Guid[] citationIds = page.Where(c => c.CitationId != null).Select(c => c.CitationId!.Value).Distinct().ToArray();
        Dictionary<Guid, MediaItem> fileRows = await db.Media.AsNoTracking().Where(m => fileIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, ct);
        Dictionary<Guid, CitationImage> imageRows = await db.CitationImages.AsNoTracking().Where(i => imageIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        Dictionary<Guid, string> titles = await db.Sources.AsNoTracking().Where(s => sourceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Title, ct);
        Dictionary<Guid, string?> locators = await db.Citations.AsNoTracking().Where(c => citationIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Locator, ct);

        List<PhotoChoice> choices = page
            .Select(c => c.IsImage
                ? new PhotoChoice(
                    "citation_image", c.Id, c.SourceId, c.CitationId, imageRows[c.Id].ContentType, imageRows[c.Id].ByteSize, c.Sha256,
                    new UntrustedPhotoChoiceText(imageRows[c.Id].Name, titles[c.SourceId], locators.GetValueOrDefault(c.CitationId!.Value)))
                : new PhotoChoice(
                    "file", c.Id, c.SourceId, null, fileRows[c.Id].ContentType, fileRows[c.Id].ByteSize, c.Sha256,
                    new UntrustedPhotoChoiceText(fileRows[c.Id].Name, titles[c.SourceId], null)))
            .ToList();
        return projection.Project(await audience.ForAsync(actor, ct), new PhotoChoicesResult(choices, truncated));
    }

    // Clears the photo, writing nothing when there is none; false when the person does not exist.
    public async Task<bool> ClearAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        bool? hasPhoto = await db.Persons.AsNoTracking().Where(p => p.Id == personId).Select(p => (bool?)(p.PhotoKey != null)).FirstOrDefaultAsync(ct);
        if (hasPhoto is null)
        {
            await writes.RefuseMergedPersonAsync(personId, ct);
            return false;
        }

        if (hasPhoto == true)
        {
            await writer.RunAsync(actor, ct => writes.SetPersonPhotoAsync(personId, null, null, null, null, ct), ct);
        }

        return true;
    }

    private static bool InUnit(double start, double length) => start is >= 0 and <= 1 && length is >= 0 and <= 1 && start + length <= 1;
}
