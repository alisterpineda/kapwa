using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

// Reads the audit log, which no endpoint gives.
internal static class TestAudit
{
    public static async Task<List<AuditEntry>> EntriesAsync(KapwaApiFactory factory, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.AsNoTracking().ToListAsync(ct);
    }
}
