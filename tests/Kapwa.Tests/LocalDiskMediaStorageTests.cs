using Kapwa.Core.Media;

using Xunit;

namespace Kapwa.Tests;

public class LocalDiskMediaStorageTests
{
    [Fact]
    public async Task A_root_ending_in_a_separator_stores_and_reads_and_a_key_cannot_leave_the_root()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        LocalDiskMediaStorage storage = new(TestServices.NewMediaPath() + Path.DirectorySeparatorChar);
        byte[] bytes = [1, 2, 3];

        await storage.SaveAsync("tree/abc", bytes, ct);

        Assert.Equal(bytes, await storage.ReadAsync("tree/abc", ct));
        Assert.Null(await storage.ReadAsync("tree/missing", ct));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.ReadAsync("../outside", ct));
    }
}