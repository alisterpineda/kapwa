using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

public class QueryFilterTests(PostgresFixture postgres)
{
    private static readonly string[] SoftDeleteOnly = [QueryFilterNames.SoftDelete];

    private static readonly string[] SoftDeleteAndPrivate = [QueryFilterNames.Private, QueryFilterNames.SoftDelete];

    private static readonly string[] SoftDeletePrivateAndMemos = [QueryFilterNames.Memos, QueryFilterNames.Private, QueryFilterNames.SoftDelete];

    private static readonly Dictionary<Type, string[]> ExpectedFilters = new()
    {
        [typeof(Source)] = SoftDeleteAndPrivate,
        [typeof(Citation)] = SoftDeleteAndPrivate,
        [typeof(Memo)] = SoftDeletePrivateAndMemos,
        [typeof(User)] = [],
        [typeof(UserPreference)] = [],
        [typeof(SharedPassword)] = [],
        [typeof(AuditEntry)] = [],
        [typeof(IdentityUserClaim<Guid>)] = [],
        [typeof(IdentityUserLogin<Guid>)] = [],
        [typeof(IdentityUserToken<Guid>)] = [],
        [typeof(DataProtectionKey)] = [],
        [typeof(PersonLife)] = [],
        [typeof(StoredIssue)] = [],
        [typeof(StoredIssueRecord)] = [],
    };

    [Fact]
    public void Every_entity_declares_the_soft_delete_filter_unless_listed_as_exempt()
    {
        using KapwaDbContext db = postgres.CreateDbContext();

        foreach (IEntityType entityType in db.Model.GetEntityTypes())
        {
            string[] expected = ExpectedFilters.GetValueOrDefault(entityType.ClrType, SoftDeleteOnly);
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
    public void No_source_file_writes_with_raw_sql_or_in_bulk()
    {
        string root = RepositoryRoot.Find();
        string sourceRoot = Path.Combine(root, "src");
        string migrations = Path.DirectorySeparatorChar + "Migrations" + Path.DirectorySeparatorChar;
        string recordLocks = Path.Combine(sourceRoot, "Kapwa.Core", "RecordLocks.cs");
        string placeBranches = Path.Combine(sourceRoot, "Kapwa.Core", "Reads", "PlaceBranches.cs");
        string searchTextRefresh = Path.Combine(sourceRoot, "Kapwa.Core", "SearchTextRefresh.cs");

        List<string> offenders = [];
        foreach (string file in Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(migrations))
            {
                continue;
            }

            bool isRecordLocks = Path.GetFullPath(file) == Path.GetFullPath(recordLocks);
            bool isPlaceBranches = Path.GetFullPath(file) == Path.GetFullPath(placeBranches);
            // Search text is derived, so correcting it after a migration changes nothing anyone wrote.
            bool isSearchTextRefresh = Path.GetFullPath(file) == Path.GetFullPath(searchTextRefresh);
            foreach (BypassFinding finding in UnauditedWriteScanner.Scan(File.ReadAllText(file)))
            {
                // The advisory locks and the recursive queries of the places below or above others are raw SQL that writes nothing.
                if ((isRecordLocks || isPlaceBranches) && finding.Kind == BypassKind.RawSql)
                {
                    continue;
                }

                if (isSearchTextRefresh && finding.Kind == BypassKind.BulkWrite)
                {
                    continue;
                }

                offenders.Add($"{Path.GetRelativePath(root, file)}:{finding.Line} {finding.Kind}: {finding.Text}");
            }
        }

        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void Scanner_flags_raw_sql_and_bulk_writes()
    {
        Assert.Equal(
            BypassKind.RawSql,
            Assert.Single(UnauditedWriteScanner.Scan("await db.Database.ExecuteSqlAsync($\"x\", ct);")).Kind);
        Assert.Equal(
            BypassKind.BulkWrite,
            Assert.Single(UnauditedWriteScanner.Scan("await q.ExecuteUpdateAsync(s => s, ct);")).Kind);
        Assert.Equal(
            BypassKind.BulkWrite,
            Assert.Single(UnauditedWriteScanner.Scan("await q.ExecuteDeleteAsync(ct);")).Kind);
    }
}