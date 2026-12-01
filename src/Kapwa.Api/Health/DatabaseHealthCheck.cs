using Kapwa.Core;

using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Kapwa.Api.Health;

public sealed class DatabaseHealthCheck(KapwaDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy();
}