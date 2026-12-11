using System.Security.Cryptography;

namespace Kapwa.Core.Media;

public sealed class LocalDiskMediaStorage(string root) : IMediaStorage
{
    // Without a trailing separator, so a root configured with one still prefixes its files.
    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public async Task SaveAsync(string key, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        string path = PathOf(key);
        // A key names its bytes, so a stored file is never rewritten.
        if (File.Exists(path))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Written beside the target and moved into place, so a reader never sees half a file.
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, ct);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public async Task<byte[]?> ReadAsync(string key, CancellationToken ct)
    {
        string path = PathOf(key);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null;
    }

    public async Task<StoredFile?> SaveStreamAsync(Stream content, long maxBytes, CancellationToken ct)
    {
        string incoming = PathOf("incoming");
        Directory.CreateDirectory(incoming);
        string temporary = Path.Combine(incoming, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] head = new byte[16];
            byte[] buffer = new byte[81920];
            long size = 0;
            await using (FileStream file = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    if (size < head.Length)
                    {
                        buffer.AsSpan(0, Math.Min(read, head.Length - (int)size)).CopyTo(head.AsSpan((int)size));
                    }

                    size += read;
                    if (size > maxBytes)
                    {
                        return null;
                    }

                    hash.AppendData(buffer.AsSpan(0, read));
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }

            string sha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
            if (size > 0)
            {
                string path = PathOf(sha256);
                if (!File.Exists(path))
                {
                    File.Move(temporary, path, overwrite: true);
                }
            }

            return new StoredFile(sha256, size, head.AsSpan(0, (int)Math.Min(size, head.Length)).ToArray());
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public Stream? OpenRead(string key)
    {
        string path = PathOf(key);
        return File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true)
            : null;
    }

    private string PathOf(string key)
    {
        string full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("The key leaves the media directory.", nameof(key));
        }

        return full;
    }
}