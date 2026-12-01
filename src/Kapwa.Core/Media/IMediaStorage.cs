namespace Kapwa.Core.Media;

public interface IMediaStorage
{
    Task SaveAsync(string key, ReadOnlyMemory<byte> bytes, CancellationToken ct);

    // The stored bytes, or null when nothing is stored under the key.
    Task<byte[]?> ReadAsync(string key, CancellationToken ct);
}