using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Core.Batches;
using Kapwa.Core.Media;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class MediaService(KapwaDbContext db, BatchExecutor executor, IMediaStorage storage, IReadProjection projection)
{
    public async Task<MediaResult> AttachAsync(
        Actor actor, Guid citationId, string data, string? caption, string? idempotencyKey, string? repositoryName, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        if (data is null)
        {
            throw new BatchRejectedException("invalid_media", "The image data must be base64 text.");
        }

        BatchExecutor.CheckText(caption, TextLimits.Long);

        string fingerprint = JsonSerializer.Serialize(new { citationId, data = Sha256Hex.Of(data), caption, repositoryName });
        if (await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct) is { } stored)
        {
            Guid storedId = stored.Results.First(r => r.RecordType == "media").RecordId;
            (MediaItem row, Guid replayedCitationId) = await FindWithCitationAsync(storedId, ct)
                ?? throw new BatchRejectedException("record_not_found", "The image of the replayed batch no longer exists.");
            return ToResult(stored.BatchId, row, replayedCitationId, true);
        }

        return await AttachBytesAsync(actor, citationId, Decode(data), caption, idempotencyKey, fingerprint, repositoryName, null, ct);
    }

    public async Task<MediaResult> AttachBytesAsync(
        Actor actor, Guid citationId, byte[] bytes, string? caption, string? idempotencyKey, string? fingerprint, string? repositoryName, Guid? citationHoldingId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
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
                [new CreateMediaOperation(null, new RecordRef(copyId, null), contentType, bytes.Length, sha256, caption)],
                idempotencyKey,
                fingerprint),
            ct);
        return new MediaResult(batch.BatchId, batch.Results[0].RecordId, citationId, contentType, bytes.Length, sha256, true);
    }

    public async Task<MediaFile> GetAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        (MediaItem row, Guid citationId) = await FindWithCitationAsync(mediaId, ct)
            ?? throw new BatchRejectedException("media_not_found", "No such media.");
        byte[] bytes = await storage.ReadAsync(row.Sha256, ct)
            ?? throw new BatchRejectedException("media_missing", "The file for this media is no longer stored.");
        MediaView view = projection.Project(
            actor,
            new MediaView(row.Id, citationId, row.CitationHoldingId, row.ContentType, row.ByteSize, row.Sha256, new UntrustedCaption(row.Caption)));
        return new MediaFile(view, bytes);
    }

    private async Task<(MediaItem Media, Guid CitationId)?> FindWithCitationAsync(Guid mediaId, CancellationToken ct)
    {
        var found = await (
            from m in db.Media.AsNoTracking()
            join c in db.CitationHoldings.AsNoTracking() on m.CitationHoldingId equals c.Id
            where m.Id == mediaId
            select new { Media = m, c.CitationId })
            .FirstOrDefaultAsync(ct);
        return found is null ? null : (found.Media, found.CitationId);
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

    private static MediaResult ToResult(Guid? batchId, MediaItem row, Guid citationId, bool created) =>
        new(batchId, row.Id, citationId, row.ContentType, row.ByteSize, row.Sha256, created);
}