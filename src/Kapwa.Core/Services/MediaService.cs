using System.Security.Cryptography;

using Kapwa.Core.Media;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class MediaService(KapwaDbContext db, TreeWriter writer, TreeWrites writes, IMediaStorage storage, IReadProjection projection, MediaLimits limits)
{
    public async Task<MediaResult> AttachAsync(
        Actor actor, Guid citationId, string data, string? caption, string? fileName, string? repositoryName, CancellationToken ct)
    {
        if (data is null)
        {
            throw new WriteRejectedException("invalid_media", "The image data must be base64 text.");
        }

        TreeWrites.CheckText(caption, TextLimits.Long);

        return await AttachBytesAsync(actor, citationId, Decode(data), caption, fileName, repositoryName, null, ct);
    }

    public async Task<MediaResult> AttachBytesAsync(
        Actor actor, Guid citationId, byte[] bytes, string? caption, string? fileName, string? repositoryName, Guid? citationHoldingId, CancellationToken ct)
    {
        string? name = CleanFileName(fileName);
        TreeWrites.CheckText(caption, TextLimits.Long);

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

        if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The citation does not exist.");
        }

        Guid? copyId = await FindCopyAsync(citationId, repositoryName, citationHoldingId, ct);
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        MediaItem? existing = await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.CitationId == citationId && m.Sha256 == sha256, ct);
        if (existing is not null)
        {
            return ToResult(null, existing, citationId, false);
        }

        await storage.SaveAsync(sha256, bytes, ct);

        (Guid? batchId, Guid mediaId) = await writer.RunAsync(
            actor,
            ct => writes.CreateMediaAsync(citationId, copyId, contentType, bytes.Length, sha256, caption, name, ct),
            ct);
        return new MediaResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), mediaId, citationId, contentType, bytes.Length, sha256, true);
    }

    // A file name is kept as given, trimmed; a blank one is none.
    private static string? CleanFileName(string? fileName)
    {
        string? name = string.IsNullOrWhiteSpace(fileName) ? null : fileName.Trim();
        TreeWrites.CheckText(name, TextLimits.Short);
        return name;
    }

    // Streams a file of any type onto a source, listing the holding it came from when one is given. Nothing is kept when it is
    // empty or over the operator's cap. Bytes the source already holds write no new file; a holding they do not yet list is added.
    public async Task<MediaResult> AttachToSourceAsync(
        Actor actor, Guid sourceId, Guid? holdingId, Stream content, string? fileName, string? caption, CancellationToken ct)
    {
        string? name = CleanFileName(fileName);
        TreeWrites.CheckText(caption, TextLimits.Long);

        if (!await db.Sources.AnyAsync(s => s.Id == sourceId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The source does not exist.");
        }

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
                ct => writes.CreateSourceFileAsync(sourceId, holdingId, contentType, stored.ByteSize, stored.Sha256, name, caption, ct),
                ct);
            return new MediaResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), mediaId, null, contentType, stored.ByteSize, stored.Sha256, true);
        }
        catch (WriteRejectedException rejected) when (rejected.Code == "media_exists")
        {
            // Another upload of the same bytes to this source was stored first: answer with its row, as for a repeated upload.
            MediaItem first = await FindFileAsync(sourceId, stored.Sha256, ct) ?? throw new InvalidOperationException("The file that was stored first is gone.");
            return await ListHoldingAsync(actor, first, holdingId, ct);
        }
    }

    private Task<MediaItem?> FindFileAsync(Guid sourceId, string sha256, CancellationToken ct) =>
        db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.SourceId == sourceId && m.Sha256 == sha256, ct);

    // Answers for a file the source already holds, adding the holding to its list when it is given and not yet listed.
    private async Task<MediaResult> ListHoldingAsync(Actor actor, MediaItem file, Guid? holdingId, CancellationToken ct)
    {
        Guid? batchId = null;
        if (holdingId is { } named && !await db.SourceFileHoldings.AnyAsync(l => l.MediaId == file.Id && l.HoldingId == named, ct))
        {
            batchId = await writer.RunAsync(actor, ct => writes.LinkFileHoldingAsync(file.Id, named, ct), ct);
        }

        return ToResult(batchId, file, null, false);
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

    // The file as a stream from disk, for serving without reading it whole into memory.
    public async Task<(MediaView View, Stream Content)> OpenAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        MediaItem row = await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mediaId, ct)
            ?? throw new WriteRejectedException("media_not_found", "No such media.");
        Stream content = storage.OpenRead(row.Sha256)
            ?? throw new WriteRejectedException("media_missing", "The file for this media is no longer stored.");
        IReadOnlyList<Guid> holdingIds = row.SourceId is null ? [] : (await ReadQueries.HoldingIdsOfAsync(db, [row.Id], ct))[row.Id].ToList();
        return (projection.Project(actor, ReadQueries.MediaViewOf(row, holdingIds)), content);
    }

    // Sets the caption of a stored image or file. A citation image also takes the copy it was taken from, and a source file the
    // holdings it came from; what is not given is cleared, a blank caption included.
    public async Task UpdateAsync(Actor actor, Guid mediaId, string? caption, Guid? citationHoldingId, IReadOnlyList<Guid> holdingIds, CancellationToken ct)
    {
        string? kept = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim();
        await writer.RunAsync(
            actor,
            async ct =>
            {
                MediaItem media = await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mediaId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The media does not exist.");

                if (media.CitationId is not { } citationId)
                {
                    if (citationHoldingId is not null)
                    {
                        throw new WriteRejectedException("invalid_value", "A file on a source cannot name a repository copy.");
                    }
                }
                else
                {
                    if (holdingIds.Count > 0)
                    {
                        throw new WriteRejectedException("invalid_value", "An image on a citation cannot list holdings.");
                    }

                    if (citationHoldingId is { } copyId
                        && !await db.CitationHoldings.AnyAsync(c => c.Id == copyId && c.CitationId == citationId, ct))
                    {
                        throw new WriteRejectedException("record_not_found", "The citation has no such repository copy.");
                    }
                }

                await writes.UpdateMediaAsync(mediaId, kept, citationHoldingId, ct);
                if (media.SourceId is not null)
                {
                    await writes.SetFileHoldingsAsync(mediaId, holdingIds, ct);
                }
            },
            ct);
    }

    public async Task RemoveAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Media.AnyAsync(m => m.Id == mediaId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The media does not exist.");
                }

                await writes.DeleteAsync(RecordTypes.Media, mediaId, ct);
            },
            ct);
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
            string wanted = repositoryName.Trim();
            return copies.FirstOrDefault(c => string.Equals(c.Untrusted.RepositoryName, wanted, StringComparison.Ordinal))?.Id
                ?? throw new WriteRejectedException("record_not_found", $"The citation has no copy at the repository {wanted}.");
        }

        return copies.Count == 1 ? copies[0].Id : null;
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

    private static MediaResult ToResult(Guid? batchId, MediaItem row, Guid? citationId, bool created) =>
        new(batchId, row.Id, citationId, row.ContentType, row.ByteSize, row.Sha256, created);
}