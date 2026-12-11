using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Core.Batches;
using Kapwa.Core.Media;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class MediaService(KapwaDbContext db, BatchExecutor executor, IMediaStorage storage, IReadProjection projection, MediaLimits limits)
{
    public async Task<MediaResult> AttachAsync(
        Actor actor, Guid citationId, string data, string? caption, string? fileName, string? idempotencyKey, string? repositoryName, CancellationToken ct)
    {
        if (data is null)
        {
            throw new BatchRejectedException("invalid_media", "The image data must be base64 text.");
        }

        BatchExecutor.CheckText(caption, TextLimits.Long);

        string fingerprint = JsonSerializer.Serialize(new { citationId, data = Sha256Hex.Of(data), caption, fileName, repositoryName });
        if (await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct) is { } stored)
        {
            Guid storedId = stored.Results.First(r => r.RecordType == "media").RecordId;
            (MediaItem row, Guid? replayedCitationId) = await FindWithCitationAsync(storedId, ct)
                ?? throw new BatchRejectedException("record_not_found", "The image of the replayed batch no longer exists.");
            return ToResult(stored.BatchId, row, replayedCitationId, true);
        }

        return await AttachBytesAsync(actor, citationId, Decode(data), caption, fileName, idempotencyKey, fingerprint, repositoryName, null, ct);
    }

    public async Task<MediaResult> AttachBytesAsync(
        Actor actor, Guid citationId, byte[] bytes, string? caption, string? fileName, string? idempotencyKey, string? fingerprint, string? repositoryName, Guid? citationHoldingId, CancellationToken ct)
    {
        string? name = CleanFileName(fileName);
        BatchExecutor.CheckText(caption, TextLimits.Long);

        if (bytes.Length == 0)
        {
            throw new BatchRejectedException("invalid_media", "The image must not be empty.");
        }

        if (bytes.Length > MediaSniffer.MaxBytes)
        {
            throw new BatchRejectedException("media_too_large", $"An image is at most {MediaSniffer.MaxBytes} bytes.");
        }

        string contentType = MediaSniffer.Detect(bytes)
            ?? throw new BatchRejectedException("unsupported_media_type", "The data must be a JPEG, PNG or WebP image.");

        if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The citation does not exist.");
        }

        Guid copyId = await FindCopyAsync(citationId, repositoryName, citationHoldingId, ct);
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        MediaItem? existing = await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.CitationHoldingId == copyId && m.Sha256 == sha256, ct);
        if (existing is not null)
        {
            return ToResult(null, existing, citationId, false);
        }

        await storage.SaveAsync(sha256, bytes, ct);

        BatchResult batch = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [new CreateMediaOperation(null, new RecordRef(copyId, null), contentType, bytes.Length, sha256, caption, name)],
                idempotencyKey,
                fingerprint),
            ct);
        return new MediaResult(batch.BatchId, batch.Results[0].RecordId, citationId, contentType, bytes.Length, sha256, true);
    }

    // A file name is kept as given, trimmed; a blank one is none.
    private static string? CleanFileName(string? fileName)
    {
        string? name = string.IsNullOrWhiteSpace(fileName) ? null : fileName.Trim();
        BatchExecutor.CheckText(name, TextLimits.Short);
        return name;
    }

    // Streams a file of any type onto a holding. Nothing is kept when it is empty or over the operator's cap.
    public async Task<MediaResult> AttachToHoldingAsync(
        Actor actor, Guid holdingId, Stream content, string? fileName, string? caption, CancellationToken ct)
    {
        string? name = CleanFileName(fileName);
        BatchExecutor.CheckText(caption, TextLimits.Long);

        if (!await db.Holdings.AnyAsync(h => h.Id == holdingId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The holding does not exist.");
        }

        StoredFile stored = await storage.SaveStreamAsync(content, limits.MaxHoldingFileBytes, ct)
            ?? throw new BatchRejectedException("media_too_large", $"A file is at most {limits.MaxHoldingFileBytes} bytes.");
        if (stored.ByteSize == 0)
        {
            throw new BatchRejectedException("invalid_media", "The file must not be empty.");
        }

        MediaItem? existing = await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.HoldingId == holdingId && m.Sha256 == stored.Sha256, ct);
        if (existing is not null)
        {
            return ToResult(null, existing, null, false);
        }

        string contentType = MediaSniffer.DetectAny(stored.Head);
        try
        {
            BatchResult batch = await executor.ExecuteAsync(
                actor,
                new BatchRequest([new CreateHoldingMediaOperation(null, new RecordRef(holdingId, null), contentType, stored.ByteSize, stored.Sha256, name, caption)], null, null),
                ct);
            return new MediaResult(batch.BatchId, batch.Results[0].RecordId, null, contentType, stored.ByteSize, stored.Sha256, true);
        }
        catch (BatchRejectedException rejected) when (rejected.Code == "media_exists")
        {
            // Another upload of the same bytes to this holding was stored first: answer with its row, as for a repeated upload.
            MediaItem first = await db.Media.AsNoTracking().FirstAsync(m => m.HoldingId == holdingId && m.Sha256 == stored.Sha256, ct);
            return ToResult(null, first, null, false);
        }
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
        (MediaItem row, Guid? citationId) = await FindWithCitationAsync(mediaId, ct)
            ?? throw new BatchRejectedException("media_not_found", "No such media.");
        Stream content = storage.OpenRead(row.Sha256)
            ?? throw new BatchRejectedException("media_missing", "The file for this media is no longer stored.");
        return (projection.Project(actor, ReadQueries.MediaViewOf(row, citationId)), content);
    }

    // Sets the caption of a stored image or file; a blank caption clears it.
    public async Task UpdateCaptionAsync(Actor actor, Guid mediaId, string? caption, CancellationToken ct)
    {
        if (!await db.Media.AnyAsync(m => m.Id == mediaId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The media does not exist.");
        }

        string? kept = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim();
        await executor.ExecuteAsync(
            actor,
            new BatchRequest([new UpdateMediaOperation(null, new RecordRef(mediaId, null), kept)]),
            ct);
    }

    public async Task RemoveAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        if (!await db.Media.AnyAsync(m => m.Id == mediaId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The media does not exist.");
        }

        await executor.ExecuteAsync(
            actor,
            new BatchRequest([new DeleteRecordOperation(null, BatchExecutor.MediaRecordType, new RecordRef(mediaId, null))]),
            ct);
    }

    // The media with its citation when it is on a citation copy; a holding file has no citation. A file on a removed copy is not found.
    private async Task<(MediaItem Media, Guid? CitationId)?> FindWithCitationAsync(Guid mediaId, CancellationToken ct)
    {
        var found = await (
            from m in db.Media.AsNoTracking()
            join c in db.CitationHoldings.AsNoTracking() on m.CitationHoldingId equals (Guid?)c.Id into copies
            from c in copies.DefaultIfEmpty()
            where m.Id == mediaId
            select new { Media = m, CitationId = (Guid?)c.CitationId })
            .FirstOrDefaultAsync(ct);
        return found is null || (found.Media.CitationHoldingId is not null && found.CitationId is null) ? null : (found.Media, found.CitationId);
    }

    // The copy an image goes on: the one named by its ID or its repository's name, else the citation's only copy.
    private async Task<Guid> FindCopyAsync(Guid citationId, string? repositoryName, Guid? citationHoldingId, CancellationToken ct)
    {
        List<CitationHoldingView> copies = (await ReadQueries.CopiesAsync(db, [citationId], ct))[citationId].ToList();

        if (citationHoldingId is { } named)
        {
            return copies.Any(c => c.Id == named)
                ? named
                : throw new BatchRejectedException("record_not_found", "The citation has no such repository copy.");
        }

        if (repositoryName is not null)
        {
            string wanted = repositoryName.Trim();
            return copies.FirstOrDefault(c => string.Equals(c.Untrusted.RepositoryName, wanted, StringComparison.Ordinal))?.Id
                ?? throw new BatchRejectedException("record_not_found", $"The citation has no copy at the repository {wanted}.");
        }

        if (copies.Count == 1)
        {
            return copies[0].Id;
        }

        throw new BatchRejectedException(
            "repository_required",
            copies.Count == 0
                ? "The citation has no repository: add one before attaching an image."
                : "The citation has several repositories: name the one the image belongs to.");
    }

    private static byte[] Decode(string data)
    {
        // Base64 decodes to at most three bytes for every four characters.
        byte[] buffer = new byte[(data.Length / 4 * 3) + 3];
        if (!Convert.TryFromBase64String(data, buffer, out int written) || written == 0)
        {
            throw new BatchRejectedException("invalid_media", "The image data must be non-empty base64 text.");
        }

        return buffer.AsSpan(0, written).ToArray();
    }

    private static MediaResult ToResult(Guid? batchId, MediaItem row, Guid? citationId, bool created) =>
        new(batchId, row.Id, citationId, row.ContentType, row.ByteSize, row.Sha256, created);
}