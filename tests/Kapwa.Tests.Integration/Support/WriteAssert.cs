using Kapwa.Core;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

internal static class WriteAssert
{
    // Runs the work in one write run, expects it to be refused with the code, and expects the attempt to have added no audit row.
    public static async Task RejectedAsync(
        IServiceProvider services, Actor actor, Func<TreeWrites, CancellationToken, Task> work, string code, CancellationToken ct)
    {
        KapwaDbContext db = services.GetRequiredService<KapwaDbContext>();
        int auditRowsBefore = await db.AuditEntries.AsNoTracking().CountAsync(ct);

        WriteRejectedException ex = await Assert.ThrowsAsync<WriteRejectedException>(() => TestWrites.RunAsync(services, actor, work, ct));
        Assert.Equal(code, ex.Code);

        Assert.Equal(auditRowsBefore, await db.AuditEntries.AsNoTracking().CountAsync(ct));
    }
}
