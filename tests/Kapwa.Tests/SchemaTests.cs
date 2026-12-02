using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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

        EntryName name = new() { TreeId = treeA.Id, CitationId = first.Id, Position = 0, NameAsWritten = "Pedro", CreatedAt = now };
        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.EntryNames.Add(name);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeB.Id;
            Assert.Empty(await db.EntryNames.ToListAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Equal([name.Id], await db.EntryNames.Select(n => n.Id).ToListAsync(ct));
            (await db.EntryNames.SingleAsync(ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Empty(await db.EntryNames.ToListAsync(ct));
            Assert.Equal([name.Id], await db.EntryNames.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).Select(n => n.Id).ToListAsync(ct));
        }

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

        Source linkSource = new() { TreeId = treeA.Id, Title = "Register", CreatedAt = now };
        Citation linkCitation = NewCitation(treeA, linkSource, "9");
        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Sources.Add(linkSource);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Citations.Add(linkCitation);
            await db.SaveChangesAsync(ct);
        }

        CitationLink factLink = new() { TreeId = treeA.Id, CitationId = linkCitation.Id, Position = 0, FactId = baptism.Id, Quote = "bautizado", CreatedAt = now };
        CitationLink bothLink = new() { TreeId = treeA.Id, CitationId = linkCitation.Id, Position = 1, FactId = baptism.Id, RelationshipId = relationship.Id, CreatedAt = now };
        CitationLink neitherLink = new() { TreeId = treeA.Id, CitationId = linkCitation.Id, Position = 2, CreatedAt = now };
        foreach (CitationLink invalid in new[] { bothLink, neitherLink })
        {
            await using KapwaDbContext db = postgres.CreateDbContext();
            db.CitationLinks.Add(invalid);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CitationLinks.Add(factLink);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeB.Id;
            Assert.Empty(await db.CitationLinks.ToListAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Equal([factLink.Id], await db.CitationLinks.Select(l => l.Id).ToListAsync(ct));
            (await db.CitationLinks.SingleAsync(ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Empty(await db.CitationLinks.ToListAsync(ct));
            Assert.Equal([factLink.Id], await db.CitationLinks.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).Select(l => l.Id).ToListAsync(ct));
        }

        PersonName orphan = new() { TreeId = treeA.Id, PersonId = Guid.CreateVersion7(), NameAsWritten = "Nobody", Order = 1, CreatedAt = now };
        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.PersonNames.Add(orphan);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }
    }

    [Fact]
    public async Task Model_completion_rows_are_read_only_in_their_own_tree_and_external_ids_are_unique_while_live()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Tree[] trees = await SaveTreesAsync(["A", "B"], ct);
        Tree treeA = trees[0];
        Tree treeB = trees[1];
        Source source = new() { TreeId = treeA.Id, Title = "Source", CreatedAt = now };
        Citation citation = NewCitation(treeA, source, "5");
        Person person = NewPerson(treeA);
        PersonName name = new() { TreeId = treeA.Id, PersonId = person.Id, NameAsWritten = "Eleuterio", Order = 1, CreatedAt = now };
        Repository repository = new() { TreeId = treeA.Id, Name = "Archive", CreatedAt = now };
        Place parent = new() { TreeId = treeA.Id, Name = "Bohol", CreatedAt = now };
        Place place = new() { TreeId = treeA.Id, Name = "Maribojoc", ParentPlaceId = parent.Id, CreatedAt = now };
        NamePart part = new()
        {
            TreeId = treeA.Id,
            PersonNameId = name.Id,
            Position = 1,
            Type = Vocabulary.NamePartTypes[0],
            Value = "Eleuterio",
            CreatedAt = now,
        };
        ExternalId externalId = NewExternalId(treeA, "L1", now);
        MediaItem media = new()
        {
            TreeId = treeA.Id,
            CitationId = citation.Id,
            ContentType = "image/jpeg",
            ByteSize = 3_000_000_000L,
            Sha256 = new string('a', 64),
            Caption = "Page",
            CreatedAt = now,
        };

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Sources.Add(source);
            db.Persons.Add(person);
            db.Repositories.Add(repository);
            db.Places.Add(parent);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Citations.Add(citation);
            db.PersonNames.Add(name);
            db.Places.Add(place);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.NameParts.Add(part);
            db.ExternalIds.Add(externalId);
            db.Media.Add(media);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Equal(1, await db.Repositories.CountAsync(ct));
            Assert.Equal(2, await db.Places.CountAsync(ct));
            Assert.Equal(1, await db.NameParts.CountAsync(ct));
            Assert.Equal(1, await db.ExternalIds.CountAsync(ct));
            Assert.Equal(1, await db.Media.CountAsync(ct));
            Assert.Equal(3_000_000_000L, (await db.Media.SingleAsync(ct)).ByteSize);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeB.Id;
            Assert.Equal(0, await db.Repositories.CountAsync(ct));
            Assert.Equal(0, await db.Places.CountAsync(ct));
            Assert.Equal(0, await db.NameParts.CountAsync(ct));
            Assert.Equal(0, await db.ExternalIds.CountAsync(ct));
            Assert.Equal(0, await db.Media.CountAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            (await db.Repositories.SingleAsync(ct)).DeletedAt = now;
            (await db.Places.SingleAsync(p => p.Id == place.Id, ct)).DeletedAt = now;
            (await db.NameParts.SingleAsync(ct)).DeletedAt = now;
            (await db.Media.SingleAsync(ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Equal(0, await db.Repositories.CountAsync(ct));
            Assert.Equal([parent.Id], await db.Places.Select(p => p.Id).ToListAsync(ct));
            Assert.Equal(0, await db.NameParts.CountAsync(ct));
            Assert.Equal(0, await db.Media.CountAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.ExternalIds.Add(NewExternalId(treeA, "L1", now));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.ExternalIds.Add(NewExternalId(treeB, "L1", now));
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            (await db.ExternalIds.SingleAsync(ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.ExternalIds.Add(NewExternalId(treeA, "L1", now));
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.CurrentTreeId = treeA.Id;
            Assert.Equal(1, await db.ExternalIds.CountAsync(ct));
        }

        foreach (Guid id in new[] { repository.Id, place.Id, part.Id, externalId.Id, media.Id })
        {
            Assert.Equal(7, id.Version);
        }
    }

    [Fact]
    public async Task A_user_holds_external_logins_and_one_login_belongs_to_one_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        UserService users = scope.ServiceProvider.GetRequiredService<UserService>();

        User first = await users.CreateAsync($"login-a-{id}", ct);
        User second = await users.CreateAsync($"login-b-{id}", ct);

        Assert.Equal(7, first.Id.Version);
        Assert.Equal(7, second.Id.Version);
        Assert.Equal(first.UserName!.ToUpperInvariant(), first.NormalizedUserName);
        Assert.Equal(second.UserName!.ToUpperInvariant(), second.NormalizedUserName);

        string subject = $"subject-{id}";
        db.Set<IdentityUserLogin<Guid>>().Add(new() { LoginProvider = "oidc", ProviderKey = subject, ProviderDisplayName = null, UserId = first.Id });
        await db.SaveChangesAsync(ct);

        await using KapwaDbContext reader = postgres.CreateDbContext();
        IdentityUserLogin<Guid> found = await reader.Set<IdentityUserLogin<Guid>>()
            .SingleAsync(l => l.LoginProvider == "oidc" && l.ProviderKey == subject, ct);
        Assert.Equal(first.Id, found.UserId);

        await using KapwaDbContext duplicate = postgres.CreateDbContext();
        duplicate.Set<IdentityUserLogin<Guid>>().Add(new() { LoginProvider = "oidc", ProviderKey = subject, UserId = second.Id });
        await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync(ct));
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
                "AspNetUserClaims",
                "AspNetUserLogins",
                "AspNetUserTokens",
                "AuditEntries",
                "CitationLinks",
                "Citations",
                "ClaimParticipants",
                "Claims",
                "EntryNames",
                "ExternalIds",
                "FactParticipants",
                "Facts",
                "IdempotencyRecords",
                "IdentityLinks",
                "Media",
                "NameParts",
                "PersonNames",
                "Persons",
                "Places",
                "RecordPersons",
                "Relationships",
                "Repositories",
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

    private static ExternalId NewExternalId(Tree tree, string value, DateTimeOffset now) =>
        new()
        {
            TreeId = tree.Id,
            RecordType = "citation",
            RecordId = Guid.CreateVersion7(),
            System = Vocabulary.ExternalIdSystems[0],
            Value = value,
            CreatedAt = now,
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