using Kapwa.Core;
using Kapwa.Core.Evidence;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

using FactRow = Kapwa.Core.Model.Fact;

namespace Kapwa.Tests;

public class SchemaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Users_are_stored_with_version_7_uuid_keys()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        User user = new() { UserName = $"user-{Guid.NewGuid()}", CreatedAt = DateTimeOffset.UtcNow };

        await using (KapwaDbContext db = postgres.CreateDbContext())
        {
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
        }

        Assert.Equal(7, user.Id.Version);

        TestDb testDb = new(postgres.ConnectionString);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Users" WHERE "Id" = @id""", ct, ("id", user.Id)));
        Assert.Equal(
            1,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_name = 'Users' AND column_name = 'Id' AND data_type = 'uuid'
                """,
                ct));
    }

    [Fact]
    public async Task The_first_migration_creates_the_initial_schema()
    {
        await using KapwaDbContext db = postgres.CreateDbContext();
        Assert.EndsWith("_Initial", db.Database.GetMigrations().First());
    }

    [Fact]
    public async Task Holdings_and_repositories_each_have_a_nullable_url_column()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);

        Assert.Equal(
            2,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name IN ('Holdings', 'Repositories')
                  AND column_name = 'Url' AND is_nullable = 'YES'
                """,
                ct));
    }

    [Fact]
    public async Task Facts_and_relationships_each_have_a_nullable_notes_column()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);

        Assert.Equal(
            2,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name IN ('Facts', 'Relationships')
                  AND column_name = 'Notes' AND is_nullable = 'YES'
                """,
                ct));
    }

    [Fact]
    public async Task Citations_and_sources_each_have_the_columns_of_a_date()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);

        Assert.Equal(
            8,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name IN ('Citations', 'Sources')
                  AND column_name IN ('Date', 'SortDate', 'SortDateEnd', 'DateQualifier')
                  AND is_nullable = 'YES'
                """,
                ct));
        Assert.Equal(
            2,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name IN ('Citations', 'Sources')
                  AND column_name = 'Calendar' AND column_default LIKE '%gregorian%'
                """,
                ct));
    }

    [Fact]
    public async Task A_citation_lists_a_holding_once_while_live()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Source source = new() { Title = "Source A", CreatedAt = now };
        Citation citation = NewCitation(source, "5");
        Repository archive = new() { Name = "Archive A", CreatedAt = now };
        Repository parish = new() { Name = "Parish B", CreatedAt = now };
        Holding archiveHolding = new() { SourceId = source.Id, RepositoryId = archive.Id, CreatedAt = now };
        Holding parishHolding = new() { SourceId = source.Id, RepositoryId = parish.Id, CreatedAt = now };

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Sources.Add(source);
            db.Citations.Add(citation);
            db.Repositories.AddRange(archive, parish);
            db.Holdings.AddRange(archiveHolding, parishHolding);
            await db.SaveChangesAsync(ct);
        }

        CitationHolding first = new() { CitationId = citation.Id, HoldingId = archiveHolding.Id, Locator = "image 3", CreatedAt = now };
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationHoldings.Add(first);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationHoldings.Add(new() { CitationId = citation.Id, HoldingId = archiveHolding.Id, CreatedAt = now });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            (await db.CitationHoldings.SingleAsync(h => h.Id == first.Id, ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationHoldings.Add(new() { CitationId = citation.Id, HoldingId = archiveHolding.Id, CreatedAt = now });
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationHoldings.Add(new() { CitationId = citation.Id, HoldingId = parishHolding.Id, Url = "https://parish.example/5", CreatedAt = now });
            await db.SaveChangesAsync(ct);
            Assert.Equal(2, await db.CitationHoldings.CountAsync(ct));
        }
    }

    [Fact]
    public async Task Evidence_rows_are_read_only_while_live()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Source sourceA = new() { Title = "Source A", CreatedAt = now };
        Citation first = NewCitation(sourceA, "5");

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Sources.Add(sourceA);
            db.Citations.Add(first);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Equal([sourceA.Id], await db.Sources.Select(s => s.Id).ToListAsync(ct));
        }


        TestDb testDb = new(database.ConnectionString);
        CitationName name = new() { CitationId = first.Id, Position = 0, NameAsWritten = "Pedro", CreatedAt = now };
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationNames.Add(name);
            await db.SaveChangesAsync(ct);
        }


        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Equal([name.Id], await db.CitationNames.Select(n => n.Id).ToListAsync(ct));
            (await db.CitationNames.SingleAsync(ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Empty(await db.CitationNames.ToListAsync(ct));
            Assert.Equal([name.Id], await db.CitationNames.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).Select(n => n.Id).ToListAsync(ct));
        }

        Citation other = NewCitation(sourceA, "6");
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Citations.Add(other);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Citation tracked = await db.Citations.SingleAsync(c => c.Id == first.Id, ct);
            tracked.DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Equal([other.Id], await db.Citations.Select(c => c.Id).ToListAsync(ct));
            Assert.Contains(
                first.Id,
                await db.Citations.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).Select(c => c.Id).ToListAsync(ct));
        }

        Citation replacement = NewCitation(sourceA, "5");
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Citations.Add(replacement);
            await db.SaveChangesAsync(ct);
        }

        foreach (Guid id in new[] { sourceA.Id, first.Id, other.Id, replacement.Id })
        {
            Assert.Equal(7, id.Version);
        }

        Assert.All([sourceA.Version, first.Version, other.Version, replacement.Version], v => Assert.Equal(1, v));
    }

    [Fact]
    public async Task Person_fact_and_relationship_rows_are_read_only_while_live()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Person child = NewPerson();
        Person parent = NewPerson();
        PersonName name = new() { PersonId = child.Id, NameAsWritten = "Eleuterio", Order = 1, CreatedAt = now };
        FactRow baptism = new() { Type = Vocabulary.Baptism, CreatedAt = now };
        FactParticipant participant = new()
        {
            FactId = baptism.Id,
            PersonId = child.Id,
            Role = Vocabulary.Child,
            CreatedAt = now,
        };
        Relationship relationship = new()
        {
            FromPersonId = parent.Id,
            ToPersonId = child.Id,
            RelationshipType = Vocabulary.Birth,
            CreatedAt = now,
        };

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Persons.AddRange(child, parent);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.PersonNames.Add(name);
            db.Facts.Add(baptism);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.FactParticipants.Add(participant);
            db.Relationships.Add(relationship);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Equal(2, await db.Persons.CountAsync(ct));
            Assert.Equal(1, await db.PersonNames.CountAsync(ct));
            Assert.Equal(1, await db.Facts.CountAsync(ct));
            Assert.Equal(1, await db.FactParticipants.CountAsync(ct));
            Assert.Equal(1, await db.Relationships.CountAsync(ct));
        }


        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Relationship tracked = await db.Relationships.SingleAsync(r => r.Id == relationship.Id, ct);
            tracked.DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Equal(0, await db.Relationships.CountAsync(ct));
        }

        Source linkSource = new() { Title = "Register", CreatedAt = now };
        Citation linkCitation = NewCitation(linkSource, "9");
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Sources.Add(linkSource);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Citations.Add(linkCitation);
            await db.SaveChangesAsync(ct);
        }

        CitationLink factLink = new() { CitationId = linkCitation.Id, Position = 0, FactId = baptism.Id, CreatedAt = now };
        CitationLink bothLink = new() { CitationId = linkCitation.Id, Position = 1, FactId = baptism.Id, RelationshipId = relationship.Id, CreatedAt = now };
        CitationLink neitherLink = new() { CitationId = linkCitation.Id, Position = 2, CreatedAt = now };
        foreach (CitationLink invalid in new[] { bothLink, neitherLink })
        {
            await using KapwaDbContext db = database.CreateDbContext();
            db.CitationLinks.Add(invalid);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationLinks.Add(factLink);
            await db.SaveChangesAsync(ct);
        }


        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Equal([factLink.Id], await db.CitationLinks.Select(l => l.Id).ToListAsync(ct));
            (await db.CitationLinks.SingleAsync(ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Empty(await db.CitationLinks.ToListAsync(ct));
            Assert.Equal([factLink.Id], await db.CitationLinks.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).Select(l => l.Id).ToListAsync(ct));
        }

        PersonName orphan = new() { PersonId = Guid.CreateVersion7(), NameAsWritten = "Nobody", Order = 1, CreatedAt = now };
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.PersonNames.Add(orphan);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }
    }

    [Fact]
    public async Task Model_completion_rows_are_read_only_while_live_and_external_ids_are_unique_while_live()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Source source = new() { Title = "Source", CreatedAt = now };
        Citation citation = NewCitation(source, "5");
        Person person = NewPerson();
        PersonName name = new() { PersonId = person.Id, NameAsWritten = "Eleuterio", Order = 1, CreatedAt = now };
        Repository repository = new() { Name = "Archive", CreatedAt = now };
        Holding holding = new() { SourceId = source.Id, RepositoryId = repository.Id, CreatedAt = now };
        CitationHolding copy = new() { CitationId = citation.Id, HoldingId = holding.Id, CreatedAt = now };
        Place parent = new() { Name = "Bohol", CreatedAt = now };
        Place place = new() { Name = "Maribojoc", ParentPlaceId = parent.Id, CreatedAt = now };
        NamePart part = new()
        {
            PersonNameId = name.Id,
            Position = 1,
            Type = Vocabulary.NamePartTypes[0],
            Value = "Eleuterio",
            CreatedAt = now,
        };
        ExternalId externalId = NewExternalId(person.Id, "L1", now);
        CitationImage media = new()
        {
            CitationId = citation.Id,
            CitationHoldingId = copy.Id,
            ContentType = "image/jpeg",
            ByteSize = 3_000_000_000L,
            Sha256 = new string('a', 64),
            Name = "Page",
            CreatedAt = now,
        };

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Sources.Add(source);
            db.Persons.Add(person);
            db.Repositories.Add(repository);
            db.Places.Add(parent);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Citations.Add(citation);
            db.Holdings.Add(holding);
            db.PersonNames.Add(name);
            db.Places.Add(place);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationHoldings.Add(copy);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.NameParts.Add(part);
            db.ExternalIds.Add(externalId);
            db.CitationImages.Add(media);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Equal(1, await db.Repositories.CountAsync(ct));
            Assert.Equal(2, await db.Places.CountAsync(ct));
            Assert.Equal(1, await db.NameParts.CountAsync(ct));
            Assert.Equal(1, await db.ExternalIds.CountAsync(ct));
            Assert.Equal(1, await db.CitationImages.CountAsync(ct));
            Assert.Equal(3_000_000_000L, (await db.CitationImages.SingleAsync(ct)).ByteSize);
        }


        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Repositories.Add(new Repository { Name = "Archive", CreatedAt = now });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            (await db.Repositories.SingleAsync(ct)).DeletedAt = now;
            (await db.Places.SingleAsync(p => p.Id == place.Id, ct)).DeletedAt = now;
            (await db.NameParts.SingleAsync(ct)).DeletedAt = now;
            (await db.CitationImages.SingleAsync(ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Assert.Equal(0, await db.Repositories.CountAsync(ct));
            Assert.Equal([parent.Id], await db.Places.Select(p => p.Id).ToListAsync(ct));
            Assert.Equal(0, await db.NameParts.CountAsync(ct));
            Assert.Equal(0, await db.CitationImages.CountAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.ExternalIds.Add(NewExternalId(person.Id, "L1", now));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }


        await using (KapwaDbContext db = database.CreateDbContext())
        {
            (await db.ExternalIds.SingleAsync(ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.ExternalIds.Add(NewExternalId(person.Id, "L1", now));
            db.Repositories.Add(new Repository { Name = "Archive", CreatedAt = now });
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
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
    public async Task The_audit_table_is_indexed_by_record()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);
        List<string> definitions = await testDb.QueryStringsAsync(
            "SELECT indexdef FROM pg_indexes WHERE tablename = 'AuditEntries'",
            ct);
        Assert.Contains(
            definitions,
            d => d.IndexOf("\"RecordType\"", StringComparison.Ordinal) is int t and >= 0
                && d.IndexOf("\"RecordId\"", StringComparison.Ordinal) > t);
    }

    [Fact]
    public async Task Holdings_join_sources_to_repositories()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);

        async Task<List<string>> ColumnsAsync(string table) => await testDb.QueryStringsAsync(
            $"SELECT column_name FROM information_schema.columns WHERE table_name = '{table}'", ct);

        List<string> holdings = await ColumnsAsync("Holdings");
        Assert.Contains("SourceId", holdings);
        Assert.Contains("RepositoryId", holdings);
        Assert.Contains("Note", holdings);
        Assert.Contains("Notes", await ColumnsAsync("Repositories"));
    }

    [Fact]
    public async Task Couples_become_marriage_facts_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid[] people = Enumerable.Range(0, 18).Select(_ => Guid.CreateVersion7()).ToArray();
        (Guid a, Guid b, Guid c, Guid d, Guid e, Guid f, Guid g, Guid h, Guid i, Guid j) =
            (people[0], people[1], people[2], people[3], people[4], people[5], people[6], people[7], people[8], people[9]);
        (Guid k, Guid l, Guid m, Guid n, Guid o, Guid q) = (people[10], people[11], people[12], people[13], people[14], people[15]);
        (Guid r, Guid s) = (people[16], people[17]);
        Guid source = Guid.CreateVersion7();
        Guid citationX = Guid.CreateVersion7();
        Guid citationY = Guid.CreateVersion7();
        Guid citationW = Guid.CreateVersion7();
        Guid citationZ = Guid.CreateVersion7();
        Guid marriageAb = Guid.CreateVersion7();
        Guid marriageRsFirst = Guid.CreateVersion7();
        Guid marriageRsSecond = Guid.CreateVersion7();
        Guid otherFact1 = Guid.CreateVersion7();
        Guid otherFact2 = Guid.CreateVersion7();
        Guid coupleAb = Guid.CreateVersion7();
        Guid coupleCd = Guid.CreateVersion7();
        Guid coupleEf = Guid.CreateVersion7();
        Guid coupleGh = Guid.CreateVersion7();
        Guid coupleIj = Guid.CreateVersion7();
        Guid coupleJi = Guid.CreateVersion7();
        Guid coupleRs = Guid.CreateVersion7();
        Guid parentChild1 = Guid.CreateVersion7();
        Guid parentChild2 = Guid.CreateVersion7();
        Guid parentChild3 = Guid.CreateVersion7();
        Guid parentChild4 = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261205071537_AddFactAndRelationshipNotes", ct);
        }

        string Person(Guid id) => $"""INSERT INTO "Persons" ("Id", "Sex", "LivingStatus", "CreatedAt") VALUES ('{id}', 'unknown', 'unknown', now());""";
        string Relationship(Guid id, Guid from, Guid to, string kind, bool deleted = false) =>
            $"""INSERT INTO "Relationships" ("Id", "FromPersonId", "ToPersonId", "Kind", "RelationshipType", "Order", "CreatedAt", "DeletedAt") VALUES ('{id}', '{from}', '{to}', '{kind}', 'unknown', 0, now(), {(deleted ? "now()" : "NULL")});""";
        string Fact(Guid id, string type, int order = 0) => $"""INSERT INTO "Facts" ("Id", "Type", "Calendar", "Order", "CreatedAt") VALUES ('{id}', '{type}', 'gregorian', {order}, now());""";
        string FactLink(Guid citation, int position, Guid fact, string? quote = null) =>
            $"""INSERT INTO "CitationLinks" ("Id", "CitationId", "Position", "FactId", "Quote", "CreatedTarget", "CreatedAt") VALUES ('{Guid.CreateVersion7()}', '{citation}', {position}, '{fact}', {(quote is null ? "NULL" : $"'{quote}'")}, false, now());""";
        string RelationshipLink(Guid citation, int position, Guid relationship, string? quote = null) =>
            $"""INSERT INTO "CitationLinks" ("Id", "CitationId", "Position", "RelationshipId", "Quote", "CreatedTarget", "CreatedAt") VALUES ('{Guid.CreateVersion7()}', '{citation}', {position}, '{relationship}', {(quote is null ? "NULL" : $"'{quote}'")}, false, now());""";

        string sql = string.Join(
            "\n",
            people.Select(Person)
                .Append($"""INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES ('{source}', 'Marriages', 'marriages', now());""")
                .Concat(new[] { citationX, citationY, citationW, citationZ }.Select(id =>
                    $"""INSERT INTO "Citations" ("Id", "SourceId", "EntryNumber", "CreatedAt") VALUES ('{id}', '{source}', '1', now());"""))
                .Append(Fact(marriageAb, "marriage"))
                .Append(Fact(otherFact1, "baptism"))
                .Append(Fact(otherFact2, "baptism"))
                .Append(Fact(marriageRsFirst, "marriage"))
                .Append(Fact(marriageRsSecond, "marriage", order: 1))
                .Concat(new[] { marriageRsFirst, marriageRsSecond }.SelectMany(fact => new[] { r, s }.Select(person =>
                    $"""INSERT INTO "FactParticipants" ("Id", "FactId", "PersonId", "Role", "CreatedAt") VALUES ('{Guid.CreateVersion7()}', '{fact}', '{person}', 'spouse', now());""")))
                .Concat(new[] { a, b }.Select(person =>
                    $"""INSERT INTO "FactParticipants" ("Id", "FactId", "PersonId", "Role", "CreatedAt") VALUES ('{Guid.CreateVersion7()}', '{marriageAb}', '{person}', 'spouse', now());"""))
                .Append(Relationship(coupleAb, a, b, "couple"))
                .Append(Relationship(coupleCd, c, d, "couple"))
                .Append(Relationship(coupleEf, e, f, "couple"))
                .Append(Relationship(coupleGh, g, h, "couple", deleted: true))
                .Append(Relationship(coupleIj, i, j, "couple"))
                .Append(Relationship(coupleJi, j, i, "couple"))
                .Append(Relationship(coupleRs, r, s, "couple"))
                .Append(Relationship(parentChild1, k, l, "parent_child"))
                .Append(Relationship(parentChild2, k, m, "parent_child"))
                .Append(Relationship(parentChild3, n, o, "parent_child"))
                .Append(Relationship(parentChild4, n, q, "parent_child"))
                .Append(FactLink(citationX, 0, marriageAb))
                .Append(RelationshipLink(citationX, 0, coupleAb))
                .Append(RelationshipLink(citationX, 1, parentChild1))
                .Append(RelationshipLink(citationX, 2, parentChild2))
                .Append(FactLink(citationY, 0, otherFact1))
                .Append(FactLink(citationY, 1, otherFact2))
                .Append(RelationshipLink(citationY, 0, coupleEf, "q"))
                .Append(RelationshipLink(citationY, 1, coupleGh))
                .Append(RelationshipLink(citationW, 0, coupleIj, "w0"))
                .Append(RelationshipLink(citationW, 1, parentChild3))
                .Append(RelationshipLink(citationW, 2, coupleJi, "w2"))
                .Append(RelationshipLink(citationW, 3, parentChild4))
                .Append(FactLink(citationZ, 0, marriageRsSecond))
                .Append(RelationshipLink(citationZ, 0, coupleRs, "z")));
        await testDb.ExecuteAsync(sql, ct);

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261205154702_DropCoupleRelationships", ct);
        }

        string SharedMarriage(Guid first, Guid second) =>
            $"""
            SELECT f."Id" FROM "Facts" f
            WHERE f."Type" = 'marriage' AND f."DeletedAt" IS NULL
              AND EXISTS (SELECT 1 FROM "FactParticipants" p WHERE p."FactId" = f."Id" AND p."DeletedAt" IS NULL AND p."PersonId" = '{first}')
              AND EXISTS (SELECT 1 FROM "FactParticipants" p WHERE p."FactId" = f."Id" AND p."DeletedAt" IS NULL AND p."PersonId" = '{second}')
            """;

        Assert.Empty(await testDb.QueryStringsAsync("""SELECT column_name FROM information_schema.columns WHERE table_name = 'Relationships' AND column_name = 'Kind'""", ct));
        Assert.Equal(4, await testDb.CountAsync("""SELECT count(*) FROM "Relationships" """, ct));

        Assert.Equal(1, await testDb.CountAsync($"SELECT count(*) FROM ({SharedMarriage(a, b)}) shared", ct));
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "CitationLinks" WHERE "CitationId" = '{citationX}' AND "FactId" IN ({SharedMarriage(a, b)})""", ct));
        Assert.Equal(
            new List<string> { parentChild1.ToString(), parentChild2.ToString() },
            await testDb.QueryStringsAsync($"""SELECT "RelationshipId"::text FROM "CitationLinks" WHERE "CitationId" = '{citationX}' AND "RelationshipId" IS NOT NULL ORDER BY "Position" """, ct));
        Assert.Equal(
            new List<string> { "0", "1" },
            await testDb.QueryStringsAsync($"""SELECT "Position"::text FROM "CitationLinks" WHERE "CitationId" = '{citationX}' AND "RelationshipId" IS NOT NULL ORDER BY "Position" """, ct));

        Assert.Equal(1, await testDb.CountAsync($"SELECT count(*) FROM ({SharedMarriage(c, d)}) shared", ct));
        Assert.Equal(
            1,
            await testDb.CountAsync(
                $"""
                SELECT count(*) FROM "Facts" f
                WHERE f."Id" IN ({SharedMarriage(c, d)}) AND f."Date" IS NULL AND f."DateAsWritten" IS NULL AND f."Value" IS NULL AND f."PlaceId" IS NULL
                  AND (SELECT count(*) FROM "FactParticipants" p WHERE p."FactId" = f."Id" AND p."Role" = 'spouse' AND p."DeletedAt" IS NULL) = 2
                """,
                ct));
        Assert.Equal(0, await testDb.CountAsync($"""SELECT count(*) FROM "CitationLinks" WHERE "FactId" IN ({SharedMarriage(c, d)})""", ct));

        Assert.Equal(1, await testDb.CountAsync($"SELECT count(*) FROM ({SharedMarriage(e, f)}) shared", ct));
        Assert.Equal(
            1,
            await testDb.CountAsync($"""SELECT count(*) FROM "CitationLinks" WHERE "FactId" IN ({SharedMarriage(e, f)})""", ct));
        Assert.Equal(
            1,
            await testDb.CountAsync(
                $"""SELECT count(*) FROM "CitationLinks" WHERE "FactId" IN ({SharedMarriage(e, f)}) AND "CitationId" = '{citationY}' AND "Position" = 2 AND "Quote" = 'q' AND "CreatedTarget" AND "DeletedAt" IS NULL""",
                ct));
        Assert.Equal(0, await testDb.CountAsync($"""SELECT count(*) FROM "CitationLinks" WHERE "CitationId" = '{citationY}' AND "RelationshipId" IS NOT NULL""", ct));

        Assert.Equal(0, await testDb.CountAsync($"""SELECT count(*) FROM "FactParticipants" WHERE "PersonId" IN ('{g}', '{h}')""", ct));

        Assert.Equal(1, await testDb.CountAsync($"SELECT count(*) FROM ({SharedMarriage(i, j)}) shared", ct));
        Assert.Equal(
            1,
            await testDb.CountAsync($"""SELECT count(*) FROM "CitationLinks" WHERE "CitationId" = '{citationW}' AND "FactId" IN ({SharedMarriage(i, j)})""", ct));
        Assert.Equal(
            1,
            await testDb.CountAsync(
                $"""SELECT count(*) FROM "CitationLinks" WHERE "CitationId" = '{citationW}' AND "FactId" IN ({SharedMarriage(i, j)}) AND "Position" = 0 AND "Quote" = 'w0'""",
                ct));
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "CitationLinks" WHERE "Quote" = 'w2'""", ct));
        Assert.Equal(
            new List<string> { parentChild3 + "/0", parentChild4 + "/1" },
            await testDb.QueryStringsAsync($"""SELECT "RelationshipId"::text || '/' || "Position"::text FROM "CitationLinks" WHERE "CitationId" = '{citationW}' AND "RelationshipId" IS NOT NULL ORDER BY "Position" """, ct));

        // A citation that already cites a marriage fact of the pair, though not the one the couple's other links
        // go to, keeps that link alone: its couple link is removed and not moved to the other marriage fact.
        Assert.Equal(2, await testDb.CountAsync($"SELECT count(*) FROM ({SharedMarriage(r, s)}) shared", ct));
        Assert.Equal(
            new List<string> { marriageRsSecond.ToString() },
            await testDb.QueryStringsAsync($"""SELECT "FactId"::text FROM "CitationLinks" WHERE "CitationId" = '{citationZ}'""", ct));
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "CitationLinks" WHERE "Quote" = 'z'""", ct));
    }

    [Fact]
    public async Task State_dates_move_to_their_citations_and_repeated_states_merge_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid p = Guid.CreateVersion7();
        Guid q = Guid.CreateVersion7();
        Guid r = Guid.CreateVersion7();
        Guid s = Guid.CreateVersion7();
        Guid place = Guid.CreateVersion7();
        Guid source = Guid.CreateVersion7();
        Guid citationX = Guid.CreateVersion7();
        Guid citationY = Guid.CreateVersion7();
        Guid citationZ = Guid.CreateVersion7();
        Guid occupationX = Guid.CreateVersion7();
        Guid occupationY = Guid.CreateVersion7();
        Guid maritalStatusX = Guid.CreateVersion7();
        Guid baptismX = Guid.CreateVersion7();
        Guid residenceYQ = Guid.CreateVersion7();
        Guid residenceXS = Guid.CreateVersion7();
        Guid residenceYS = Guid.CreateVersion7();
        Guid residenceZQ = Guid.CreateVersion7();
        Guid occupationZR = Guid.CreateVersion7();
        Guid residenceZR = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261205163129_AddRecordDates", ct);
        }

        string Person(Guid id) => $"""INSERT INTO "Persons" ("Id", "Sex", "LivingStatus", "CreatedAt") VALUES ('{id}', 'unknown', 'unknown', now());""";
        string Citation(Guid id) => $"""INSERT INTO "Citations" ("Id", "SourceId", "EntryNumber", "CreatedAt") VALUES ('{id}', '{source}', '1', now());""";
        string Fact(Guid id, Guid person, string type, string? value, string date, int order, string? notes = null, bool withPlace = false) =>
            $"""
            INSERT INTO "Facts" ("Id", "Type", "Value", "Date", "SortDate", "DateQualifier", "Calendar", "PlaceId", "Notes", "Order", "CreatedAt")
            VALUES ('{id}', '{type}', {(value is null ? "NULL" : $"'{value}'")}, '{date}', {(date.Length == 10 ? $"'{date}'" : "NULL")}, {(date.Length == 10 ? "'exact'" : "NULL")}, 'gregorian', {(withPlace ? $"'{place}'" : "NULL")}, {(notes is null ? "NULL" : $"'{notes}'")}, {order}, now());
            INSERT INTO "FactParticipants" ("Id", "FactId", "PersonId", "Role", "CreatedAt") VALUES ('{Guid.CreateVersion7()}', '{id}', '{person}', 'subject', now());
            """;
        int position = 0;
        string Link(Guid citation, Guid fact, bool created) =>
            $"""INSERT INTO "CitationLinks" ("Id", "CitationId", "Position", "FactId", "CreatedTarget", "CreatedAt") VALUES ('{Guid.CreateVersion7()}', '{citation}', {position++}, '{fact}', {(created ? "true" : "false")}, now());""";

        string sql = string.Join(
            "\n",
            new[]
            {
                Person(p), Person(q), Person(r), Person(s),
                $"""INSERT INTO "Places" ("Id", "Name", "SearchText", "CreatedAt") VALUES ('{place}', 'Lucban', 'lucban', now());""",
                $"""INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES ('{source}', 'Registers', 'registers', now());""",
                Citation(citationX), Citation(citationY), Citation(citationZ),
                Fact(occupationX, p, "occupation", "Cura", "1914-11-17", 0, "a"),
                Fact(occupationY, p, "occupation", "Cura", "1917-10-14", 1, "b"),
                Fact(maritalStatusX, q, "marital_status", "single", "1914-11-17", 0),
                Fact(baptismX, p, "baptism", null, "1914-11-16", 0),
                Fact(residenceYQ, q, "residence", null, "1917-10-14", 0, withPlace: true),
                Fact(residenceXS, s, "residence", null, "1914-11-17", 0, withPlace: true),
                Fact(residenceYS, s, "residence", null, "1917-10-14", 1, "c", withPlace: true),
                Fact(residenceZQ, q, "residence", null, "1900", 1, withPlace: true),
                Fact(occupationZR, r, "occupation", "x", "1901", 0),
                Fact(residenceZR, r, "residence", null, "1899", 0),
                Link(citationX, occupationX, true), Link(citationX, maritalStatusX, true), Link(citationX, baptismX, true), Link(citationX, residenceXS, true),
                Link(citationY, occupationY, true), Link(citationY, residenceYQ, true), Link(citationY, residenceYS, true),
                Link(citationZ, residenceZQ, true), Link(citationZ, occupationZR, true), Link(citationZ, residenceZR, false),
            });
        await testDb.ExecuteAsync(sql, ct);

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261205163534_MoveStateDatesToCitations", ct);
        }

        Task<List<string>> CitationDate(Guid id) => testDb.QueryStringsAsync(
            $"""SELECT coalesce("Date", '-') || '/' || coalesce("SortDate"::text, '-') || '/' || coalesce("DateQualifier", '-') || '/' || "Calendar" FROM "Citations" WHERE "Id" = '{id}'""", ct);
        Task<List<string>> FactDate(Guid id) => testDb.QueryStringsAsync(
            $"""SELECT coalesce("Date", '-') || '/' || coalesce("SortDate"::text, '-') || '/' || coalesce("DateQualifier", '-') FROM "Facts" WHERE "Id" = '{id}'""", ct);

        Assert.Equal(["1914-11-17/1914-11-17/exact/gregorian"], await CitationDate(citationX));
        Assert.Equal(["1917-10-14/1917-10-14/exact/gregorian"], await CitationDate(citationY));
        Assert.Equal(["-/-/-/gregorian"], await CitationDate(citationZ));
        Assert.Equal(["1900/-/-"], await FactDate(residenceZQ));
        Assert.Equal(["1901/-/-"], await FactDate(occupationZR));
        Assert.Equal(["1899/-/-"], await FactDate(residenceZR));
        Assert.Equal(["1914-11-16/1914-11-16/exact"], await FactDate(baptismX));
        Assert.Equal(["-/-/-"], await FactDate(maritalStatusX));

        Assert.Equal(
            [occupationX.ToString()],
            await testDb.QueryStringsAsync($"""SELECT "Id"::text FROM "Facts" WHERE "Type" = 'occupation' AND "DeletedAt" IS NULL AND "Id" IN (SELECT "FactId" FROM "FactParticipants" WHERE "PersonId" = '{p}' AND "DeletedAt" IS NULL)""", ct));
        Assert.Equal(["-/a\n\nb"], await testDb.QueryStringsAsync($"""SELECT coalesce("Date", '-') || '/' || "Notes" FROM "Facts" WHERE "Id" = '{occupationX}'""", ct));
        Assert.Equal(
            [$"{citationX}/true", $"{citationY}/false"],
            await testDb.QueryStringsAsync($"""SELECT "CitationId"::text || '/' || "CreatedTarget"::text FROM "CitationLinks" WHERE "FactId" = '{occupationX}' AND "DeletedAt" IS NULL ORDER BY "CreatedTarget" DESC """, ct));
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "Facts" WHERE "Id" = '{occupationY}' AND "DeletedAt" IS NOT NULL""", ct));
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "FactParticipants" WHERE "FactId" = '{occupationY}' AND "DeletedAt" IS NOT NULL""", ct));
        Assert.Equal(0, await testDb.CountAsync($"""SELECT count(*) FROM "CitationLinks" WHERE "FactId" = '{occupationY}'""", ct));

        Assert.Equal(
            [residenceXS.ToString()],
            await testDb.QueryStringsAsync($"""SELECT "Id"::text FROM "Facts" WHERE "Type" = 'residence' AND "DeletedAt" IS NULL AND "Id" IN (SELECT "FactId" FROM "FactParticipants" WHERE "PersonId" = '{s}' AND "DeletedAt" IS NULL)""", ct));
        Assert.Equal(["c"], await testDb.QueryStringsAsync($"""SELECT "Notes" FROM "Facts" WHERE "Id" = '{residenceXS}'""", ct));
        Assert.Equal(2, await testDb.CountAsync($"""SELECT count(*) FROM "CitationLinks" WHERE "FactId" = '{residenceXS}' AND "DeletedAt" IS NULL""", ct));

        Assert.Equal(["-/-/-"], await FactDate(residenceYQ));
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "Facts" WHERE "Id" = '{residenceYQ}' AND "DeletedAt" IS NULL""", ct));
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "Facts" WHERE "Id" = '{residenceZQ}' AND "DeletedAt" IS NULL""", ct));
    }

    [Fact]
    public async Task Quotes_and_a_fact_s_words_as_written_move_into_the_notes_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid source = Guid.CreateVersion7();
        Guid early = Guid.CreateVersion7();
        Guid late = Guid.CreateVersion7();
        Guid gone = Guid.CreateVersion7();
        Guid child = Guid.CreateVersion7();
        Guid parent = Guid.CreateVersion7();
        Guid baptism = Guid.CreateVersion7();
        Guid birth = Guid.CreateVersion7();
        Guid plain = Guid.CreateVersion7();
        Guid relationship = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261205163534_MoveStateDatesToCitations", ct);
        }

        string Person(Guid id) => $"""INSERT INTO "Persons" ("Id", "Sex", "LivingStatus", "CreatedAt") VALUES ('{id}', 'unknown', 'unknown', now());""";
        string Citation(Guid id, string entry, string? sortDate) =>
            $"""INSERT INTO "Citations" ("Id", "SourceId", "EntryNumber", "SortDate", "CreatedAt") VALUES ('{id}', '{source}', {(entry == "" ? "NULL" : $"'{entry}'")}, {(sortDate is null ? "NULL" : $"'{sortDate}'")}, now());""";
        string Fact(Guid id, string? dateAsWritten, string? placeAsWritten, string? notes) =>
            $"""INSERT INTO "Facts" ("Id", "Type", "DateAsWritten", "PlaceAsWritten", "Notes", "Calendar", "Order", "CreatedAt") VALUES ('{id}', 'birth', {Text(dateAsWritten)}, {Text(placeAsWritten)}, {Text(notes)}, 'gregorian', 0, now());""";
        int position = 0;
        string Link(Guid citation, Guid? fact, Guid? relationship, string? quote, string? note, bool deleted = false) =>
            $"""INSERT INTO "CitationLinks" ("Id", "CitationId", "Position", "FactId", "RelationshipId", "Quote", "Note", "CreatedTarget", "CreatedAt", "DeletedAt") VALUES ('{Guid.CreateVersion7()}', '{citation}', {position++}, {Id(fact)}, {Id(relationship)}, {Text(quote)}, {Text(note)}, false, now(), {(deleted ? "now()" : "NULL")});""";
        static string Text(string? text) => text is null ? "NULL" : $"'{text}'";
        static string Id(Guid? id) => id is null ? "NULL" : $"'{id}'";

        string sql = string.Join(
            "\n",
            new[]
            {
                Person(child), Person(parent),
                $"""INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES ('{source}', 'Bautismos', 'bautismos', now());""",
                Citation(late, "12", "1920-01-01"), Citation(early, "", "1910-01-01"), Citation(gone, "3", null),
                Fact(baptism, "nueve de Octubre", "esta Iglesia", "reasoning"),
                Fact(birth, null, null, null),
                Fact(plain, null, null, "kept"),
                $"""INSERT INTO "Relationships" ("Id", "FromPersonId", "ToPersonId", "RelationshipType", "Status", "Order", "CreatedAt") VALUES ('{relationship}', '{parent}', '{child}', 'birth', 'challenged', 0, now());""",
                Link(late, baptism, null, "bautizó", "checked"),
                Link(early, baptism, null, null, "later copy"),
                Link(gone, baptism, null, "removed", null, deleted: true),
                Link(late, birth, null, "", null),
                Link(late, plain, null, null, null),
                Link(late, null, relationship, "hijo de", null),
            });
        await testDb.ExecuteAsync(sql, ct);

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(null, ct);
        }

        Task<List<string>> Notes(string table, Guid id) => testDb.QueryStringsAsync($"""SELECT coalesce("Notes", '-') FROM "{table}" WHERE "Id" = '{id}'""", ct);

        Assert.Equal(
            ["reasoning\n\nDate as written: nueve de Octubre\nPlace as written: esta Iglesia\nNote on Bautismos: later copy\nQuoted in Bautismos, no. 12: \"bautizó\" (checked)"],
            await Notes("Facts", baptism));
        Assert.Equal(["-"], await Notes("Facts", birth));
        Assert.Equal(["kept"], await Notes("Facts", plain));
        Assert.Equal(["Quoted in Bautismos, no. 12: \"hijo de\""], await Notes("Relationships", relationship));

        // The changed notes are audited as made in the browser, so loading the citation again leaves them.
        Assert.Equal(
            new[] { $"fact/{baptism}/2/migration", $"relationship/{relationship}/2/migration" }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync("""SELECT "RecordType" || '/' || "RecordId"::text || '/' || "VersionAfter"::text || '/' || "ClientId" FROM "AuditEntries" WHERE "OperationType" = 'Update' AND "RecordType" IN ('fact', 'relationship')""", ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(["2"], await testDb.QueryStringsAsync($"""SELECT "Version"::text FROM "Facts" WHERE "Id" = '{baptism}'""", ct));
        Assert.Equal(["1"], await testDb.QueryStringsAsync($"""SELECT "Version"::text FROM "Facts" WHERE "Id" = '{plain}'""", ct));
        Assert.Empty(await testDb.QueryStringsAsync(
            """SELECT column_name FROM information_schema.columns WHERE (table_name = 'CitationLinks' AND column_name IN ('Quote', 'Note')) OR (table_name = 'Facts' AND column_name IN ('DateAsWritten', 'PlaceAsWritten'))""",
            ct));
    }

    [Fact]
    public async Task A_citation_that_cites_a_fact_or_relationship_twice_keeps_one_link_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid source = Guid.CreateVersion7();
        Guid citation = Guid.CreateVersion7();
        Guid other = Guid.CreateVersion7();
        Guid child = Guid.CreateVersion7();
        Guid parent = Guid.CreateVersion7();
        Guid birth = Guid.CreateVersion7();
        Guid relationship = Guid.CreateVersion7();
        Guid first = Guid.CreateVersion7();
        Guid second = Guid.CreateVersion7();
        Guid gone = Guid.CreateVersion7();
        Guid elsewhere = Guid.CreateVersion7();
        Guid tie = Guid.CreateVersion7();
        Guid tieAgain = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261207154927_DropQuotesAndFactAsWritten", ct);
        }

        string Person(Guid id) => $"""INSERT INTO "Persons" ("Id", "Sex", "LivingStatus", "CreatedAt") VALUES ('{id}', 'unknown', 'unknown', now());""";
        string Citation(Guid id, string entry) => $"""INSERT INTO "Citations" ("Id", "SourceId", "EntryNumber", "CreatedAt") VALUES ('{id}', '{source}', '{entry}', now());""";
        string Link(Guid id, Guid of, int position, Guid? fact, Guid? relationship, bool deleted = false) =>
            $"""INSERT INTO "CitationLinks" ("Id", "CitationId", "Position", "FactId", "RelationshipId", "CreatedTarget", "CreatedAt", "DeletedAt") VALUES ('{id}', '{of}', {position}, {(fact is null ? "NULL" : $"'{fact}'")}, {(relationship is null ? "NULL" : $"'{relationship}'")}, false, now(), {(deleted ? "now()" : "NULL")});""";

        string sql = string.Join(
            "\n",
            new[]
            {
                Person(child), Person(parent),
                $"""INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES ('{source}', 'Bautismos', 'bautismos', now());""",
                Citation(citation, "1"), Citation(other, "2"),
                $"""INSERT INTO "Facts" ("Id", "Type", "Calendar", "Order", "CreatedAt") VALUES ('{birth}', 'birth', 'gregorian', 0, now());""",
                $"""INSERT INTO "Relationships" ("Id", "FromPersonId", "ToPersonId", "RelationshipType", "Status", "Order", "CreatedAt") VALUES ('{relationship}', '{parent}', '{child}', 'birth', 'proven', 0, now());""",
                Link(second, citation, 2, birth, null),
                Link(first, citation, 1, birth, null),
                Link(gone, citation, 0, birth, null, deleted: true),
                Link(elsewhere, other, 0, birth, null),
                Link(tie, citation, 0, null, relationship),
                Link(tieAgain, citation, 1, null, relationship),
            });
        await testDb.ExecuteAsync(sql, ct);

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261207160601_CiteEachConclusionOnce", ct);
        }

        Assert.Equal(
            new[] { first, elsewhere, tie }.Select(id => id.ToString()).Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync("""SELECT "Id"::text FROM "CitationLinks" WHERE "DeletedAt" IS NULL""", ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(3, await testDb.CountAsync("""SELECT count(*) FROM "CitationLinks" WHERE "DeletedAt" IS NOT NULL""", ct));
        await Assert.ThrowsAnyAsync<Exception>(() => testDb.ExecuteAsync(Link(Guid.CreateVersion7(), citation, 3, birth, null), ct));
    }

    [Fact]
    public async Task Citations_move_onto_their_place_in_the_source_and_a_familysearch_copy_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        // First database: no FamilySearch repository yet.
        string firstConnection = await postgres.CreateEmptyDatabaseAsync();
        TestDb firstDb = new(firstConnection);
        await using (KapwaDbContext db = new TestDatabase(firstConnection).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261208192221_DropCitationNaturalKey", ct);
        }

        Guid source1 = Guid.CreateVersion7();
        Guid full = Guid.CreateVersion7();
        Guid entryOnly = Guid.CreateVersion7();
        Guid deletedWithMedia = Guid.CreateVersion7();
        Guid liveWithDeletedMedia = Guid.CreateVersion7();
        Guid extId = Guid.CreateVersion7();
        Guid fullMedia = Guid.CreateVersion7();
        Guid deletedMedia = Guid.CreateVersion7();
        Guid liveCitationDeletedMedia = Guid.CreateVersion7();
        string sha1 = new('1', 64);
        string sha2 = new('2', 64);
        string sha3 = new('3', 64);

        await firstDb.ExecuteAsync(
            $"""
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt")
            VALUES ('{source1}', 'Marriages', 'marriages', now());

            INSERT INTO "Citations" ("Id", "SourceId", "Book", "Folio", "FolioSide", "EntryNumber", "Film", "ImageNumber", "Url", "AccessDate", "DateAsWritten", "Notes", "CreatedAt", "DeletedAt")
            VALUES
                ('{full}', '{source1}', '2', '153', 'verso', '85', '007768840', '263', 'https://www.familysearch.org/ark:/61903/3:1:IMG', '2026-12-01', 'diez y siete', 'Fees: P 3.50', now(), NULL),
                ('{entryOnly}', '{source1}', NULL, NULL, NULL, '4', NULL, NULL, NULL, NULL, NULL, NULL, now(), NULL),
                ('{deletedWithMedia}', '{source1}', NULL, NULL, NULL, NULL, '0099', NULL, NULL, NULL, NULL, NULL, now(), '2026-12-02 00:00:00+00'),
                ('{liveWithDeletedMedia}', '{source1}', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, now(), NULL);

            INSERT INTO "ExternalIds" ("Id", "RecordType", "RecordId", "System", "Value", "CreatedAt")
            VALUES ('{extId}', 'citation', '{full}', 'familysearch', '1:1:REC', now());

            INSERT INTO "Media" ("Id", "CitationId", "CitationHoldingId", "ContentType", "ByteSize", "Sha256", "CreatedAt", "DeletedAt")
            VALUES
                ('{fullMedia}', '{full}', NULL, 'image/jpeg', 100, '{sha1}', now(), NULL),
                ('{deletedMedia}', '{deletedWithMedia}', NULL, 'image/jpeg', 100, '{sha2}', now(), '2026-12-02 00:00:00+00'),
                ('{liveCitationDeletedMedia}', '{liveWithDeletedMedia}', NULL, 'image/jpeg', 100, '{sha3}', now(), '2026-12-03 00:00:00+00');
            """,
            ct);

        await using (KapwaDbContext db = new TestDatabase(firstConnection).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261211221039_DropIdempotencyRecords", ct);
        }

        Assert.Equal(["bk. 2, f. 153v, no. 85"], await firstDb.QueryStringsAsync($"""SELECT "Locator" FROM "Citations" WHERE "Id" = '{full}'""", ct));
        Assert.Equal(
            ["Fees: P 3.50\n\nLink: https://www.familysearch.org/ark:/61903/3:1:IMG\nAccessed: 2026-12-01\nDate as written: diez y siete"],
            await firstDb.QueryStringsAsync($"""SELECT "Notes" FROM "Citations" WHERE "Id" = '{full}'""", ct));
        Assert.Equal(["no. 4"], await firstDb.QueryStringsAsync($"""SELECT "Locator" FROM "Citations" WHERE "Id" = '{entryOnly}'""", ct));

        string fsRepoId = Assert.Single(await firstDb.QueryStringsAsync("""SELECT "Id"::text FROM "Repositories" WHERE "Name" = 'FamilySearch' AND "DeletedAt" IS NULL""", ct));
        string fsHoldingId = Assert.Single(await firstDb.QueryStringsAsync($"""SELECT "Id"::text FROM "Holdings" WHERE "SourceId" = '{source1}' AND "RepositoryId" = '{fsRepoId}' AND "DeletedAt" IS NULL""", ct));

        string fullCopyId = Assert.Single(await firstDb.QueryStringsAsync(
            $"""SELECT "Id"::text FROM "CitationHoldings" WHERE "CitationId" = '{full}' AND "HoldingId" = '{fsHoldingId}' AND "DeletedAt" IS NULL""", ct));
        Assert.Equal(
            ["film 007768840, image 263|https://www.familysearch.org/ark:/61903/1:1:REC"],
            await firstDb.QueryStringsAsync($"""SELECT coalesce("Locator", '-') || '|' || coalesce("Url", '-') FROM "CitationHoldings" WHERE "Id" = '{fullCopyId}'""", ct));
        Assert.Equal([fullCopyId], await firstDb.QueryStringsAsync($"""SELECT "CitationHoldingId"::text FROM "Media" WHERE "Id" = '{fullMedia}' AND "DeletedAt" IS NULL""", ct));
        Assert.Equal(1, await firstDb.CountAsync($"""SELECT count(*) FROM "ExternalIds" WHERE "Id" = '{extId}' AND "DeletedAt" IS NOT NULL""", ct));

        Assert.Equal(0, await firstDb.CountAsync($"""SELECT count(*) FROM "CitationHoldings" WHERE "CitationId" = '{entryOnly}'""", ct));

        string deletedCopyId = Assert.Single(await firstDb.QueryStringsAsync(
            $"""SELECT "Id"::text FROM "CitationHoldings" WHERE "CitationId" = '{deletedWithMedia}' AND "HoldingId" = '{fsHoldingId}' AND "DeletedAt" = '2026-12-02 00:00:00+00'""", ct));
        Assert.Equal(["film 0099"], await firstDb.QueryStringsAsync($"""SELECT "Locator" FROM "CitationHoldings" WHERE "Id" = '{deletedCopyId}'""", ct));
        Assert.Equal([deletedCopyId], await firstDb.QueryStringsAsync($"""SELECT "CitationHoldingId"::text FROM "Media" WHERE "Id" = '{deletedMedia}' AND "DeletedAt" IS NOT NULL""", ct));

        string liveCopyForDeletedMediaId = Assert.Single(await firstDb.QueryStringsAsync(
            $"""SELECT "Id"::text FROM "CitationHoldings" WHERE "CitationId" = '{liveWithDeletedMedia}' AND "HoldingId" = '{fsHoldingId}' AND "DeletedAt" IS NULL""", ct));
        Assert.Equal([liveCopyForDeletedMediaId], await firstDb.QueryStringsAsync($"""SELECT "CitationHoldingId"::text FROM "Media" WHERE "Id" = '{liveCitationDeletedMedia}' AND "DeletedAt" IS NOT NULL""", ct));

        // Audit table has a migration row for each citation, repository, holding, copy, media row and external ID written.
        List<string> audits = await firstDb.QueryStringsAsync(
            """SELECT "RecordType" || '/' || "RecordId"::text FROM "AuditEntries" WHERE "ClientId" = 'migration' ORDER BY "RecordType", "RecordId" """,
            ct);
        string[] expectedAudits =
        [
            $"citation/{full}",
            $"citation/{entryOnly}",
            $"repository/{fsRepoId}",
            $"holding/{fsHoldingId}",
            $"citation_holding/{fullCopyId}",
            $"citation_holding/{deletedCopyId}",
            $"citation_holding/{liveCopyForDeletedMediaId}",
            $"media/{fullMedia}",
            $"media/{deletedMedia}",
            $"media/{liveCitationDeletedMedia}",
            $"external_id/{extId}",
        ];
        Assert.Equal(expectedAudits.Order(StringComparer.Ordinal).ToList(), audits);

        // Second database: already has a live FamilySearch repository held by the source.
        string secondConnection = await postgres.CreateEmptyDatabaseAsync();
        TestDb secondDb = new(secondConnection);
        await using (KapwaDbContext db = new TestDatabase(secondConnection).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261208192221_DropCitationNaturalKey", ct);
        }

        Guid existingRepo = Guid.CreateVersion7();
        Guid source2 = Guid.CreateVersion7();
        Guid existingHolding = Guid.CreateVersion7();
        Guid folioAndUrl = Guid.CreateVersion7();
        Guid alreadyHasCopy = Guid.CreateVersion7();
        Guid existingCopy = Guid.CreateVersion7();
        Guid mediaOnCopy = Guid.CreateVersion7();
        Guid mediaUnlinked = Guid.CreateVersion7();
        Guid mediaDup = Guid.CreateVersion7();
        Guid oldExtId = Guid.CreateVersion7();
        string shaA = new('a', 64);
        string shaB = new('b', 64);

        await secondDb.ExecuteAsync(
            $"""
            INSERT INTO "Repositories" ("Id", "Name", "SearchText", "CreatedAt")
            VALUES ('{existingRepo}', 'FamilySearch', 'familysearch', now());
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt")
            VALUES ('{source2}', 'Baptisms', 'baptisms', now());
            INSERT INTO "Holdings" ("Id", "SourceId", "RepositoryId", "CreatedAt")
            VALUES ('{existingHolding}', '{source2}', '{existingRepo}', now());
            INSERT INTO "Citations" ("Id", "SourceId", "Folio", "Url", "Film", "ImageNumber", "CreatedAt")
            VALUES
                ('{folioAndUrl}', '{source2}', '9', 'https://www.familysearch.org/ark:/61903/3:1:ONLY', NULL, NULL, now()),
                ('{alreadyHasCopy}', '{source2}', NULL, 'https://www.familysearch.org/ark:/61903/3:1:OLDIMG', '7', '3', now());
            INSERT INTO "ExternalIds" ("Id", "RecordType", "RecordId", "System", "Value", "CreatedAt")
            VALUES ('{oldExtId}', 'citation', '{alreadyHasCopy}', 'familysearch', '1:1:OLDREC', now());
            INSERT INTO "CitationHoldings" ("Id", "CitationId", "HoldingId", "Locator", "Url", "CreatedAt")
            VALUES ('{existingCopy}', '{alreadyHasCopy}', '{existingHolding}', NULL, 'https://kept.example/1', now());
            INSERT INTO "Media" ("Id", "CitationId", "CitationHoldingId", "ContentType", "ByteSize", "Sha256", "CreatedAt")
            VALUES
                ('{mediaOnCopy}', '{alreadyHasCopy}', '{existingCopy}', 'image/jpeg', 100, '{shaA}', now()),
                ('{mediaUnlinked}', '{alreadyHasCopy}', NULL, 'image/jpeg', 100, '{shaB}', now()),
                ('{mediaDup}', '{alreadyHasCopy}', NULL, 'image/jpeg', 100, '{shaA}', now());
            """,
            ct);

        await using (KapwaDbContext db = new TestDatabase(secondConnection).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261211221039_DropIdempotencyRecords", ct);
        }

        Assert.Equal(1, await secondDb.CountAsync("""SELECT count(*) FROM "Repositories" WHERE "Name" = 'FamilySearch' AND "DeletedAt" IS NULL""", ct));
        Assert.Equal(1, await secondDb.CountAsync($"""SELECT count(*) FROM "Holdings" WHERE "SourceId" = '{source2}' AND "RepositoryId" = '{existingRepo}' AND "DeletedAt" IS NULL""", ct));

        Assert.Equal(["f. 9"], await secondDb.QueryStringsAsync($"""SELECT "Locator" FROM "Citations" WHERE "Id" = '{folioAndUrl}'""", ct));
        Assert.Equal(
            [$"{existingHolding}|-|https://www.familysearch.org/ark:/61903/3:1:ONLY"],
            await secondDb.QueryStringsAsync($"""SELECT "HoldingId"::text || '|' || coalesce("Locator", '-') || '|' || coalesce("Url", '-') FROM "CitationHoldings" WHERE "CitationId" = '{folioAndUrl}' AND "DeletedAt" IS NULL""", ct));

        Assert.Equal(1, await secondDb.CountAsync($"""SELECT count(*) FROM "CitationHoldings" WHERE "CitationId" = '{alreadyHasCopy}'""", ct));
        Assert.Equal(
            ["film 7, image 3|https://kept.example/1"],
            await secondDb.QueryStringsAsync($"""SELECT coalesce("Locator", '-') || '|' || coalesce("Url", '-') FROM "CitationHoldings" WHERE "Id" = '{existingCopy}'""", ct));
        Assert.Equal([existingCopy.ToString()], await secondDb.QueryStringsAsync($"""SELECT "CitationHoldingId"::text FROM "Media" WHERE "Id" = '{mediaOnCopy}' AND "DeletedAt" IS NULL""", ct));
        Assert.Equal([existingCopy.ToString()], await secondDb.QueryStringsAsync($"""SELECT "CitationHoldingId"::text FROM "Media" WHERE "Id" = '{mediaUnlinked}' AND "DeletedAt" IS NULL""", ct));
        Assert.Equal([existingCopy.ToString()], await secondDb.QueryStringsAsync($"""SELECT "CitationHoldingId"::text FROM "Media" WHERE "Id" = '{mediaDup}' AND "DeletedAt" IS NOT NULL""", ct));
        Assert.Equal(1, await secondDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "ClientId" = 'migration' AND "RecordType" = 'media' AND "RecordId" = '{mediaDup}'""", ct));
        Assert.Equal(
            ["Link: https://www.familysearch.org/ark:/61903/1:1:OLDREC\nLink: https://www.familysearch.org/ark:/61903/3:1:OLDIMG"],
            await secondDb.QueryStringsAsync($"""SELECT "Notes" FROM "Citations" WHERE "Id" = '{alreadyHasCopy}'""", ct));

        // Rolling the migration back on a non-empty Media table restores CitationId from CitationHoldings cleanly.
        await using (KapwaDbContext db = new TestDatabase(secondConnection).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261208192221_DropCitationNaturalKey", ct);
        }

        Assert.Equal(
            [alreadyHasCopy.ToString(), alreadyHasCopy.ToString(), alreadyHasCopy.ToString()],
            await secondDb.QueryStringsAsync($"""SELECT "CitationId"::text FROM "Media" ORDER BY "Id" """, ct));
    }

    [Fact]
    public async Task Citation_images_move_onto_their_citation_and_one_of_each_bytes_stays_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid repositoryA = Guid.CreateVersion7();
        Guid repositoryB = Guid.CreateVersion7();
        Guid source = Guid.CreateVersion7();
        Guid holdingA = Guid.CreateVersion7();
        Guid holdingB = Guid.CreateVersion7();
        Guid citation1 = Guid.CreateVersion7();
        Guid citation2 = Guid.CreateVersion7();
        Guid citation3 = Guid.CreateVersion7();
        Guid copy1 = Guid.CreateVersion7();
        Guid copy2 = Guid.CreateVersion7();
        Guid copyOfSecond = Guid.CreateVersion7();
        Guid copyRemoved = Guid.CreateVersion7();
        Guid olderA = Guid.CreateVersion7();
        Guid newerA = Guid.CreateVersion7();
        Guid imageB = Guid.CreateVersion7();
        Guid secondA = Guid.CreateVersion7();
        Guid imageC = Guid.CreateVersion7();
        Guid person = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261211221039_DropIdempotencyRecords", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Repositories" ("Id", "Name", "SearchText", "CreatedAt") VALUES (@repositoryA, 'Archive A', 'archive a', now()), (@repositoryB, 'Parish B', 'parish b', now());
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES (@source, 'Register', 'register', now());
            INSERT INTO "Holdings" ("Id", "SourceId", "RepositoryId", "CreatedAt") VALUES (@holdingA, @source, @repositoryA, now()), (@holdingB, @source, @repositoryB, now());
            INSERT INTO "Citations" ("Id", "SourceId", "CreatedAt") VALUES (@citation1, @source, now()), (@citation2, @source, now()), (@citation3, @source, now());
            INSERT INTO "CitationHoldings" ("Id", "CitationId", "HoldingId", "CreatedAt") VALUES (@copy1, @citation1, @holdingA, now()), (@copy2, @citation1, @holdingB, now()), (@copyOfSecond, @citation2, @holdingA, now());
            INSERT INTO "CitationHoldings" ("Id", "CitationId", "HoldingId", "CreatedAt", "DeletedAt") VALUES (@copyRemoved, @citation3, @holdingA, now(), now());
            INSERT INTO "Media" ("Id", "CitationHoldingId", "ContentType", "ByteSize", "Sha256", "SearchText", "CreatedAt") VALUES
                (@olderA, @copy1, 'image/png', 10, 'a', E'\n', now() - interval '2 days'),
                (@newerA, @copy2, 'image/png', 10, 'a', E'\n', now() - interval '1 day'),
                (@imageB, @copy2, 'image/png', 11, 'b', E'\n', now()),
                (@secondA, @copyOfSecond, 'image/png', 10, 'a', E'\n', now()),
                (@imageC, @copyRemoved, 'image/png', 12, 'c', E'\n', now());
            INSERT INTO "Persons" ("Id", "Sex", "LivingStatus", "PortraitMediaId", "CreatedAt") VALUES (@person, 'unknown', 'unknown', @newerA, now());
            """,
            ct,
            ("repositoryA", repositoryA),
            ("repositoryB", repositoryB),
            ("source", source),
            ("holdingA", holdingA),
            ("holdingB", holdingB),
            ("citation1", citation1),
            ("citation2", citation2),
            ("citation3", citation3),
            ("copy1", copy1),
            ("copy2", copy2),
            ("copyOfSecond", copyOfSecond),
            ("copyRemoved", copyRemoved),
            ("olderA", olderA),
            ("newerA", newerA),
            ("imageB", imageB),
            ("secondA", secondA),
            ("imageC", imageC),
            ("person", person));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261212163723_MoveImagesOntoCitations", ct);
        }

        Assert.Equal(
            new[]
            {
                $"{olderA}/{citation1}/{copy1}/live",
                $"{newerA}/{citation1}/{copy2}/deleted",
                $"{imageB}/{citation1}/{copy2}/live",
                $"{secondA}/{citation2}/{copyOfSecond}/live",
                $"{imageC}/{citation3}//live",
            }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """
                SELECT "Id"::text || '/' || "CitationId"::text || '/' || COALESCE("CitationHoldingId"::text, '') || '/' || CASE WHEN "DeletedAt" IS NULL THEN 'live' ELSE 'deleted' END
                FROM "Media"
                """,
                ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal([olderA.ToString()], await testDb.QueryStringsAsync($"""SELECT "PortraitMediaId"::text FROM "Persons" WHERE "Id" = '{person}'""", ct));
        Assert.Equal(
            ["Update/person/2", "Delete/media/2", "Update/media/2"],
            (await testDb.QueryStringsAsync(
                """SELECT "OperationType" || '/' || "RecordType" || '/' || "VersionAfter"::text FROM "AuditEntries" WHERE "ClientId" = 'migration' ORDER BY "Sequence" """,
                ct)).ToList());
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(DISTINCT "BatchId") FROM "AuditEntries" WHERE "ClientId" = 'migration'""", ct));
        Assert.Equal(
            1,
            await testDb.CountAsync(
                $"""SELECT count(*) FROM "AuditEntries" WHERE "ClientId" = 'migration' AND "RecordType" = 'media' AND "OperationType" = 'Delete' AND "RecordId" = '{newerA}'""",
                ct));

        // The images are kept, so the earlier schema cannot take them back once one names no copy.
        Exception refused = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext();
            await db.GetService<IMigrator>().MigrateAsync("20261211221039_DropIdempotencyRecords", ct);
        });
        Assert.Contains("names no copy", refused.ToString());
    }

    [Fact]
    public async Task Citation_images_move_into_their_own_table_with_their_history_and_photos_are_cleared_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid repository = Guid.CreateVersion7();
        Guid source = Guid.CreateVersion7();
        Guid holding = Guid.CreateVersion7();
        Guid citation = Guid.CreateVersion7();
        Guid copy = Guid.CreateVersion7();
        Guid imageA = Guid.CreateVersion7();
        Guid imageB = Guid.CreateVersion7();
        Guid fileF = Guid.CreateVersion7();
        Guid person = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("MoveFilesOntoSources", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Repositories" ("Id", "Name", "SearchText", "CreatedAt") VALUES (@repository, 'Archive', 'archive', now());
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES (@source, 'Register', 'register', now());
            INSERT INTO "Holdings" ("Id", "SourceId", "RepositoryId", "CreatedAt") VALUES (@holding, @source, @repository, now());
            INSERT INTO "Citations" ("Id", "SourceId", "CreatedAt") VALUES (@citation, @source, now());
            INSERT INTO "CitationHoldings" ("Id", "CitationId", "HoldingId", "CreatedAt") VALUES (@copy, @citation, @holding, now());
            INSERT INTO "Media" ("Id", "CitationId", "CitationHoldingId", "FileName", "ContentType", "ByteSize", "Sha256", "Caption", "SearchText", "CreatedAt", "DeletedAt", "Version") VALUES
                (@imageA, @citation, @copy, 'front.png', 'image/png', 10, 'a', 'front', E'front.png\nfront', now(), NULL, 3),
                (@imageB, @citation, NULL, NULL, 'image/png', 11, 'b', NULL, E'\n', now(), now(), 2);
            INSERT INTO "Media" ("Id", "SourceId", "FileName", "ContentType", "ByteSize", "Sha256", "SearchText", "CreatedAt") VALUES
                (@fileF, @source, 'index.pdf', 'application/pdf', 12, 'c', E'index.pdf\n', now());
            INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "Timestamp", "OperationType", "BatchId", "Sequence", "RecordType", "RecordId", "VersionAfter")
            VALUES
                (gen_random_uuid(), '00000000-0000-0000-0000-000000000000', 'test', now(), 'Create', gen_random_uuid(), 1, 'media', @imageA, 1),
                (gen_random_uuid(), '00000000-0000-0000-0000-000000000000', 'test', now(), 'Create', gen_random_uuid(), 1, 'media', @fileF, 1);
            INSERT INTO "Persons" ("Id", "Sex", "LivingStatus", "PortraitMediaId", "CreatedAt") VALUES (@person, 'unknown', 'unknown', @imageA, now());
            """,
            ct,
            ("repository", repository),
            ("source", source),
            ("holding", holding),
            ("citation", citation),
            ("copy", copy),
            ("imageA", imageA),
            ("imageB", imageB),
            ("fileF", fileF),
            ("person", person));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("MoveCitationImagesApart", ct);
        }

        Assert.Equal(
            new[]
            {
                $"{imageA}/{citation}/{copy}/front.png/front/live/3",
                $"{imageB}/{citation}////deleted/2",
            }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """
                SELECT "Id"::text || '/' || "CitationId"::text || '/' || COALESCE("CitationHoldingId"::text, '') || '/' || COALESCE("FileName", '') || '/' || COALESCE("Caption", '')
                    || '/' || CASE WHEN "DeletedAt" IS NULL THEN 'live' ELSE 'deleted' END || '/' || "Version"::text
                FROM "CitationImages"
                """,
                ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal([fileF.ToString()], await testDb.QueryStringsAsync("""SELECT "Id"::text FROM "Media" """, ct));
        Assert.Equal([source.ToString()], await testDb.QueryStringsAsync("""SELECT "SourceId"::text FROM "Media" """, ct));
        Assert.Equal(["citation_image"], await testDb.QueryStringsAsync($"""SELECT "RecordType" FROM "AuditEntries" WHERE "RecordId" = '{imageA}'""", ct));
        Assert.Equal(["media"], await testDb.QueryStringsAsync($"""SELECT "RecordType" FROM "AuditEntries" WHERE "RecordId" = '{fileF}'""", ct));
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM information_schema.columns WHERE table_name = 'Persons' AND column_name = 'PortraitMediaId'""", ct));
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "Persons" WHERE "Id" = '{person}'""", ct));

        // Rolling back moves the images and their history back and leaves the photo column empty.
        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("MoveFilesOntoSources", ct);
        }

        Assert.Equal(
            new[] { $"{imageA}/{citation}/{copy}", $"{imageB}/{citation}/" }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """SELECT "Id"::text || '/' || "CitationId"::text || '/' || COALESCE("CitationHoldingId"::text, '') FROM "Media" WHERE "CitationId" IS NOT NULL""",
                ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(["media"], await testDb.QueryStringsAsync($"""SELECT "RecordType" FROM "AuditEntries" WHERE "RecordId" = '{imageA}'""", ct));
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "Persons" WHERE "Id" = '{person}' AND "PortraitMediaId" IS NULL""", ct));
    }

    [Fact]
    public async Task Holding_files_move_onto_their_source_listing_each_holding_their_bytes_came_from_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid repository = Guid.CreateVersion7();
        Guid otherRepository = Guid.CreateVersion7();
        Guid source = Guid.CreateVersion7();
        Guid otherSource = Guid.CreateVersion7();
        Guid holding1 = Guid.CreateVersion7();
        Guid holding2 = Guid.CreateVersion7();
        Guid holding3 = Guid.CreateVersion7();
        Guid citation = Guid.CreateVersion7();
        Guid copy = Guid.CreateVersion7();
        Guid olderA = Guid.CreateVersion7();
        Guid newerA = Guid.CreateVersion7();
        Guid fileB = Guid.CreateVersion7();
        Guid fileC = Guid.CreateVersion7();
        Guid otherA = Guid.CreateVersion7();
        Guid image = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261212163723_MoveImagesOntoCitations", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Repositories" ("Id", "Name", "SearchText", "CreatedAt") VALUES (@repository, 'Archive', 'archive', now()), (@otherRepository, 'Parish', 'parish', now());
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES (@source, 'Register', 'register', now()), (@otherSource, 'Ledger', 'ledger', now());
            INSERT INTO "Holdings" ("Id", "SourceId", "RepositoryId", "CreatedAt") VALUES (@holding1, @source, @repository, now()), (@holding2, @source, @otherRepository, now()), (@holding3, @otherSource, @repository, now());
            INSERT INTO "Citations" ("Id", "SourceId", "CreatedAt") VALUES (@citation, @source, now());
            INSERT INTO "CitationHoldings" ("Id", "CitationId", "HoldingId", "CreatedAt") VALUES (@copy, @citation, @holding1, now());
            INSERT INTO "Media" ("Id", "HoldingId", "ContentType", "ByteSize", "Sha256", "SearchText", "CreatedAt", "DeletedAt") VALUES
                (@olderA, @holding1, 'application/pdf', 10, 'a', E'\n', now() - interval '2 days', NULL),
                (@newerA, @holding2, 'application/pdf', 10, 'a', E'\n', now() - interval '1 day', NULL),
                (@fileB, @holding2, 'application/pdf', 11, 'b', E'\n', now(), NULL),
                (@fileC, @holding1, 'application/pdf', 12, 'c', E'\n', now(), now()),
                (@otherA, @holding3, 'application/pdf', 10, 'a', E'\n', now(), NULL);
            INSERT INTO "Media" ("Id", "CitationId", "CitationHoldingId", "ContentType", "ByteSize", "Sha256", "SearchText", "CreatedAt") VALUES
                (@image, @citation, @copy, 'image/png', 13, 'd', E'\n', now());
            """,
            ct,
            ("repository", repository),
            ("otherRepository", otherRepository),
            ("source", source),
            ("otherSource", otherSource),
            ("holding1", holding1),
            ("holding2", holding2),
            ("holding3", holding3),
            ("citation", citation),
            ("copy", copy),
            ("olderA", olderA),
            ("newerA", newerA),
            ("fileB", fileB),
            ("fileC", fileC),
            ("otherA", otherA),
            ("image", image));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("MoveFilesOntoSources", ct);
        }

        Assert.Equal(
            new[]
            {
                $"{olderA}/{source}/live",
                $"{newerA}/{source}/deleted",
                $"{fileB}/{source}/live",
                $"{fileC}/{source}/deleted",
                $"{otherA}/{otherSource}/live",
                $"{image}//live",
            }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """
                SELECT "Id"::text || '/' || COALESCE("SourceId"::text, '') || '/' || CASE WHEN "DeletedAt" IS NULL THEN 'live' ELSE 'deleted' END
                FROM "Media"
                """,
                ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(
            new[]
            {
                $"{olderA}/{holding1}/live",
                $"{olderA}/{holding2}/live",
                $"{newerA}/{holding2}/deleted",
                $"{fileB}/{holding2}/live",
                $"{fileC}/{holding1}/deleted",
                $"{otherA}/{holding3}/live",
            }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """
                SELECT "MediaId"::text || '/' || "HoldingId"::text || '/' || CASE WHEN "DeletedAt" IS NULL THEN 'live' ELSE 'deleted' END
                FROM "SourceFileHoldings"
                """,
                ct)).Order(StringComparer.Ordinal).ToList());

        // One migration batch audits the file and link the migration removed and the link it added to the file that stays.
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(DISTINCT "BatchId") FROM "AuditEntries" WHERE "ClientId" = 'migration'""", ct));
        Assert.Equal(
            new[]
            {
                $"Create/source_file_holding/{olderA}",
                $"Delete/media/{newerA}",
                $"Delete/source_file_holding/{newerA}",
            }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """
                SELECT e."OperationType" || '/' || e."RecordType" || '/' ||
                    CASE WHEN e."RecordType" = 'media' THEN e."RecordId"::text
                         ELSE (SELECT l."MediaId"::text FROM "SourceFileHoldings" l WHERE l."Id" = e."RecordId") END
                FROM "AuditEntries" e WHERE e."ClientId" = 'migration'
                """,
                ct)).Order(StringComparer.Ordinal).ToList());

        // The earlier schema holds one holding to a file: the file listing two cannot go back.
        Exception listsTwo = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext();
            await db.GetService<IMigrator>().MigrateAsync("20261212163723_MoveImagesOntoCitations", ct);
        });
        Assert.Contains("lists more than one holding", listsTwo.ToString());

        await testDb.ExecuteAsync(
            """
            UPDATE "SourceFileHoldings" SET "DeletedAt" = now() WHERE "MediaId" = @olderA AND "HoldingId" = @holding2;
            UPDATE "SourceFileHoldings" SET "DeletedAt" = now() WHERE "MediaId" = @fileB;
            """,
            ct,
            ("olderA", olderA),
            ("holding2", holding2),
            ("fileB", fileB));

        Exception listsNone = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext();
            await db.GetService<IMigrator>().MigrateAsync("20261212163723_MoveImagesOntoCitations", ct);
        });
        Assert.Contains("lists no holding", listsNone.ToString());
    }

    [Fact]
    public async Task Media_rows_get_a_search_text_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid repository = Guid.CreateVersion7();
        Guid source = Guid.CreateVersion7();
        Guid holding = Guid.CreateVersion7();
        Guid named = Guid.CreateVersion7();
        Guid unnamed = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261211132858_AddPersonPortrait", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Repositories" ("Id", "Name", "SearchText", "CreatedAt") VALUES (@repository, 'Archive', 'archive', now());
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES (@source, 'Register', 'register', now());
            INSERT INTO "Holdings" ("Id", "SourceId", "RepositoryId", "CreatedAt") VALUES (@holding, @source, @repository, now());
            INSERT INTO "Media" ("Id", "HoldingId", "FileName", "Caption", "ContentType", "ByteSize", "Sha256", "CreatedAt") VALUES
                (@named, @holding, '  Bautismos  MARIBÓJOC.pdf ', 'Libro  de Éntierros', 'application/pdf', 10, 'a', now()),
                (@unnamed, @holding, NULL, NULL, 'application/pdf', 11, 'b', now());
            """,
            ct,
            ("repository", repository),
            ("source", source),
            ("holding", holding),
            ("named", named),
            ("unnamed", unnamed));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261211150714_AddMediaSearchText", ct);
        }

        Assert.Equal(
            [TextNormalizer.Normalize("  Bautismos  MARIBÓJOC.pdf ") + "\n" + TextNormalizer.Normalize("Libro  de Éntierros")],
            await testDb.QueryStringsAsync($"""SELECT "SearchText" FROM "Media" WHERE "Id" = '{named}'""", ct));
        Assert.Equal("bautismos maribojoc.pdf\nlibro de entierros", TextNormalizer.Normalize("  Bautismos  MARIBÓJOC.pdf ") + "\n" + TextNormalizer.Normalize("Libro  de Éntierros"));
        Assert.Equal(["\n"], await testDb.QueryStringsAsync($"""SELECT "SearchText" FROM "Media" WHERE "Id" = '{unnamed}'""", ct));
    }

    [Fact]
    public async Task A_source_s_repository_becomes_a_holding_when_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid firstRepository = Guid.CreateVersion7();
        Guid secondRepository = Guid.CreateVersion7();
        Guid underFirst = Guid.CreateVersion7();
        Guid underSecond = Guid.CreateVersion7();
        Guid underNone = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261204163509_RenameEntryNamesToCitationNames", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Repositories" ("Id", "Name", "SearchText", "CreatedAt") VALUES
                (@firstRepository, 'FamilySearch', 'familysearch', now()),
                (@secondRepository, 'Parish', 'parish', now());
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "RepositoryId", "CreatedAt") VALUES
                (@underFirst, 'Baptisms', 'baptisms', @firstRepository, now()),
                (@underSecond, 'Burials', 'burials', @secondRepository, now()),
                (@underNone, 'Marriages', 'marriages', NULL, now());
            """,
            ct,
            ("firstRepository", firstRepository),
            ("secondRepository", secondRepository),
            ("underFirst", underFirst),
            ("underSecond", underSecond),
            ("underNone", underNone));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(null, ct);
        }

        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Holdings" WHERE "DeletedAt" IS NULL""", ct));
        Assert.Equal(
            2,
            await testDb.CountAsync(
                """SELECT count(*) FROM "Holdings" WHERE "Note" IS NULL AND "Version" = 1 AND (("SourceId" = @a AND "RepositoryId" = @b) OR ("SourceId" = @c AND "RepositoryId" = @d))""",
                ct,
                ("a", underFirst),
                ("b", firstRepository),
                ("c", underSecond),
                ("d", secondRepository)));
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "Holdings" WHERE "SourceId" = @id""", ct, ("id", underNone)));
    }

    [Fact]
    public async Task Name_rows_audit_rows_and_stored_results_survive_the_rename_to_citation_names()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid sourceId = Guid.CreateVersion7();
        Guid citationId = Guid.CreateVersion7();
        Guid nameId = Guid.CreateVersion7();
        Guid nameAuditId = Guid.CreateVersion7();
        Guid citationAuditId = Guid.CreateVersion7();
        Guid idempotencyId = Guid.CreateVersion7();
        Guid batchId = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261203141232_AuditByRecord", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES (@source, 'Baptisms', 'baptisms', now());
            INSERT INTO "Citations" ("Id", "SourceId", "EntryNumber", "CreatedAt") VALUES (@citation, @source, '461', now());
            INSERT INTO "EntryNames" ("Id", "CitationId", "Position", "NameAsWritten", "SearchText", "Description", "CreatedAt")
                VALUES (@name, @citation, 0, 'Pedro', 'pedro', 'padrino', now());
            INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "ClientName", "Timestamp", "OperationType", "BatchId", "Sequence", "RecordType", "RecordId", "VersionAfter")
                VALUES (@nameAudit, @batch, @batch, 'test', now(), 'Create', @batch, 0, 'entry_name', @name, 1),
                       (@citationAudit, @batch, @batch, 'test', now(), 'Create', @batch, 1, 'citation', @citation, 1);
            INSERT INTO "IdempotencyRecords" ("Id", "UserId", "ClientId", "Key", "RequestHash", "Response", "CreatedAt")
                VALUES (@idempotency, @batch, @batch, 'key-1', 'hash', @response::jsonb, now());
            """,
            ct,
            ("source", sourceId),
            ("citation", citationId),
            ("name", nameId),
            ("nameAudit", nameAuditId),
            ("citationAudit", citationAuditId),
            ("idempotency", idempotencyId),
            ("batch", batchId),
            ("response", $$"""{"BatchId":"{{batchId}}","Results":[{"Ref":"entry_name","RecordType":"entry_name","RecordId":"{{nameId}}","Version":1}]}"""));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261211150714_AddMediaSearchText", ct);
        }

        Assert.Equal(
            1,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM "CitationNames"
                WHERE "Id" = @id AND "CitationId" = @citation AND "NameAsWritten" = 'Pedro' AND "Notes" = 'padrino'
                """,
                ct,
                ("id", nameId),
                ("citation", citationId)));
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM information_schema.tables WHERE table_name = 'EntryNames'""", ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" WHERE "Id" = @id AND "RecordType" = 'citation_name'""", ct, ("id", nameAuditId)));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" WHERE "Id" = @id AND "RecordType" = 'citation'""", ct, ("id", citationAuditId)));
        Assert.Equal(
            1,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM "IdempotencyRecords"
                WHERE "Id" = @id
                    AND "Response"->'Results'->0->>'RecordType' = 'citation_name'
                    AND "Response"->'Results'->0->>'Ref' = 'entry_name'
                """,
                ct,
                ("id", idempotencyId)));
    }

    [Fact]
    public async Task A_caption_becomes_the_name_and_a_long_one_moves_to_notes_when_the_database_is_migrated_and_back()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid source = Guid.CreateVersion7();
        Guid citation = Guid.CreateVersion7();
        Guid captioned = Guid.CreateVersion7();
        Guid plain = Guid.CreateVersion7();
        Guid longFile = Guid.CreateVersion7();
        Guid image = Guid.CreateVersion7();
        Guid longImage = Guid.CreateVersion7();
        string longCaption = new('w', 513);

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("AddPersonPhoto", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES (@source, 'Register', 'register', now());
            INSERT INTO "Citations" ("Id", "SourceId", "Notes", "CreatedAt") VALUES (@citation, @source, 'Faded ink.', now());
            INSERT INTO "Media" ("Id", "SourceId", "FileName", "ContentType", "ByteSize", "Sha256", "Caption", "SearchText", "CreatedAt") VALUES
                (@captioned, @source, 'index.txt', 'text/plain', 10, 'a', '  Burial index, Maribójoc  ', '', now()),
                (@plain, @source, 'scan.pdf', 'application/pdf', 11, 'b', NULL, '', now()),
                (@longFile, @source, 'long.pdf', 'application/pdf', 12, 'c', @longCaption, '', now());
            INSERT INTO "CitationImages" ("Id", "CitationId", "FileName", "ContentType", "ByteSize", "Sha256", "Caption", "SearchText", "CreatedAt") VALUES
                (@image, @citation, 'front.png', 'image/png', 13, 'd', 'Front', '', now()),
                (@longImage, @citation, 'back.png', 'image/png', 14, 'e', @longCaption, '', now());
            """,
            ct,
            ("source", source),
            ("citation", citation),
            ("captioned", captioned),
            ("plain", plain),
            ("longFile", longFile),
            ("image", image),
            ("longImage", longImage),
            ("longCaption", longCaption));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("NameAndNotesOnMedia", ct);
        }

        Assert.Equal(
            new[]
            {
                $"{captioned}|Burial index, Maribójoc|index.txt||burial index, maribojoc\nindex.txt",
                $"{plain}|scan.pdf|scan.pdf||scan.pdf\nscan.pdf",
                $"{longFile}|long.pdf|long.pdf|{longCaption}|long.pdf\nlong.pdf",
            }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """
                SELECT "Id"::text || '|' || COALESCE("Name", '') || '|' || COALESCE("OriginalFileName", '') || '|' || COALESCE("Notes", '') || '|' || "SearchText"
                FROM "Media"
                """,
                ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(
            new[] { $"{image}|Front|front.png|front\nfront.png", $"{longImage}|back.png|back.png|back.png\nback.png" }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """SELECT "Id"::text || '|' || COALESCE("Name", '') || '|' || COALESCE("OriginalFileName", '') || '|' || "SearchText" FROM "CitationImages" """,
                ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal([$"Faded ink.\n\n{longCaption}"], await testDb.QueryStringsAsync("""SELECT "Notes" FROM "Citations" """, ct));

        await testDb.ExecuteAsync("""UPDATE "Media" SET "Name" = 'Renamed scan' WHERE "Id" = @plain""", ct, ("plain", plain));
        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("AddPersonPhoto", ct);
        }

        Assert.Equal(
            new[] { $"{captioned}|index.txt|Burial index, Maribójoc", $"{plain}|scan.pdf|Renamed scan", $"{longFile}|long.pdf|" }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """SELECT "Id"::text || '|' || COALESCE("FileName", '') || '|' || COALESCE("Caption", '') FROM "Media" """,
                ct)).Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public async Task A_user_from_before_roles_has_no_access()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid first = Guid.CreateVersion7();
        Guid second = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261213212606_NameAndNotesOnMedia", ct);
        }

        foreach ((Guid id, string name) in new[] { (first, "first"), (second, "second") })
        {
            await testDb.ExecuteAsync(
                """
                INSERT INTO "Users" ("Id", "UserName", "NormalizedUserName", "AccessFailedCount", "EmailConfirmed", "LockoutEnabled", "PhoneNumberConfirmed", "TwoFactorEnabled", "CreatedAt")
                VALUES (@id, @name, @name, 0, false, false, false, false, now())
                """,
                ct,
                ("id", id),
                ("name", name));
        }

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(null, ct);
        }

        await using KapwaDbContext read = new TestDatabase(connectionString).CreateDbContext();
        Assert.Equal(
            [UserRole.None, UserRole.None],
            await read.Users.Where(u => u.Id == first || u.Id == second).Select(u => u.Role).ToListAsync(ct));
    }

    [Fact]
    public async Task Dropping_the_idempotency_table_rolls_back_to_the_table_it_was()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        const string TableQuery = """SELECT count(*) FROM information_schema.tables WHERE table_name = 'IdempotencyRecords'""";

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(null, ct);
        }

        Assert.Equal(0, await testDb.CountAsync(TableQuery, ct));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261211150714_AddMediaSearchText", ct);
        }

        Assert.Equal(1, await testDb.CountAsync(TableQuery, ct));
        Assert.Equal(
            1,
            await testDb.CountAsync(
                """SELECT count(*) FROM information_schema.columns WHERE table_name = 'IdempotencyRecords' AND column_name = 'ClientId' AND data_type = 'character varying' AND character_maximum_length = 256""",
                ct));

        Guid userId = Guid.CreateVersion7();
        string insert = """
            INSERT INTO "IdempotencyRecords" ("Id", "UserId", "ClientId", "Key", "RequestHash", "Response", "CreatedAt")
            VALUES (@id, @userId, 'client-a', @key, 'hash', '{}'::jsonb, now());
            """;
        string key = new('k', 300);
        await testDb.ExecuteAsync(insert, ct, ("id", Guid.CreateVersion7()), ("userId", userId), ("key", key));

        PostgresException duplicate = await Assert.ThrowsAsync<PostgresException>(
            () => testDb.ExecuteAsync(insert, ct, ("id", Guid.CreateVersion7()), ("userId", userId), ("key", key)));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
    }

    [Fact]
    public async Task Text_client_id_migration_carries_audit_and_idempotency_rows_forward_and_rolls_back()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261209004412_MoveCitationsOntoCopies", ct);
        }

        Guid userId = Guid.CreateVersion7();
        Guid patClientId = Guid.CreateVersion7();
        Guid sourceId = Guid.CreateVersion7();
        Guid repoId = Guid.CreateVersion7();
        Guid holdingId = Guid.CreateVersion7();
        Guid citationId = Guid.CreateVersion7();
        Guid copyId = Guid.CreateVersion7();
        Guid personId = Guid.CreateVersion7();
        Guid personNameId = Guid.CreateVersion7();
        Guid citationNameId = Guid.CreateVersion7();
        Guid factId = Guid.CreateVersion7();
        Guid participantId = Guid.CreateVersion7();
        Guid linkId = Guid.CreateVersion7();
        Guid batchId = Guid.CreateVersion7();
        Guid patIdempotencyId = Guid.CreateVersion7();
        Guid webIdempotencyId = Guid.CreateVersion7();

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Users" ("Id", "UserName", "NormalizedUserName", "AccessFailedCount", "EmailConfirmed", "LockoutEnabled", "PhoneNumberConfirmed", "TwoFactorEnabled", "CreatedAt")
            VALUES (@userId, 'owner', 'OWNER', 0, false, false, false, false, now());

            INSERT INTO "Sources" ("Id", "Title", "Notes", "SearchText", "CreatedAt")
            VALUES (@sourceId, 'Registers', 'Browser source notes', 'registers', now());

            INSERT INTO "Repositories" ("Id", "Name", "SearchText", "CreatedAt")
            VALUES (@repoId, 'FamilySearch', 'familysearch', now());

            INSERT INTO "Holdings" ("Id", "SourceId", "RepositoryId", "CreatedAt")
            VALUES (@holdingId, @sourceId, @repoId, now());

            INSERT INTO "Citations" ("Id", "SourceId", "Locator", "Notes", "CreatedAt")
            VALUES (@citationId, @sourceId, 'no. 1', 'Old citation notes', now());

            INSERT INTO "CitationHoldings" ("Id", "CitationId", "HoldingId", "Url", "CreatedAt")
            VALUES (@copyId, @citationId, @holdingId, 'https://example.org/1', now());

            INSERT INTO "Persons" ("Id", "Sex", "LivingStatus", "CreatedAt")
            VALUES (@personId, 'female', 'unknown', now());

            INSERT INTO "PersonNames" ("Id", "PersonId", "NameAsWritten", "SortKey", "SearchText", "Order", "CreatedAt")
            VALUES (@personNameId, @personId, 'Ana', 'ana', 'ana', 0, now());

            INSERT INTO "CitationNames" ("Id", "CitationId", "Position", "NameAsWritten", "SearchText", "PersonId", "CreatedAt")
            VALUES (@citationNameId, @citationId, 0, 'Ana', 'ana', @personId, now());

            INSERT INTO "Facts" ("Id", "Type", "Notes", "Calendar", "Order", "CreatedAt")
            VALUES (@factId, 'baptism', 'Migrated note', 'gregorian', 0, now());

            INSERT INTO "FactParticipants" ("Id", "FactId", "PersonId", "Role", "CreatedAt")
            VALUES (@participantId, @factId, @personId, 'child', now());

            INSERT INTO "CitationLinks" ("Id", "CitationId", "Position", "FactId", "CreatedTarget", "CreatedAt")
            VALUES (@linkId, @citationId, 0, @factId, true, now());

            INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "ClientName", "Timestamp", "OperationType", "BatchId", "Sequence", "RecordType", "RecordId", "VersionAfter")
            VALUES
                (@auditSource, @userId, '00000000-0000-0000-0000-000000000000', 'web', now(), 'Update', @batchId, 0, 'source', @sourceId, 1),
                (@auditFact, '00000000-0000-0000-0000-000000000000', '00000000-0000-0000-0000-000000000000', 'migration', now(), 'Update', @batchId, 1, 'fact', @factId, 1),
                (@auditCitation, @userId, @patClientId, 'pat-agent', now(), 'Create', @batchId, 2, 'citation', @citationId, 1),
                (@auditName, @userId, @patClientId, 'pat-agent', now(), 'Create', @batchId, 3, 'citation_name', @citationNameId, 1);

            INSERT INTO "IdempotencyRecords" ("Id", "UserId", "ClientId", "Key", "RequestHash", "Response", "CreatedAt")
            VALUES
                (@patIdempotencyId, @userId, @patClientId, 'pat-key', 'hash1', '{}'::jsonb, now()),
                (@webIdempotencyId, @userId, '00000000-0000-0000-0000-000000000000', 'web-key', 'hash2', '{}'::jsonb, now());
            """,
            ct,
            ("userId", userId),
            ("patClientId", patClientId),
            ("sourceId", sourceId),
            ("repoId", repoId),
            ("holdingId", holdingId),
            ("citationId", citationId),
            ("copyId", copyId),
            ("personId", personId),
            ("personNameId", personNameId),
            ("citationNameId", citationNameId),
            ("factId", factId),
            ("participantId", participantId),
            ("linkId", linkId),
            ("batchId", batchId),
            ("auditSource", Guid.CreateVersion7()),
            ("auditFact", Guid.CreateVersion7()),
            ("auditCitation", Guid.CreateVersion7()),
            ("auditName", Guid.CreateVersion7()),
            ("patIdempotencyId", patIdempotencyId),
            ("webIdempotencyId", webIdempotencyId));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261211150714_AddMediaSearchText", ct);
        }

        Assert.Equal(0, await testDb.CountAsync(
            """SELECT count(*) FROM information_schema.columns WHERE table_name = 'AuditEntries' AND column_name = 'ClientName'""",
            ct));
        Assert.Equal(2, await testDb.CountAsync(
            """SELECT count(*) FROM information_schema.columns WHERE table_name IN ('AuditEntries', 'IdempotencyRecords') AND column_name = 'ClientId' AND data_type = 'character varying' AND character_maximum_length = 256""",
            ct));
        Assert.Equal(
            new[] { $"{sourceId}/web", $"{factId}/migration", $"{citationId}/pat-agent", $"{citationNameId}/pat-agent" }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync("""SELECT "RecordId"::text || '/' || "ClientId" FROM "AuditEntries" """, ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(
            new[] { $"pat-key/{patClientId}", "web-key/00000000-0000-0000-0000-000000000000" }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync("""SELECT "Key" || '/' || "ClientId" FROM "IdempotencyRecords" """, ct)).Order(StringComparer.Ordinal).ToList());

        await using (ServiceProvider provider = TestServices.Build(connectionString))
        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            Actor actor = new(userId, "owner", "reloader");
            EvidenceService evidence = scope.ServiceProvider.GetRequiredService<EvidenceService>();
            SourceBundle bundle = new(
                null,
                new NewSource("Registers", Notes: "Bundle source notes"),
                new NewCitation(
                    Locator: "no. 1",
                    Notes: "Updated citation notes",
                    Repositories: [new NewCitationRepository("FamilySearch", Url: "https://example.org/1")]),
                [new NewCitationName("ana", "Ana", PersonId: personId)],
                [new NewCitationFact("baptism", [new NewCitationFactParticipant("ana", "child")], FactNotes: "Bundle fact notes")]);

            WriteRejectedException refused = await Assert.ThrowsAsync<WriteRejectedException>(() => evidence.AddCitationAsync(actor, bundle, ct));

            Assert.Equal("citation_exists", refused.Code);
            Assert.Equal(["Browser source notes"], await testDb.QueryStringsAsync($"""SELECT "Notes" FROM "Sources" WHERE "Id" = '{sourceId}'""", ct));
            Assert.Equal(["Migrated note"], await testDb.QueryStringsAsync($"""SELECT "Notes" FROM "Facts" WHERE "Id" = '{factId}'""", ct));
            Assert.Equal(["Old citation notes"], await testDb.QueryStringsAsync($"""SELECT "Notes" FROM "Citations" WHERE "Id" = '{citationId}'""", ct));
        }

        // Two distinct non-UUID text ClientIds sharing the same (UserId, Key) must roll back without colliding on the unique index.
        await testDb.ExecuteAsync(
            """
            INSERT INTO "IdempotencyRecords" ("Id", "UserId", "ClientId", "Key", "RequestHash", "Response", "CreatedAt")
            VALUES
                (@idA, @userId, 'client-a', 'shared-key', 'hashA', '{}'::jsonb, now()),
                (@idB, @userId, 'client-b', 'shared-key', 'hashB', '{}'::jsonb, now());
            """,
            ct,
            ("idA", Guid.CreateVersion7()),
            ("idB", Guid.CreateVersion7()),
            ("userId", userId));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261209004412_MoveCitationsOntoCopies", ct);
        }

        Assert.Equal(2, await testDb.CountAsync(
            """SELECT count(*) FROM information_schema.columns WHERE table_name IN ('AuditEntries', 'IdempotencyRecords') AND column_name = 'ClientId' AND data_type = 'uuid'""",
            ct));
        Assert.Equal(1, await testDb.CountAsync(
            """SELECT count(*) FROM information_schema.columns WHERE table_name = 'AuditEntries' AND column_name = 'ClientName' AND data_type = 'character varying'""",
            ct));
        Assert.Equal(
            ["web", "migration", "pat-agent", "pat-agent"],
            await testDb.QueryStringsAsync(
                $"""SELECT "ClientName" FROM "AuditEntries" WHERE "BatchId" = '{batchId}' ORDER BY "Sequence" """,
                ct));
        Assert.Equal(
            [patClientId.ToString()],
            await testDb.QueryStringsAsync($"""SELECT "ClientId"::text FROM "IdempotencyRecords" WHERE "Id" = '{patIdempotencyId}'""", ct));
    }

    [Fact]
    public Task Drop_legitimacy_facts_migration_removes_legitimacy_rows_and_closes_citation_link_positions() =>
        AssertDropFactTypeMigrationAsync(
            priorMigration: "20261209201459_DropAccessTokens",
            sourceTitle: "Bautismos",
            locator: "no. 461",
            keptFirstFactType: "baptism",
            keptFirstRole: "child",
            droppedFactType: "legitimacy",
            droppedRole: "child",
            liveDroppedValue: "legitimate",
            deletedDroppedValue: "natural",
            unsourcedDroppedValue: "legitimate");

    [Fact]
    public Task Drop_marital_status_facts_migration_removes_marital_status_rows_and_closes_citation_link_positions() =>
        AssertDropFactTypeMigrationAsync(
            priorMigration: "20261209234957_DropLegitimacyFacts",
            sourceTitle: "Matrimonios",
            locator: "no. 85",
            keptFirstFactType: "marriage",
            keptFirstRole: "spouse",
            droppedFactType: "marital_status",
            droppedRole: "subject",
            liveDroppedValue: "single",
            deletedDroppedValue: "widowed",
            unsourcedDroppedValue: "married");

    private async Task AssertDropFactTypeMigrationAsync(
        string priorMigration,
        string sourceTitle,
        string locator,
        string keptFirstFactType,
        string keptFirstRole,
        string droppedFactType,
        string droppedRole,
        string liveDroppedValue,
        string deletedDroppedValue,
        string unsourcedDroppedValue)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(priorMigration, ct);
        }

        Guid sourceId = Guid.CreateVersion7();
        Guid citationId = Guid.CreateVersion7();
        Guid parentId = Guid.CreateVersion7();
        Guid subjectId = Guid.CreateVersion7();
        Guid keptFirstFactId = Guid.CreateVersion7();
        Guid liveDroppedId = Guid.CreateVersion7();
        Guid residenceId = Guid.CreateVersion7();
        Guid deletedDroppedId = Guid.CreateVersion7();
        Guid occupationId = Guid.CreateVersion7();
        Guid unsourcedDroppedId = Guid.CreateVersion7();
        Guid relationshipId = Guid.CreateVersion7();
        Guid keptFirstParticipantId = Guid.CreateVersion7();
        Guid liveDroppedParticipantId = Guid.CreateVersion7();
        Guid deletedDroppedParticipantId = Guid.CreateVersion7();
        Guid unsourcedDroppedParticipantId = Guid.CreateVersion7();
        Guid auditId = Guid.CreateVersion7();
        Guid batchId = Guid.CreateVersion7();
        Guid actorId = Guid.CreateVersion7();

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt")
            VALUES (@sourceId, @sourceTitle, lower(@sourceTitle), now());

            INSERT INTO "Citations" ("Id", "SourceId", "Locator", "CreatedAt")
            VALUES (@citationId, @sourceId, @locator, now());

            INSERT INTO "Persons" ("Id", "Sex", "LivingStatus", "CreatedAt")
            VALUES
                (@parentId, 'male', 'unknown', now()),
                (@subjectId, 'male', 'unknown', now());

            INSERT INTO "Facts" ("Id", "Type", "Value", "Calendar", "Order", "CreatedAt", "DeletedAt")
            VALUES
                (@keptFirstFactId, @keptFirstFactType, NULL, 'gregorian', 0, now(), NULL),
                (@liveDroppedId, @droppedFactType, @liveDroppedValue, 'gregorian', 1, now(), NULL),
                (@residenceId, 'residence', NULL, 'gregorian', 2, now(), NULL),
                (@deletedDroppedId, @droppedFactType, @deletedDroppedValue, 'gregorian', 3, now(), now()),
                (@occupationId, 'occupation', 'carpenter', 'gregorian', 4, now(), NULL),
                (@unsourcedDroppedId, @droppedFactType, @unsourcedDroppedValue, 'gregorian', 5, now(), NULL);

            INSERT INTO "FactParticipants" ("Id", "FactId", "PersonId", "Role", "CreatedAt", "DeletedAt")
            VALUES
                (@keptFirstParticipantId, @keptFirstFactId, @subjectId, @keptFirstRole, now(), NULL),
                (@liveDroppedParticipantId, @liveDroppedId, @subjectId, @droppedRole, now(), NULL),
                (@deletedDroppedParticipantId, @deletedDroppedId, @subjectId, @droppedRole, now(), now()),
                (@unsourcedDroppedParticipantId, @unsourcedDroppedId, @subjectId, @droppedRole, now(), NULL);

            INSERT INTO "Relationships" ("Id", "FromPersonId", "ToPersonId", "RelationshipType", "Status", "Order", "CreatedAt")
            VALUES (@relationshipId, @parentId, @subjectId, 'birth', 'proven', 0, now());

            INSERT INTO "CitationLinks" ("Id", "CitationId", "Position", "FactId", "RelationshipId", "CreatedTarget", "CreatedAt", "DeletedAt")
            VALUES
                (@keptFirstLinkId, @citationId, 0, @keptFirstFactId, NULL, true, now(), NULL),
                (@liveDroppedLinkId, @citationId, 1, @liveDroppedId, NULL, true, now(), NULL),
                (@residenceLinkId, @citationId, 2, @residenceId, NULL, true, now(), NULL),
                (@deletedDroppedLinkId, @citationId, 3, @deletedDroppedId, NULL, true, now(), now()),
                (@occupationLinkId, @citationId, 4, @occupationId, NULL, true, now(), NULL),
                (@relationshipLinkId, @citationId, 0, NULL, @relationshipId, true, now(), NULL);

            INSERT INTO "AuditEntries" ("Id", "ActorUserId", "ClientId", "Timestamp", "OperationType", "BatchId", "Sequence", "RecordType", "RecordId", "VersionAfter", "After")
            VALUES (@auditId, @actorId, 'web', now(), 'Create', @batchId, 0, 'fact', @liveDroppedId, 1, @auditAfter::jsonb);
            """,
            ct,
            ("sourceId", sourceId),
            ("sourceTitle", sourceTitle),
            ("citationId", citationId),
            ("locator", locator),
            ("parentId", parentId),
            ("subjectId", subjectId),
            ("keptFirstFactId", keptFirstFactId),
            ("keptFirstFactType", keptFirstFactType),
            ("liveDroppedId", liveDroppedId),
            ("droppedFactType", droppedFactType),
            ("liveDroppedValue", liveDroppedValue),
            ("residenceId", residenceId),
            ("deletedDroppedId", deletedDroppedId),
            ("deletedDroppedValue", deletedDroppedValue),
            ("occupationId", occupationId),
            ("unsourcedDroppedId", unsourcedDroppedId),
            ("unsourcedDroppedValue", unsourcedDroppedValue),
            ("relationshipId", relationshipId),
            ("keptFirstParticipantId", keptFirstParticipantId),
            ("keptFirstRole", keptFirstRole),
            ("liveDroppedParticipantId", liveDroppedParticipantId),
            ("droppedRole", droppedRole),
            ("deletedDroppedParticipantId", deletedDroppedParticipantId),
            ("unsourcedDroppedParticipantId", unsourcedDroppedParticipantId),
            ("keptFirstLinkId", Guid.CreateVersion7()),
            ("liveDroppedLinkId", Guid.CreateVersion7()),
            ("residenceLinkId", Guid.CreateVersion7()),
            ("deletedDroppedLinkId", Guid.CreateVersion7()),
            ("occupationLinkId", Guid.CreateVersion7()),
            ("relationshipLinkId", Guid.CreateVersion7()),
            ("auditId", auditId),
            ("actorId", actorId),
            ("batchId", batchId),
            ("auditAfter", $$"""{"type":"{{droppedFactType}}","value":"{{liveDroppedValue}}"}"""));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(null, ct);
        }

        Assert.Equal(
            0,
            await testDb.CountAsync(
                """SELECT count(*) FROM "Facts" WHERE "Type" = @droppedFactType""",
                ct,
                ("droppedFactType", droppedFactType)));
        Assert.Equal(
            0,
            await testDb.CountAsync(
                """SELECT count(*) FROM "FactParticipants" WHERE "Id" IN (@a, @b, @c) OR "FactId" IN (@f1, @f2, @f3)""",
                ct,
                ("a", liveDroppedParticipantId),
                ("b", deletedDroppedParticipantId),
                ("c", unsourcedDroppedParticipantId),
                ("f1", liveDroppedId),
                ("f2", deletedDroppedId),
                ("f3", unsourcedDroppedId)));
        Assert.Equal(
            0,
            await testDb.CountAsync(
                """SELECT count(*) FROM "CitationLinks" WHERE "FactId" IN (@f1, @f2, @f3)""",
                ct,
                ("f1", liveDroppedId),
                ("f2", deletedDroppedId),
                ("f3", unsourcedDroppedId)));

        Assert.Equal(
            new List<string>
            {
                $"{keptFirstFactId}/{keptFirstFactType}/0",
                $"{residenceId}/residence/1",
                $"{occupationId}/occupation/2",
            },
            await testDb.QueryStringsAsync(
                $"""
                SELECT f."Id"::text || '/' || f."Type" || '/' || l."Position"::text
                FROM "CitationLinks" l
                JOIN "Facts" f ON f."Id" = l."FactId"
                WHERE l."CitationId" = '{citationId}' AND l."FactId" IS NOT NULL
                ORDER BY l."Position"
                """,
                ct));
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "FactParticipants" WHERE "Id" = '{keptFirstParticipantId}'""", ct));

        Assert.Equal(
            new List<string> { $"{relationshipId}/0" },
            await testDb.QueryStringsAsync(
                $"""
                SELECT "RelationshipId"::text || '/' || "Position"::text
                FROM "CitationLinks"
                WHERE "CitationId" = '{citationId}' AND "RelationshipId" IS NOT NULL
                ORDER BY "Position"
                """,
                ct));

        Assert.Equal(
            1,
            await testDb.CountAsync(
                """SELECT count(*) FROM "AuditEntries" WHERE "Id" = @auditId AND "RecordType" = 'fact' AND "RecordId" = @factId""",
                ct,
                ("auditId", auditId),
                ("factId", liveDroppedId)));
    }

    [Fact]
    public async Task Schema_holds_exactly_the_expected_tables()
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
                "AspNetUserClaims",
                "AspNetUserLogins",
                "AspNetUserTokens",
                "Associations",
                "AuditEntries",
                "CitationHoldings",
                "CitationImages",
                "CitationLinks",
                "CitationNames",
                "Citations",
                "DataProtectionKeys",
                "ExternalIds",
                "FactParticipants",
                "Facts",
                "Holdings",
                "InstanceSettings",
                "Media",
                "NameParts",
                "PersonNames",
                "Persons",
                "PlaceNames",
                "Places",
                "Relationships",
                "Repositories",
                "SourceFileHoldings",
                "Sources",
                "Users",
            ],
            tables);
    }

    [Fact]
    public async Task Dropping_the_living_status_gives_people_stored_as_deceased_an_undated_death_fact()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid noFacts = Guid.CreateVersion7();
        Guid buried = Guid.CreateVersion7();
        Guid onlyParent = Guid.CreateVersion7();
        Guid living = Guid.CreateVersion7();
        Guid unknown = Guid.CreateVersion7();
        Guid burial = Guid.CreateVersion7();
        Guid parentDeath = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("AddInstanceSettings", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Persons" ("Id", "Sex", "LivingStatus", "CreatedAt") VALUES
                (@noFacts, 'unknown', 'deceased', now()),
                (@buried, 'unknown', 'deceased', now()),
                (@onlyParent, 'unknown', 'deceased', now()),
                (@living, 'unknown', 'living', now()),
                (@unknown, 'unknown', 'unknown', now());
            INSERT INTO "Facts" ("Id", "Type", "Calendar", "Order", "CreatedAt") VALUES
                (@burial, 'burial', 'gregorian', 0, now()),
                (@parentDeath, 'death', 'gregorian', 0, now());
            INSERT INTO "FactParticipants" ("Id", "FactId", "PersonId", "Role", "CreatedAt") VALUES
                (gen_random_uuid(), @burial, @buried, 'subject', now()),
                (gen_random_uuid(), @parentDeath, @onlyParent, 'parent', now());
            """,
            ct,
            ("noFacts", noFacts),
            ("buried", buried),
            ("onlyParent", onlyParent),
            ("living", living),
            ("unknown", unknown),
            ("burial", burial),
            ("parentDeath", parentDeath));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(null, ct);
        }

        const string note = "Added when the stored living status was removed: this person was marked deceased.";
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM information_schema.columns WHERE table_name = 'Persons' AND column_name = 'LivingStatus'""", ct));

        // Only the first and third person got a fact: an undated, uncited death with the note, after the death fact they are a parent on.
        Assert.Equal(
            new[] { $"{noFacts}/death/gregorian/0/{note}/1", $"{onlyParent}/death/gregorian/1/{note}/1" }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """
                SELECT p."PersonId"::text || '/' || f."Type" || '/' || f."Calendar" || '/' || f."Order"::text || '/' || f."Notes" || '/' || f."Version"::text
                FROM "Facts" f
                JOIN "FactParticipants" p ON p."FactId" = f."Id"
                WHERE f."Notes" IS NOT NULL
                """,
                ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(
            new[] { noFacts.ToString(), onlyParent.ToString() }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync(
                """
                SELECT p."PersonId"::text
                FROM "Facts" f
                JOIN "FactParticipants" p ON p."FactId" = f."Id"
                WHERE f."Notes" IS NOT NULL AND p."Role" = 'subject' AND f."Date" IS NULL AND f."SortDate" IS NULL AND f."SortDateEnd" IS NULL
                    AND f."Value" IS NULL AND f."PlaceId" IS NULL AND f."DeletedAt" IS NULL AND p."DeletedAt" IS NULL
                    AND NOT EXISTS (SELECT 1 FROM "CitationLinks" l WHERE l."FactId" = f."Id")
                """,
                ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Facts" WHERE "Notes" IS NOT NULL""", ct));
        Assert.Equal(4, await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct));

        // Each new fact and participant has a Create audit row for the migration, in one batch, the fact before its participant.
        Assert.Equal(
            4,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM "AuditEntries" a
                WHERE a."ClientId" = 'migration' AND a."OperationType" = 'Create' AND a."VersionAfter" = 1 AND a."Before" IS NULL
                    AND ((a."RecordType" = 'fact' AND a."RecordId" IN (SELECT "Id" FROM "Facts" WHERE "Notes" IS NOT NULL))
                        OR (a."RecordType" = 'fact_participant' AND a."RecordId" IN (SELECT "Id" FROM "FactParticipants" WHERE "Role" = 'subject' AND "FactId" IN (SELECT "Id" FROM "Facts" WHERE "Notes" IS NOT NULL))))
                """,
                ct));
        Assert.Equal(["1"], await testDb.QueryStringsAsync("""SELECT count(DISTINCT "BatchId")::text FROM "AuditEntries" WHERE "ClientId" = 'migration'""", ct));
        Assert.Equal(
            ["fact", "fact_participant", "fact", "fact_participant"],
            await testDb.QueryStringsAsync("""SELECT "RecordType" FROM "AuditEntries" WHERE "ClientId" = 'migration' ORDER BY "Sequence" """, ct));

        // The fact's audit row holds every column the app writes for a created fact.
        List<string> factAfter = await testDb.QueryStringsAsync(
            """
            SELECT (SELECT string_agg(k, ',' ORDER BY k) FROM jsonb_object_keys(a."After") k) || '|' || (a."After" ->> 'type') || '|' || (a."After" ->> 'calendar') || '|' || (a."After" ->> 'notes')
            FROM "AuditEntries" a WHERE a."ClientId" = 'migration' AND a."RecordType" = 'fact' ORDER BY a."Sequence" LIMIT 1
            """,
            ct);
        Assert.Equal(
            [$"calendar,createdAt,date,dateQualifier,deletedAt,notes,order,placeId,sortDate,sortDateEnd,type,value|death|gregorian|{note}"],
            factAfter);
        Assert.Equal(
            ["createdAt,deletedAt,factId,personId,role,roleAsWritten|subject"],
            await testDb.QueryStringsAsync(
                """
                SELECT (SELECT string_agg(k, ',' ORDER BY k) FROM jsonb_object_keys(a."After") k) || '|' || (a."After" ->> 'role')
                FROM "AuditEntries" a WHERE a."ClientId" = 'migration' AND a."RecordType" = 'fact_participant' ORDER BY a."Sequence" LIMIT 1
                """,
                ct));
    }

    private static Person NewPerson() =>
        new()
        {
            Sex = Vocabulary.Unknown,
            CreatedAt = DateTimeOffset.UtcNow,
        };

    private static ExternalId NewExternalId(Guid personId, string value, DateTimeOffset now) =>
        new()
        {
            PersonId = personId,
            System = Vocabulary.ExternalIdSystems[0],
            Value = value,
            CreatedAt = now,
        };

    [Fact]
    public async Task A_citation_image_names_a_copy_of_its_citation_and_a_file_is_kept_once_per_source_and_bytes()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Source source = new() { Title = "Source", CreatedAt = now };
        Citation citation = NewCitation(source, "5");
        Repository repository = new() { Name = "Archive", CreatedAt = now };
        Holding holding = new() { SourceId = source.Id, RepositoryId = repository.Id, CreatedAt = now };
        CitationHolding copy = new() { CitationId = citation.Id, HoldingId = holding.Id, CreatedAt = now };

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Sources.Add(source);
            db.Repositories.Add(repository);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Citations.Add(citation);
            db.Holdings.Add(holding);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationHoldings.Add(copy);
            await db.SaveChangesAsync(ct);
        }

        CitationImage NewImage(Guid? copyId, char hash) => new()
        {
            CitationId = citation.Id,
            CitationHoldingId = copyId,
            ContentType = "image/png",
            ByteSize = 10,
            Sha256 = new string(hash, 64),
            CreatedAt = now,
        };

        MediaItem NewFile(char hash) => new()
        {
            SourceId = source.Id,
            ContentType = "application/pdf",
            ByteSize = 10,
            Sha256 = new string(hash, 64),
            CreatedAt = now,
        };

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationImages.Add(NewImage(copy.Id, 'a'));
            db.CitationImages.Add(NewImage(null, 'f'));
            db.Media.Add(NewFile('b'));
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationImages.Add(NewImage(Guid.CreateVersion7(), 'c'));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationImages.Add(NewImage(null, 'a'));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Media.Add(NewFile('b'));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            (await db.CitationImages.SingleAsync(i => i.CitationHoldingId == copy.Id, ct)).DeletedAt = now;
            (await db.Media.SingleAsync(m => m.SourceId == source.Id, ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationImages.Add(NewImage(null, 'a'));
            db.Media.Add(NewFile('b'));
            await db.SaveChangesAsync(ct);
            Assert.Equal(2, await db.CitationImages.CountAsync(ct));
            Assert.Equal(1, await db.Media.CountAsync(ct));
        }
    }

    private static Citation NewCitation(Source source, string locator) =>
        new()
        {
            SourceId = source.Id,
            Locator = $"no. {locator}",
            CreatedAt = DateTimeOffset.UtcNow,
        };

    [Fact]
    public async Task Dropping_a_source_s_date_as_written_moves_it_to_the_end_of_its_notes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid withNotes = Guid.CreateVersion7();
        Guid onlyDate = Guid.CreateVersion7();
        Guid blank = Guid.CreateVersion7();
        Guid neither = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("DropPersonLivingStatus", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Sources" ("Id", "Title", "Notes", "DateAsWritten", "SearchText", "CreatedAt") VALUES
                (@withNotes, 'Entierros', 'Libro de Entierros.', '1920–1935', 'entierros', now()),
                (@onlyDate, 'Censo', NULL, 'Censo de 1903', 'censo', now()),
                (@blank, 'Blank', 'kept', '  ', 'blank', now()),
                (@neither, 'Neither', NULL, NULL, 'neither', now());
            """,
            ct,
            ("withNotes", withNotes),
            ("onlyDate", onlyDate),
            ("blank", blank),
            ("neither", neither));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(null, ct);
        }

        Task<List<string>> Row(Guid id) => testDb.QueryStringsAsync($"""SELECT coalesce("Notes", '-') || '|' || "Version"::text FROM "Sources" WHERE "Id" = '{id}'""", ct);
        Assert.Equal(["Libro de Entierros.\n\nDate as written: 1920–1935|2"], await Row(withNotes));
        Assert.Equal(["Date as written: Censo de 1903|2"], await Row(onlyDate));
        Assert.Equal(["kept|1"], await Row(blank));
        Assert.Equal(["-|1"], await Row(neither));
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM information_schema.columns WHERE table_name = 'Sources' AND column_name = 'DateAsWritten'""", ct));

        // Each changed source is audited in one batch with client ID 'migration'.
        Assert.Equal(
            new[] { $"{onlyDate}/2/migration", $"{withNotes}/2/migration" }.Order(StringComparer.Ordinal).ToList(),
            (await testDb.QueryStringsAsync("""SELECT "RecordId"::text || '/' || "VersionAfter"::text || '/' || "ClientId" FROM "AuditEntries" WHERE "RecordType" = 'source' AND "OperationType" = 'Update'""", ct)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(DISTINCT "BatchId") FROM "AuditEntries" WHERE "RecordType" = 'source'""", ct));
    }

    [Fact]
    public async Task Dropping_proven_leaves_a_proven_relationship_with_no_status()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid parent = Guid.CreateVersion7();
        Guid first = Guid.CreateVersion7();
        Guid second = Guid.CreateVersion7();
        Guid third = Guid.CreateVersion7();
        Guid proven = Guid.CreateVersion7();
        Guid challenged = Guid.CreateVersion7();
        Guid disproven = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("AddNamePartSearchText", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Persons" ("Id", "Sex", "CreatedAt") VALUES
                (@parent, 'unknown', now()), (@first, 'unknown', now()), (@second, 'unknown', now()), (@third, 'unknown', now());
            INSERT INTO "Relationships" ("Id", "FromPersonId", "ToPersonId", "RelationshipType", "Status", "Order", "CreatedAt") VALUES
                (@proven, @parent, @first, 'birth', 'proven', 0, now()),
                (@challenged, @parent, @second, 'birth', 'challenged', 0, now()),
                (@disproven, @parent, @third, 'birth', 'disproven', 0, now());
            """,
            ct,
            ("parent", parent),
            ("first", first),
            ("second", second),
            ("third", third),
            ("proven", proven),
            ("challenged", challenged),
            ("disproven", disproven));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(null, ct);
        }

        Task<List<string>> Row(Guid id) => testDb.QueryStringsAsync($"""SELECT coalesce("Status", '-') || '|' || "Version"::text FROM "Relationships" WHERE "Id" = '{id}'""", ct);
        Assert.Equal(["-|2"], await Row(proven));
        Assert.Equal(["challenged|1"], await Row(challenged));
        Assert.Equal(["disproven|1"], await Row(disproven));

        // The changed relationship is audited with client ID 'migration', from proven to no status.
        Assert.Equal(
            [$"{proven}/2/migration/proven/-"],
            await testDb.QueryStringsAsync(
                """
                SELECT "RecordId"::text || '/' || "VersionAfter"::text || '/' || "ClientId" || '/' || ("Before"->>'status') || '/' || coalesce("After"->>'status', '-')
                FROM "AuditEntries" WHERE "RecordType" = 'relationship' AND "OperationType" = 'Update'
                """,
                ct));
    }

    [Fact]
    public async Task An_external_id_points_at_its_person_by_a_foreign_key_once_the_database_is_migrated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        Guid person = Guid.CreateVersion7();
        Guid source = Guid.CreateVersion7();
        Guid citation = Guid.CreateVersion7();
        Guid personId = Guid.CreateVersion7();
        Guid citationId = Guid.CreateVersion7();

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("AddPlaceNotes", ct);
        }

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Persons" ("Id", "Sex", "CreatedAt") VALUES (@person, 'unknown', now());
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES (@source, 'Baptisms', 'baptisms', now());
            INSERT INTO "Citations" ("Id", "SourceId", "CreatedAt") VALUES (@citation, @source, now());
            INSERT INTO "ExternalIds" ("Id", "RecordType", "RecordId", "System", "Value", "CreatedAt", "DeletedAt") VALUES
                (@personId, 'person', @person, 'familysearch', 'LZ6M-QX4', now(), NULL),
                (@citationId, 'citation', @citation, 'familysearch', '1:1:REC', now(), now());
            """,
            ct,
            ("person", person),
            ("source", source),
            ("citation", citation),
            ("personId", personId),
            ("citationId", citationId));

        await using (KapwaDbContext db = new TestDatabase(connectionString).CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(null, ct);
        }

        // The person's external ID keeps its person; the deleted one taken off a citation is gone.
        Assert.Equal(
            [$"{personId}/{person}/LZ6M-QX4"],
            await testDb.QueryStringsAsync("""SELECT "Id"::text || '/' || "PersonId"::text || '/' || "Value" FROM "ExternalIds" """, ct));

        // The database refuses an external ID whose person does not exist.
        await Assert.ThrowsAnyAsync<Exception>(() => testDb.ExecuteAsync(
            """
            INSERT INTO "ExternalIds" ("Id", "PersonId", "System", "Value", "CreatedAt")
            VALUES (@id, @missing, 'familysearch', 'G4K2-8PN', now());
            """,
            ct,
            ("id", Guid.CreateVersion7()),
            ("missing", Guid.CreateVersion7())));
    }
}
