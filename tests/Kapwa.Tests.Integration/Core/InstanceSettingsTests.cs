using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Settings;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class InstanceSettingsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_setting_reads_its_default_until_set_and_ignores_fields_it_no_longer_has()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        Actor actor = await TestActors.CreateAsync(scope.ServiceProvider, "settings-admin", ct, role: UserRole.Admin);
        InstanceSettings settings = scope.ServiceProvider.GetRequiredService<InstanceSettings>();

        Assert.False((await settings.GetAsync<AccessSettings>(ct)).PublicAccess);

        await settings.SetAsync(actor, new AccessSettings { PublicAccess = true }, ct);
        Assert.True((await settings.GetAsync<AccessSettings>(ct)).PublicAccess);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "InstanceSettings" WHERE "Key" = 'access'""", ct));

        await settings.SetAsync(actor, new AccessSettings { PublicAccess = false }, ct);
        Assert.False((await settings.GetAsync<AccessSettings>(ct)).PublicAccess);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "InstanceSettings" """, ct));

        await using KapwaDbContext read = database.CreateDbContext();
        List<AuditEntry> rows = await read.AuditEntries
            .Where(a => a.RecordType == "instance_setting")
            .OrderBy(a => a.Timestamp).ThenBy(a => a.Sequence)
            .ToListAsync(ct);
        Assert.Equal(2, rows.Count);
        Assert.Null(rows[0].Before);
        Assert.True(PublicAccessOf(rows[0].After!));
        Assert.True(PublicAccessOf(rows[1].Before!));
        Assert.False(PublicAccessOf(rows[1].After!));

        await testDb.ExecuteAsync("""UPDATE "InstanceSettings" SET "Value" = '{"publicAccess":true,"retired":1}'::jsonb WHERE "Key" = 'access'""", ct);
        await using AsyncServiceScope fresh = provider.CreateAsyncScope();
        Assert.True((await fresh.ServiceProvider.GetRequiredService<InstanceSettings>().GetAsync<AccessSettings>(ct)).PublicAccess);
    }

    // An audit entry's value field holds the stored jsonb text, which parses on its own.
    private static bool PublicAccessOf(string audit)
    {
        using JsonDocument outer = JsonDocument.Parse(audit);
        using JsonDocument value = JsonDocument.Parse(outer.RootElement.GetProperty("value").GetString()!);
        return value.RootElement.GetProperty("publicAccess").GetBoolean();
    }
}
