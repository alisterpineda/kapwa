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
        Actor actor, Guid citationId, string data, string? caption, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        if (data is null)
        {
            throw new BatchRejectedException("invalid_media", "The image data must be base64 text.");
        }

        BatchExecutor.CheckText(caption, TextLimits.Long);

        string fingerprint = JsonSerializer.Serialize(new { citationId, data = Sha256Hex.Of(data), caption });
        if (await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct) is { } stored)
        {
            Guid storedId = stored.Results.First(r => r.RecordType == "media").RecordId;
            MediaItem row = await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.Id == storedId, ct)
                ?? throw new BatchRejectedException("record_not_found", "The image of the replayed batch no longer exists.");
            return ToResult(stored.BatchId, row, true);
        }

        return await AttachBytesAsync(actor, citationId, Decode(data), caption, idempotencyKey, fingerprint, ct);
    }

    public async Task<MediaResult> AttachBytesAsync(
        Actor actor, Guid citationId, byte[] bytes, string? caption, string? idempotencyKey, string? fingerprint, CancellationToken ct)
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

        string sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        MediaItem? existing = await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.CitationId == citationId && m.Sha256 == sha256, ct);
        if (existing is not null)
        {
            return ToResult(null, existing, false);
        }

        await storage.SaveAsync(sha256, bytes, ct);

        BatchResult batch = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [new CreateMediaOperation(null, new RecordRef(citationId, null), contentType, bytes.Length, sha256, caption)],
                idempotencyKey,
                fingerprint),
            ct);
        return new MediaResult(batch.BatchId, batch.Results[0].RecordId, citationId, contentType, bytes.Length, sha256, true);
    }

    public async Task<MediaFile> GetAsync(Actor actor, Guid mediaId, CancellationToken ct)
    {
        MediaItem row = await db.Media.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mediaId, ct)
            ?? throw new BatchRejectedException("media_not_found", "No such media.");
        byte[] bytes = await storage.ReadAsync(row.Sha256, ct)
            ?? throw new BatchRejectedException("media_missing", "The file for this media is no longer stored.");
        MediaView view = projection.Project(
            actor,
            new MediaView(row.Id, row.CitationId, row.ContentType, row.ByteSize, row.Sha256, new UntrustedCaption(row.Caption)));
        return new MediaFile(view, bytes);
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

    private static MediaResult ToResult(Guid? batchId, MediaItem row, bool created) =>
        new(batchId, row.Id, row.CitationId, row.ContentType, row.ByteSize, row.Sha256, created);
}