using Kapwa.Core;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

// Writes tree records through a write run, to seed the state a test reads.
internal static class TestWrites
{
    // Runs the work in one write run and returns its batch ID; a run that writes nothing is a mistake in the test.
    public static async Task<Guid> RunAsync(IServiceProvider services, Actor actor, Func<TreeWrites, CancellationToken, Task> work, CancellationToken ct)
    {
        TreeWrites writes = services.GetRequiredService<TreeWrites>();
        Guid? batchId = await services.GetRequiredService<TreeWriter>().RunAsync(actor, token => work(writes, token), ct);
        return batchId ?? throw new InvalidOperationException("The write run wrote nothing.");
    }
}
