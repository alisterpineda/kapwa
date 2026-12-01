using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

using Xunit;

using ConclusionFact = Kapwa.Core.Model.Fact;

namespace Kapwa.Tests;

public class SchemaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Users_and_trees_are_stored_with_version_7_uuid_keys()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        User user = new() { UserName = $"user-{Guid.NewGuid()}", CreatedAt = DateTimeOffset.UtcNow };
        Tree tree = new() { Name = "Home", OwnerUserId = user.Id, CreatedAt = DateTimeOffset.UtcNow };

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Users.Add(user);
            db.Trees.Add(tree);
            await db.SaveChangesAsync(ct);
        }

        Assert.Equal(7, user.Id.Version);
        Assert.Equal(7, tree.Id.Version);

        TestDb testDb = new(postgres.ConnectionString);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Users" WHERE "Id" = @id""", ct, ("id", user.Id)));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Trees" WHERE "Id" = @id""", ct, ("id", tree.Id)));
        Assert.Equal(
            2,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_name IN ('Users', 'Trees') AND column_name = 'Id' AND data_type = 'uuid'
                """,
                ct));
    }

    [Fact]
    public async Task Evidence_rows_are_read_only_in_their_own_tree_and_only_while_live()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Tree[] trees = await SaveTreesAsync(["A", "B"], ct);
        Tree treeA = trees[0];
        Tree treeB = trees[1];
        Source sourceA = new() { TreeId = treeA.Id, Title = "Source A", CreatedAt = now };
        Source sourceB = new() { TreeId = treeB.Id, Title = "Source B", CreatedAt = now };
        Citation first = NewCitation(treeA, sourceA, "5");

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Sources.AddRange(sourceA, sourceB);
            db.Citations.Add(first);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Equal([sourceA.Id], await db.Sources.Select(s => s.Id).ToListAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeB.Id;
            Assert.Equal([sourceB.Id], await db.Sources.Select(s => s.Id).ToListAsync(ct));
        }

        TestDb testDb = new(postgres.ConnectionString);
        Assert.Equal(
            1,
            await testDb.CountAsync(
                """SELECT count(*) FROM "Citations" WHERE "Id" = @id AND "Fields"->'x'->'y'->>1 = 'two'""",
                ct,
                ("id", first.Id)));

        Citation duplicate = NewCitation(treeA, sourceA, "5");
        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Citations.Add(duplicate);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        Citation other = NewCitation(treeA, sourceA, "6");
        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Citations.Add(other);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Citation tracked = await db.Citations.SingleAsync(c => c.Id == first.Id, ct);
            tracked.DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Equal([other.Id], await db.Citations.Select(c => c.Id).ToListAsync(ct));
            Assert.Contains(
                first.Id,
                await db.Citations.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).Select(c => c.Id).ToListAsync(ct));
        }

        Citation replacement = NewCitation(treeA, sourceA, "5");
        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Citations.Add(replacement);
            await db.SaveChangesAsync(ct);
        }

        foreach (Guid id in new[] { sourceA.Id, sourceB.Id, first.Id, other.Id, replacement.Id })
        {
            Assert.Equal(7, id.Version);
        }

        Assert.All([sourceA.Version, sourceB.Version, first.Version, other.Version, replacement.Version], v => Assert.Equal(1, v));
    }

    [Fact]
    public async Task Conclusion_rows_are_read_only_in_their_own_tree_and_only_while_live()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Tree[] trees = await SaveTreesAsync(["A", "B"], ct);
        Tree treeA = trees[0];
        Tree treeB = trees[1];
        Person child = NewPerson(treeA);
        Person parent = NewPerson(treeA);
        Person stranger = NewPerson(treeB);
        PersonName name = new() { TreeId = treeA.Id, PersonId = child.Id, NameAsWritten = "Eleuterio", Order = 1, CreatedAt = now };
        ConclusionFact baptism = new() { TreeId = treeA.Id, Type = Vocabulary.Baptism, CreatedAt = now };
        FactParticipant participant = new()
        {
            TreeId = treeA.Id,
            FactId = baptism.Id,
            PersonId = child.Id,
            Role = Vocabulary.Child,
            IsPrincipal = true,
            CreatedAt = now,
        };
        Relationship relationship = new()
        {
            TreeId = treeA.Id,
            Kind = Vocabulary.ParentChild,
            FromPersonId = parent.Id,
            ToPersonId = child.Id,
            RelationshipType = Vocabulary.Birth,
            Status = Vocabulary.Proven,
            CreatedAt = now,
        };

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Persons.AddRange(child, parent, stranger);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.PersonNames.Add(name);
            db.Facts.Add(baptism);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.FactParticipants.Add(participant);
            db.Relationships.Add(relationship);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Equal(2, await db.Persons.CountAsync(ct));
            Assert.Equal(1, await db.PersonNames.CountAsync(ct));
            Assert.Equal(1, await db.Facts.CountAsync(ct));
            Assert.Equal(1, await db.FactParticipants.CountAsync(ct));
            Assert.Equal(1, await db.Relationships.CountAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeB.Id;
            Assert.Equal([stranger.Id], await db.Persons.Select(p => p.Id).ToListAsync(ct));
            Assert.Equal(0, await db.PersonNames.CountAsync(ct));
            Assert.Equal(0, await db.Facts.CountAsync(ct));
            Assert.Equal(0, await db.FactParticipants.CountAsync(ct));
            Assert.Equal(0, await db.Relationships.CountAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Relationship tracked = await db.Relationships.SingleAsync(r => r.Id == relationship.Id, ct);
            tracked.DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Equal(0, await db.Relationships.CountAsync(ct));
        }

        PersonName orphan = new() { TreeId = treeA.Id, PersonId = Guid.CreateVersion7(), NameAsWritten = "Nobody", Order = 1, CreatedAt = now };
        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.PersonNames.Add(orphan);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }
    }

    [Fact]
    public async Task Schema_holds_exactly_the_expected_tables_and_one_asserted_link_per_record_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(postgres.ConnectionString);
        List<string> tables = await testDb.QueryStringsAsync(
            """
            SELECT table_name FROM information_schema.tables
            WHERE table_schema = 'public' AND table_name <> '__EFMigrationsHistory'
            ORDER BY table_name COLLATE "C"
            """,
            ct);
        Assert.Equal(
            [
                "AccessTokens",
                "AuditEntries",
                "Citations",
                "ClaimParticipants",
                "Claims",
                "FactParticipants",
                "Facts",
                "IdempotencyRecords",
                "IdentityLinks",
                "PersonNames",
                "Persons",
                "RecordPersons",
                "Relationships",
                "Sources",
                "SupportLinks",
                "Trees",
                "Users",
            ],
            tables);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        Tree[] trees = await SaveTreesAsync(["Links", "Other"], ct);
        Tree tree = trees[0];
        Tree other = trees[1];
        Source source = new() { TreeId = tree.Id, Title = "Source", CreatedAt = now };
        Citation citation = NewCitation(tree, source, "5");
        RecordPerson recordPerson = new() { TreeId = tree.Id, CitationId = citation.Id, Position = 1, CreatedAt = now };
        Person first = NewPerson(tree);
        Person second = NewPerson(tree);
        IdentityLink asserted = NewLink(tree, recordPerson, first, Vocabulary.Asserted);

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Sources.Add(source);
            db.Persons.AddRange(first, second);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Citations.Add(citation);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.RecordPersons.Add(recordPerson);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.IdentityLinks.Add(asserted);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.IdentityLinks.Add(NewLink(tree, recordPerson, second, Vocabulary.Asserted));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        IdentityLink rejected = NewLink(tree, recordPerson, second, Vocabulary.Rejected);
        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.IdentityLinks.Add(rejected);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = tree.Id;
            Assert.Equal(2, await db.IdentityLinks.CountAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = other.Id;
            Assert.Equal(0, await db.IdentityLinks.CountAsync(ct));
        }

        Assert.Equal(7, asserted.Id.Version);
        Assert.Equal(1, asserted.Version);
    }

    private async Task<Tree[]> SaveTreesAsync(string[] names, CancellationToken ct)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        User user = new() { UserName = $"user-{Guid.NewGuid()}", CreatedAt = now };
        Tree[] trees = [.. names.Select(name => new Tree { Name = name, OwnerUserId = user.Id, CreatedAt = now })];

        await using KapwaDbContext db = postgres.CreateDbContext();
        db.Users.Add(user);
        db.Trees.AddRange(trees);
        await db.SaveChangesAsync(ct);
        return trees;
    }

    private static Person NewPerson(Tree tree) =>
        new()
        {
            TreeId = tree.Id,
            Sex = Vocabulary.Unknown,
            LivingStatus = Vocabulary.Unknown,
            CreatedAt = DateTimeOffset.UtcNow,
        };

    private static IdentityLink NewLink(Tree tree, RecordPerson recordPerson, Person person, string status) =>
        new()
        {
            TreeId = tree.Id,
            RecordPersonId = recordPerson.Id,
            PersonId = person.Id,
            Confidence = "high",
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
        };

    private static Citation NewCitation(Tree tree, Source source, string entryNumber) =>
        new()
        {
            TreeId = tree.Id,
            SourceId = source.Id,
            Film = "F1",
            ImageNumber = "10",
            EntryNumber = entryNumber,
            Fields = """{"x":{"y":[1,"two"]}}""",
            CreatedAt = DateTimeOffset.UtcNow,
        };
}