using System.Security.Cryptography;

using Kapwa.Core.Media;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class MediaService(KapwaDbContext db, TreeWriter writer, TreeWrites writes, IMediaStorage storage, IReadProjection projection, ReadAudience audience, MediaLimits limits, ThumbnailService thumbnails)
{
    public async Task<MediaResult> AttachAsync(
        Actor actor, Guid citationId, string data, string? name, string? fileName, string? repositoryName, CancellationToken ct)
    {
        if (data is null)
        {
            throw new WriteRejectedException("invalid_media", "The image data must be base64 text.");
        }

        CleanName(name);

        return await AttachBytesAsync(actor, citationId, Decode(data), name, fileName, repositoryName, null, ct);
    }

    public async Task<MediaResult> AttachBytesAsync(
        Actor actor, Guid citationId, byte[] bytes, string? name, string? fileName, string? repositoryName, Guid? citationHoldingId, CancellationToken ct)
    {
        (string? givenName, string? originalFileName) = CleanDetails(name, fileName);

        if (bytes.Length == 0)
        {
            throw new WriteRejectedException("invalid_media", "The image must not be empty.");
        }

        if (bytes.Length > MediaSniffer.MaxBytes)
        {
            throw new WriteRejectedException("media_too_large", $"An image is at most {MediaSniffer.MaxBytes} bytes.");
        }

        string contentType = MediaSniffer.Detect(bytes)
            ?? throw new WriteRejectedException("unsupported_media_type", "The data must be a JPEG, PNG or WebP image.");

        Guid? copyId = await FindCitationCopyAsync(citationId, repositoryName, citationHoldingId, ct);
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        CitationImage? existing = await db.CitationImages.AsNoTracking().FirstOrDefaultAsync(i => i.CitationId == citationId && i.Sha256 == sha256, ct);
        if (existing is not null)
        {
            return new MediaResult(null, existing.Id, citationId, existing.ContentType, existing.ByteSize, existing.Sha256, false);
        }

        await storage.SaveAsync(sha256, bytes, ct);

        (Guid? batchId, Guid mediaId) = await writer.RunAsync(
            actor,
            ct => writes.CreateCitationImageAsync(citationId, copyId, contentType, bytes.Length, sha256, givenName, originalFileName, ct),
            ct);
        return new MediaResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), mediaId, citationId, contentType, bytes.Length, sha256, true);
    }

    // Refuses now what an image sent later with these details would be refused for whatever its bytes are: details that are too
    // long, an unknown citation, or a repository the citation has no copy at.
    public async Task CheckAttachAsync(Guid citationId, string? name, string? fileName, string? repositoryName, CancellationToken ct)
    {
        CleanDetails(name, fileName);
        await FindCitationCopyAsync(citationId, repositoryName, null, ct);
    }

    // A file's name and original file name as they are kept, each refused when it is too long.
    private static (string? Name, string? OriginalFileName) CleanDetails(string? name, string? fileName)
    {
        string? originalFileName = CleanFileName(fileName);
        return (CleanName(name), originalFileName);
    }

    // The copy an image on this citation names, refusing a citation that does not exist.
    private async Task<Guid?> FindCitationCopyAsync(Guid citationId, string? repositoryName, Guid? citationHoldingId, CancellationToken ct)
    {
        if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The citation does not exist.");
        }

        return await FindCopyAsync(citationId, repositoryName, citationHoldingId, ct);
    }

    // A file name is kept as given, trimmed; a blank one is none.
    internal static string? CleanFileName(string? fileName)
    {
        string? name = string.IsNullOrWhiteSpace(fileName) ? null : fileName.Trim();
        TreeWrites.CheckText(name, TextLimits.Short);
        return name;
    }

    // A name or notes are kept trimmed; blank ones are none. A file with no name is called by its original file name.
    internal static string? CleanName(string? name)
    {
        string? kept = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        TreeWrites.CheckText(kept, TextLimits.Short);
        return kept;
    }

    private static string? CleanNotes(string? notes) =>
        string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

    // Streams a file of any type onto a source, listing the holding it came from when one is given. Nothing is kept when it is
    // empty or over the operator's cap. Bytes the source already holds write no new file; a holding they do not yet list is added.
    public async Task<SourceFileResult> AttachToSourceAsync(
        Actor actor, Guid sourceId, Guid? holdingId, Stream content, string? name, string? fileName, CancellationToken ct)
    {
        (string? givenName, string? originalFileName) = CleanDetails(name, fileName);
        await RequireSourceAsync(sourceId, ct);

        if (holdingId is { } named && !await db.Holdings.AnyAsync(h => h.Id == named && h.SourceId == sourceId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The source has no such holding.");
        }

        StoredFile stored = await storage.SaveStreamAsync(content, limits.MaxHoldingFileBytes, ct)
            ?? throw new WriteRejectedException("media_too_large", $"A file is at most {limits.MaxHoldingFileBytes} bytes.");
        if (stored.ByteSize == 0)
        {
            throw new WriteRejectedException("invalid_media", "The file must not be empty.");
        }

        MediaItem? existing = await FindFileAsync(sourceId, stored.Sha256, ct);
        if (existing is not null)
        {
            return await ListHoldingAsync(actor, existing, holdingId, ct);
        }

        string contentType = MediaSniffer.DetectAny(stored.Head);
        try
        {
            (Guid? batchId, Guid mediaId) = await writer.RunAsync(
                actor,
                ct => writes.CreateSourceFileAsync(sourceId, holdingId, contentType, stored.ByteSize, stored.Sha256, givenName, originalFileName, ct),
                ct);
            return new SourceFileResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), mediaId, sourceId, contentType, stored.ByteSize, stored.Sha256, true);
        }
        catch (WriteRejectedException rejected) when (rejected.Code == "media_exists")
        {
            // Another upload of the same bytes to this source was stored first: answer with its row, as for a repeated upload.
            MediaItem first = await FindFileAsync(sourceId, stored.Sha256, ct) ?? throw new InvalidOperationException("The file that was stored first is gone.");
            return await ListHoldingAsync(actor, first, holdingId, ct);
        }
    }

    // Refuses now what a file sent later with these details would be refused for whatever its bytes are: details that are too
    // long, an unknown source, or a repository the source has no holding at. Answers with the source's holding at the repository
    // of exactly the name given, trimmed, and with null when none is named, even when the source has only one holding.
    public async Task<Guid?> CheckAttachToSourceAsync(Guid sourceId, string? name, string? fileName, string? repositoryName, CancellationToken ct)
    {
        CleanDetails(name, fileName);
        await RequireSourceAsync(sourceId, ct);
        if (repositoryName is null)
        {
            return null;
        }

        IReadOnlyList<HoldingView> holdings = await ReadQueries.HoldingsOfAsync(db, sourceId, ct);
        return AtRepository(holdings, h => h.Untrusted.RepositoryName, repositoryName, "The source has no holding").Id;
    }

    private async Task RequireSourceAsync(Guid sourceId, CancellationToken ct)
    {
        if (!await db.Sources.AnyAsync(s => s.Id == sourceId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The source does not exist.");
        }
    }

    private Task<MediaItem?> FindFileAsync(Guid sourceId, string sha256, CancellationToken ct) =>
        db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.SourceId == sourceId && m.Sha256 == sha256, ct);

    // Answers for a file the source already holds, adding the holding to its list when it is given and not yet listed.
    private async Task<SourceFileResult> ListHoldingAsync(Actor actor, MediaItem file, Guid? holdingId, CancellationToken ct)
    {
        Guid? batchId = null;
        if (holdingId is { } named && !await db.SourceFileHoldings.AnyAsync(l => l.MediaId == file.Id && l.HoldingId == named, ct))
        {
            batchId = await writer.RunAsync(actor, ct => writes.LinkFileHoldingAsync(file.Id, named, ct), ct);
        }

        return new SourceFileResult(batchId, file.Id, file.SourceId, file.ContentType, file.ByteSize, file.Sha256, false);
    }

    // The details of any stored file, with its bytes only for an image small enough to send inline.
    public async Task<MediaFile> GetAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        (MediaView view, Stream content) = await OpenAsync(actor, mediaId, ct);
        await using (content)
        {
            if (!MediaSniffer.IsImage(view.ContentType) || view.ByteSize > MediaSniffer.MaxBytes)
            {
                return new MediaFile(view, null);
            }

            using MemoryStream bytes = new((int)view.ByteSize);
            await content.CopyToAsync(bytes, ct);
            return new MediaFile(view, bytes.ToArray());
        }
    }

    // The file as a stream from disk, for serving without reading it whole into memory. The ID names a source file or a citation image.
    public async Task<(MediaView View, Stream Content)> OpenAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        (string sha256, MediaView view) = await ViewAsync(actor, mediaId, ct);
        Stream content = storage.OpenRead(sha256)
            ?? throw new WriteRejectedException("media_missing", "The file for this media is no longer stored.");
        return (view, content);
    }

    // The small thumbnail of a stored image, for serving. The ID names a source file or a citation image; a type with no thumbnail is refused.
    public async Task<Stream> OpenSmallThumbnailAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        (string sha256, MediaView view) = await ViewAsync(actor, mediaId, ct);
        return await thumbnails.OpenSmallAsync(sha256, view.ContentType, ct)
            ?? throw new WriteRejectedException("no_thumbnail", "This file has no thumbnail.");
    }

    // The stored hash of a source file or citation image, and its view as the actor may see it; an ID that is unknown to them is refused.
    private async Task<(string Sha256, MediaView View)> ViewAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        (MediaItem? file, CitationImage? image) = await FindAsync(mediaId, ct);
        // A file or image is read only when what it sits on is: a private source or citation hides it.
        bool readable = file is not null
            ? await db.Sources.AnyAsync(s => s.Id == file.SourceId, ct)
            : image is not null && await ReadQueries.ShownCitations(db).AnyAsync(c => c.Id == image.CitationId, ct);
        if (!readable)
        {
            throw new WriteRejectedException("media_not_found", "No such media.");
        }

        string sha256 = file?.Sha256 ?? image!.Sha256;
        MediaView view = file is not null
            ? ReadQueries.MediaViewOf(file, (await ReadQueries.HoldingIdsOfAsync(db, [file.Id], ct))[file.Id].ToList())
            : ReadQueries.MediaViewOf(image!);
        MediaView projected = projection.Project(rules, view)
            ?? throw new WriteRejectedException("media_not_found", "No such media.");
        return (sha256, projected);
    }

    // Renames a stored image or file; a blank name calls it by its original file name again. A source file also takes its notes and
    // the holdings it came from, and a citation image the copy it was taken from; what is not given is cleared.
    public async Task UpdateAsync(
        Actor actor, Guid mediaId, string? name, string? notes, Guid? citationHoldingId, IReadOnlyList<Guid> holdingIds, CancellationToken ct)
    {
        string? kept = CleanName(name);
        string? keptNotes = CleanNotes(notes);
        await writer.RunAsync(
            actor,
            async ct =>
            {
                (MediaItem? file, CitationImage? found) = await FindAsync(mediaId, ct);
                if (file is not null)
                {
                    if (citationHoldingId is not null)
                    {
                        throw new WriteRejectedException("invalid_value", "A file on a source cannot name a repository copy.");
                    }

                    await writes.UpdateMediaAsync(mediaId, kept, keptNotes, ct);
                    await writes.SetFileHoldingsAsync(mediaId, holdingIds, ct);
                    return;
                }

                CitationImage image = found
                    ?? throw new WriteRejectedException("record_not_found", "The media does not exist.");
                if (holdingIds.Count > 0)
                {
                    throw new WriteRejectedException("invalid_value", "An image on a citation cannot list holdings.");
                }

                if (keptNotes is not null)
                {
                    throw new WriteRejectedException("invalid_value", "An image on a citation takes no notes: they go in the citation's notes.");
                }

                if (citationHoldingId is { } copyId
                    && !await db.CitationHoldings.AnyAsync(c => c.Id == copyId && c.CitationId == image.CitationId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The citation has no such repository copy.");
                }

                await writes.UpdateCitationImageAsync(mediaId, kept, citationHoldingId, ct);
            },
            ct);
    }

    public async Task RemoveAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                (MediaItem? file, CitationImage? image) = await FindAsync(mediaId, ct);
                string recordType = file is not null ? RecordTypes.Media
                    : image is not null ? RecordTypes.CitationImage
                    : throw new WriteRejectedException("record_not_found", "The media does not exist.");
                await writes.DeleteAsync(recordType, mediaId, ct);
            },
            ct);
    }

    // The live source file or citation image a media ID names, looking among the files first; both are null when neither holds it.
    private async Task<(MediaItem? File, CitationImage? Image)> FindAsync(Guid mediaId, CancellationToken ct)
    {
        MediaItem? file = await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mediaId, ct);
        CitationImage? image = file is null ? await db.CitationImages.AsNoTracking().FirstOrDefaultAsync(i => i.Id == mediaId, ct) : null;
        return (file, image);
    }

    // The copy an image was taken from: the one named by its ID or its repository's name, else the citation's only copy, else none.
    private async Task<Guid?> FindCopyAsync(Guid citationId, string? repositoryName, Guid? citationHoldingId, CancellationToken ct)
    {
        List<CitationHoldingView> copies = (await ReadQueries.CopiesAsync(db, [citationId], ct))[citationId].ToList();

        if (citationHoldingId is { } named)
        {
            return copies.Any(c => c.Id == named)
                ? named
                : throw new WriteRejectedException("record_not_found", "The citation has no such repository copy.");
        }

        if (repositoryName is not null)
        {
            return CopyAt(copies, repositoryName);
        }

        return copies.Count == 1 ? copies[0].Id : null;
    }

    // The citation's copy at the repository of exactly that name, trimmed; a name none of its copies carries is refused.
    internal static Guid CopyAt(IReadOnlyList<CitationHoldingView> copies, string repositoryName) =>
        AtRepository(copies, c => c.Untrusted.RepositoryName, repositoryName, "The citation has no copy").Id;

    // The one of these at the repository of exactly the name given, trimmed; a name none of them carries is refused.
    private static T AtRepository<T>(IReadOnlyList<T> held, Func<T, string> nameOf, string repositoryName, string refusal)
        where T : class
    {
        string wanted = repositoryName.Trim();
        return held.FirstOrDefault(h => string.Equals(nameOf(h), wanted, StringComparison.Ordinal))
            ?? throw new WriteRejectedException("record_not_found", $"{refusal} at the repository {wanted}.");
    }

    private static byte[] Decode(string data)
    {
        // Base64 decodes to at most three bytes for every four characters.
        byte[] buffer = new byte[(data.Length / 4 * 3) + 3];
        if (!Convert.TryFromBase64String(data, buffer, out int written) || written == 0)
        {
            throw new WriteRejectedException("invalid_media", "The image data must be non-empty base64 text.");
        }

        return buffer.AsSpan(0, written).ToArray();
    }
}
