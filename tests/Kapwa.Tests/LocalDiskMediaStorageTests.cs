using System.Security.Cryptography;

using Kapwa.Core.Media;

using Xunit;

namespace Kapwa.Tests;

public class LocalDiskMediaStorageTests
{
    [Fact]
    public async Task A_file_is_stored_in_the_folder_named_by_the_first_two_characters_of_its_hash()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string root = TestServices.NewMediaPath();
        LocalDiskMediaStorage storage = new(root);
        byte[] streamed = Enumerable.Range(0, 200_000).Select(i => (byte)(i % 250 + 1)).ToArray();
        string streamedHash = Convert.ToHexStringLower(SHA256.HashData(streamed));
        byte[] small = [4, 5, 6];
        string smallHash = Convert.ToHexStringLower(SHA256.HashData(small));

        await storage.SaveStreamAsync(new MemoryStream(streamed), 200_000, ct);
        await storage.SaveAsync(smallHash, small, ct);

        string[] files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        Assert.Equal(2, files.Length);
        Assert.Contains(Path.Combine(root, streamedHash[..2], streamedHash), files);
        Assert.Contains(Path.Combine(root, smallHash[..2], smallHash), files);
        Assert.Empty(Directory.GetFiles(root));
        Assert.Equal(small, await storage.ReadAsync(smallHash, ct));
        using (Stream read = storage.OpenRead(streamedHash)!)
        {
            MemoryStream copy = new();
            await read.CopyToAsync(copy, ct);
            Assert.Equal(streamed, copy.ToArray());
        }

        await Assert.ThrowsAsync<ArgumentException>(() => storage.ReadAsync("abc", ct));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.ReadAsync("../outside", ct));
    }

    [Fact]
    public async Task A_root_ending_in_a_separator_stores_and_reads_and_a_key_cannot_leave_the_root()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        LocalDiskMediaStorage storage = new(TestServices.NewMediaPath() + Path.DirectorySeparatorChar);
        byte[] bytes = [1, 2, 3];
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));

        await storage.SaveAsync(hash, bytes, ct);

        Assert.Equal(bytes, await storage.ReadAsync(hash, ct));
        Assert.Null(await storage.ReadAsync(new string('0', 64), ct));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.ReadAsync("../outside", ct));
    }

    [Fact]
    public async Task A_streamed_file_is_stored_under_its_hash_and_one_over_the_cap_leaves_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string root = TestServices.NewMediaPath();
        LocalDiskMediaStorage storage = new(root);
        byte[] bytes = Enumerable.Range(0, 200_000).Select(i => (byte)(i % 250 + 1)).ToArray();
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));

        StoredFile? stored = await storage.SaveStreamAsync(new MemoryStream(bytes), 200_000, ct);

        Assert.NotNull(stored);
        Assert.Equal(hash, stored.Sha256);
        Assert.Equal(200_000, stored.ByteSize);
        Assert.Equal(bytes[..16], stored.Head);
        using (Stream read = storage.OpenRead(hash)!)
        {
            MemoryStream copy = new();
            await read.CopyToAsync(copy, ct);
            Assert.Equal(bytes, copy.ToArray());
        }

        StoredFile? again = await storage.SaveStreamAsync(new MemoryStream(bytes), 200_000, ct);

        Assert.Equal(hash, again!.Sha256);
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));

        StoredFile? over = await storage.SaveStreamAsync(new MemoryStream(new byte[200_001]), 200_000, ct);

        Assert.Null(over);
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        Assert.Null(storage.OpenRead(new string('0', 64)));
    }

    [Fact]
    public async Task Saving_bytes_already_stored_leaves_the_stored_file_untouched()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string root = TestServices.NewMediaPath();
        LocalDiskMediaStorage storage = new(root);
        byte[] bytes = [1, 2, 3];
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        string stored = Path.Combine(root, hash[..2], hash);
        DateTime written = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        await storage.SaveAsync(hash, bytes, ct);
        File.SetLastWriteTimeUtc(stored, written);
        await storage.SaveAsync(hash, bytes, ct);

        Assert.Equal(written, File.GetLastWriteTimeUtc(stored));
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }
}
