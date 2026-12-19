using Kapwa.Core;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Tests.Integration.Support;

/// <summary>A migrated database that one test owns alone.</summary>
public sealed record TestDatabase(string ConnectionString)
{
    public KapwaDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<KapwaDbContext>().UseNpgsql(ConnectionString).Options);
}