using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

using Xunit;

namespace Kapwa.Tests;

public class QueryFilterTests(PostgresFixture postgres)
{
    private static readonly string[] BothFilters = [QueryFilterNames.SoftDelete, QueryFilterNames.TreeScope];

    private static readonly Dictionary<Type, string[]> ExpectedFilters = new()
    {
        [typeof(User)] = [],
        [typeof(AccessToken)] = [],
        [typeof(IdempotencyRecord)] = [],
        [typeof(AuditEntry)] = [QueryFilterNames.TreeScope],
        [typeof(IdentityUserClaim<Guid>)] = [],
        [typeof(IdentityUserLogin<Guid>)] = [],
        [typeof(IdentityUserToken<Guid>)] = [],
        [typeof(DataProtectionKey)] = [],
    };

    [Fact]
    public void Every_entity_declares_tree_scope_and_soft_delete_filters_unless_listed_as_exempt()
    {
        using KapwaDbContext db = postgres.CreateDbContext();

        foreach (IEntityType entityType in db.Model.GetEntityTypes())
        {
            string[] expected = ExpectedFilters.GetValueOrDefault(entityType.ClrType, BothFilters);
            string[] actual = entityType.GetDeclaredQueryFilters()
                .Select(f => f.Key ?? "(unnamed)")
                .Order()
                .ToArray();

            Assert.True(
                expected.SequenceEqual(actual),
                $"{entityType.ClrType.Name} declares [{string.Join(", ", actual)}], expected [{string.Join(", ", expected)}]");
        }
    }

    [Fact]
    public async Task Tree_queries_return_only_the_current_live_tree()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string prefix = $"filter-{Guid.NewGuid():N}";
        User user = new() { UserName = prefix, CreatedAt = DateTimeOffset.UtcNow };
        Tree first = new() { Name = $"{prefix}-first", OwnerUserId = user.Id, CreatedAt = DateTimeOffset.UtcNow };
        Tree second = new() { Name = $"{prefix}-second", OwnerUserId = user.Id, CreatedAt = DateTimeOffset.UtcNow };

        await using (KapwaDbContext seed = postgres.CreateDbContext())
        {
            seed.Users.Add(user);
            seed.Trees.AddRange(first, second);
            await seed.SaveChangesAsync(ct);
            first.DeletedAt = DateTimeOffset.UtcNow;
            await seed.SaveChangesAsync(ct);
        }

        await using KapwaDbContext unset = postgres.CreateDbContext();
        Assert.Empty(await unset.Trees.Where(t => t.Name.StartsWith(prefix)).ToListAsync(ct));

        await using KapwaDbContext onSecond = postgres.CreateDbContext();
        onSecond.CurrentTreeId = second.Id;
        Tree found = Assert.Single(await onSecond.Trees.Where(t => t.Name.StartsWith(prefix)).ToListAsync(ct));
        Assert.Equal(second.Id, found.Id);

        await using KapwaDbContext onFirst = postgres.CreateDbContext();
        onFirst.CurrentTreeId = first.Id;
        Assert.Empty(await onFirst.Trees.Where(t => t.Name.StartsWith(prefix)).ToListAsync(ct));

        List<Tree> withDeleted = await onFirst.Trees
            .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
            .Where(t => t.Name.StartsWith(prefix))
            .ToListAsync(ct);
        Assert.Equal(first.Id, Assert.Single(withDeleted).Id);

        await using KapwaDbContext byOwner = postgres.CreateDbContext();
        byOwner.CurrentOwnerId = user.Id;
        Tree owned = Assert.Single(await byOwner.Trees.Where(t => t.Name.StartsWith(prefix)).ToListAsync(ct));
        Assert.Equal(second.Id, owned.Id);

        await using KapwaDbContext byOther = postgres.CreateDbContext();
        byOther.CurrentOwnerId = Guid.NewGuid();
        Assert.Empty(await byOther.Trees.Where(t => t.Name.StartsWith(prefix)).ToListAsync(ct));

        await using KapwaDbContext selectedWins = postgres.CreateDbContext();
        selectedWins.CurrentTreeId = second.Id;
        selectedWins.CurrentOwnerId = Guid.NewGuid();
        Assert.Equal(second.Id, Assert.Single(await selectedWins.Trees.Where(t => t.Name.StartsWith(prefix)).ToListAsync(ct)).Id);
    }

    [Fact]
    public void No_source_file_bypasses_tree_scope()
    {
        string root = RepositoryRoot.Find();
        string sourceRoot = Path.Combine(root, "src");
        string migrations = Path.DirectorySeparatorChar + "Migrations" + Path.DirectorySeparatorChar;
        string setupService = Path.Combine(sourceRoot, "Kapwa.Core", "Services", "SetupService.cs");

        List<string> offenders = [];
        foreach (string file in Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(migrations))
            {
                continue;
            }

            bool isSetupService = Path.GetFullPath(file) == Path.GetFullPath(setupService);
            foreach (BypassFinding finding in TreeScopeBypassScanner.Scan(File.ReadAllText(file)))
            {
                if (isSetupService && finding.Kind == BypassKind.RawSql)
                {
                    continue;
                }

                offenders.Add($"{Path.GetRelativePath(root, file)}:{finding.Line} {finding.Kind}: {finding.Text}");
            }
        }

        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void Scanner_flags_tree_scope_bypasses()
    {
        Assert.Equal(BypassKind.FilterBypass, Assert.Single(TreeScopeBypassScanner.Scan("q.IgnoreQueryFilters()")).Kind);
        Assert.Equal(
            BypassKind.FilterBypass,
            Assert.Single(TreeScopeBypassScanner.Scan("q.IgnoreQueryFilters([QueryFilterNames.TreeScope])")).Kind);
        Assert.Equal(
            BypassKind.FilterBypass,
            Assert.Single(
                TreeScopeBypassScanner.Scan(
                    "q.IgnoreQueryFilters([QueryFilterNames.SoftDelete, QueryFilterNames.TreeScope])")).Kind);
        Assert.Equal(
            BypassKind.RawSql,
            Assert.Single(TreeScopeBypassScanner.Scan("await db.Database.ExecuteSqlAsync($\"x\", ct);")).Kind);
        Assert.Equal(
            BypassKind.BulkWrite,
            Assert.Single(TreeScopeBypassScanner.Scan("await q.ExecuteUpdateAsync(s => s, ct);")).Kind);
        Assert.Equal(
            BypassKind.BulkWrite,
            Assert.Single(TreeScopeBypassScanner.Scan("await q.ExecuteDeleteAsync(ct);")).Kind);
        Assert.Empty(TreeScopeBypassScanner.Scan("q.IgnoreQueryFilters([QueryFilterNames.SoftDelete])"));
    }
}