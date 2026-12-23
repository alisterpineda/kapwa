using Xunit;

namespace Kapwa.Tests.Integration.Support;

// Waits for what a host does in its own time, such as checking the tree for issues.
public static class Eventually
{
    // Asks every 250 ms until the answer is true, and fails with what was waited for after 20 seconds.
    public static async Task TrueAsync(Func<Task<bool>> isTrue, string what, CancellationToken ct)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(20);
        while (!await isTrue())
        {
            Assert.True(DateTime.UtcNow < giveUp, what);
            await Task.Delay(250, ct);
        }
    }
}
