namespace Kapwa.Core.Media;

public interface IMediaStorage
{
    Task SaveAsync(string key, ReadOnlyMemory<byte> bytes, CancellationToken ct);

    // The stored bytes, or null when nothing is stored under the key.
    Task<byte[]?> ReadAsync(string key, CancellationToken ct);

    // Copies the stream into storage under its SHA-256, counting and hashing as it goes. Null when
    // the stream holds more than maxBytes, in which case nothing is kept.
    Task<StoredFile?> SaveStreamAsync(Stream content, long maxBytes, CancellationToken ct);

    // A stream over the stored bytes, or null when nothing is stored under the key.
    Stream? OpenRead(string key);
}
