using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

using FactRow = Kapwa.Core.Model.Fact;

namespace Kapwa.Tests.Integration.Core;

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
    public async Task The_baseline_is_the_first_migration()
    {
        await using KapwaDbContext db = postgres.CreateDbContext();

        // A database stopped at an earlier first migration must not pass as up to date,
        // so the baseline's ID is later than every migration it replaced.
        string baseline = db.Database.GetMigrations().First();
        Assert.EndsWith("_Initial", baseline);
        Assert.True(
            string.CompareOrdinal(baseline[..14], "20261218141032") > 0,
            $"The baseline {baseline} is not later than the migrations it replaced.");
    }

    [Fact]
    public async Task Place_coordinates_require_a_valid_pair_at_the_database_level()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();

        Place lyon = new() { Name = "Lyon", Latitude = 45.764000m, Longitude = 4.835700m, CreatedAt = now };
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Places.AddRange(lyon, new Place { Name = "Nowhere", CreatedAt = now });
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Place stored = await db.Places.SingleAsync(p => p.Id == lyon.Id, ct);
            Assert.Equal((45.764000m, 4.835700m), (stored.Latitude, stored.Longitude));
        }

        foreach ((decimal? latitude, decimal? longitude) in new (decimal?, decimal?)[] { (45m, null), (null, 4m), (91m, 0m), (-91m, 0m), (0m, 181m), (0m, -181m) })
        {
            await using KapwaDbContext db = database.CreateDbContext();
            db.Places.Add(new Place { Name = "Refused", Latitude = latitude, Longitude = longitude, CreatedAt = now });
            DbUpdateException refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
            Assert.Equal(PostgresErrorCodes.CheckViolation, Assert.IsType<PostgresException>(refused.InnerException).SqlState);
        }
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
    public async Task A_citation_holds_one_translation_per_language_while_live()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Source source = new() { Title = "Source A", CreatedAt = now };
        Citation citation = NewCitation(source, "5");
        Citation other = NewCitation(source, "6");

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Sources.Add(source);
            db.Citations.AddRange(citation, other);
            await db.SaveChangesAsync(ct);
        }

        Assert.Equal(
            1,
            await testDb.CountAsync(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name = 'Citations'
                  AND column_name = 'Transcription' AND is_nullable = 'YES'
                """,
                ct));

        CitationTranslation first = new() { CitationId = citation.Id, Language = "es", Text = "Uno", CreatedAt = now };
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationTranslations.Add(first);
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationTranslations.Add(new() { CitationId = citation.Id, Language = "es", Text = "Dos", CreatedAt = now });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationTranslations.Add(new() { CitationId = citation.Id, Language = "en", Text = "One", CreatedAt = now });
            db.CitationTranslations.Add(new() { CitationId = other.Id, Language = "es", Text = "Uno", CreatedAt = now });
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            (await db.CitationTranslations.SingleAsync(t => t.Id == first.Id, ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.CitationTranslations.Add(new() { CitationId = citation.Id, Language = "es", Text = "Tres", CreatedAt = now });
            await db.SaveChangesAsync(ct);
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
        Person other = NewPerson();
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
            db.Persons.AddRange(person, other);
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

        // Another person may carry the same one.
        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.ExternalIds.Add(NewExternalId(other.Id, "L1", now));
            await db.SaveChangesAsync(ct);
        }


        await using (KapwaDbContext db = database.CreateDbContext())
        {
            (await db.ExternalIds.SingleAsync(e => e.PersonId == person.Id, ct)).DeletedAt = now;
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
            Assert.Equal(2, await db.ExternalIds.CountAsync(ct));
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

        List<string> holdings = await ColumnsAsync(testDb, "Holdings", ct);
        Assert.Contains("SourceId", holdings);
        Assert.Contains("RepositoryId", holdings);
        Assert.Contains("Note", holdings);
        Assert.Contains("Notes", await ColumnsAsync(testDb, "Repositories", ct));
    }

    [Fact]
    public async Task Sources_citations_and_memos_hold_whether_they_are_private()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);

        Assert.All(
            await Task.WhenAll(new[] { "Sources", "Citations", "Memos" }.Select(t => ColumnsAsync(testDb, t, ct))),
            columns => Assert.Contains("IsPrivate", columns));
    }

    [Fact]
    public async Task An_issue_is_stored_once()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        static StoredIssue NewIssue(string key) => new()
        {
            Key = key,
            Kind = "fact_before_birth",
            Fingerprint = new string('0', 64),
            RecordType = "person",
            RecordId = Guid.CreateVersion7(),
        };

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.StoredIssues.AddRange(NewIssue("one"), NewIssue("other"));
            await db.SaveChangesAsync(ct);
        }

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.StoredIssues.Add(NewIssue("one"));
            DbUpdateException refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
            Assert.Equal("IX_Issues_Key", Assert.IsType<PostgresException>(refused.InnerException).ConstraintName);
        }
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
                "CitationTranslations",
                "Citations",
                "DataProtectionKeys",
                "DismissedIssues",
                "ExternalIds",
                "FactParticipants",
                "Facts",
                "Holdings",
                "InstanceSettings",
                "IssueRecords",
                "Issues",
                "Media",
                "MemoLinks",
                "Memos",
                "NameParts",
                "PersonLives",
                "PersonNames",
                "Persons",
                "PlaceNames",
                "Places",
                "PossibleMatches",
                "Relationships",
                "Repositories",
                "SharedPasswords",
                "SourceFileHoldings",
                "Sources",
                "UserPreferences",
                "Users",
            ],
            tables);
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
    public async Task The_database_refuses_an_external_id_whose_person_does_not_exist()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);
        Guid person = Guid.CreateVersion7();

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Persons" ("Id", "Sex", "CreatedAt") VALUES (@person, 'unknown', now());
            INSERT INTO "ExternalIds" ("Id", "PersonId", "System", "Value", "CreatedAt")
            VALUES (@id, @person, 'familysearch', 'LZ6M-QX4', now());
            """,
            ct,
            ("person", person),
            ("id", Guid.CreateVersion7()));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "ExternalIds" """, ct));

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => testDb.ExecuteAsync(
            """
            INSERT INTO "ExternalIds" ("Id", "PersonId", "System", "Value", "CreatedAt")
            VALUES (@id, @missing, 'familysearch', 'G4K2-8PN', now());
            """,
            ct,
            ("id", Guid.CreateVersion7()),
            ("missing", Guid.CreateVersion7())));
        Assert.Equal("23503", refused.SqlState);
    }

    [Fact]
    public async Task The_database_refuses_a_second_live_link_from_a_citation_to_the_same_fact()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);
        Guid source = Guid.CreateVersion7();
        Guid citation = Guid.CreateVersion7();
        Guid fact = Guid.CreateVersion7();
        Guid first = Guid.CreateVersion7();

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Sources" ("Id", "Title", "SearchText", "CreatedAt") VALUES (@source, 'Baptisms', 'baptisms', now());
            INSERT INTO "Citations" ("Id", "SourceId", "CreatedAt") VALUES (@citation, @source, now());
            INSERT INTO "Facts" ("Id", "Type", "Order", "CreatedAt") VALUES (@fact, 'birth', 0, now());
            INSERT INTO "CitationLinks" ("Id", "CitationId", "Position", "FactId", "CreatedTarget", "CreatedAt")
            VALUES (@first, @citation, 0, @fact, false, now());
            """,
            ct,
            ("source", source),
            ("citation", citation),
            ("fact", fact),
            ("first", first));

        const string SecondLink =
            """
            INSERT INTO "CitationLinks" ("Id", "CitationId", "Position", "FactId", "CreatedTarget", "CreatedAt")
            VALUES (@id, @citation, 1, @fact, false, now());
            """;

        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => testDb.ExecuteAsync(
            SecondLink,
            ct,
            ("id", Guid.CreateVersion7()),
            ("citation", citation),
            ("fact", fact)));
        Assert.Equal("23505", refused.SqlState);

        await testDb.ExecuteAsync("""UPDATE "CitationLinks" SET "DeletedAt" = now() WHERE "Id" = @first""", ct, ("first", first));
        await testDb.ExecuteAsync(SecondLink, ct, ("id", Guid.CreateVersion7()), ("citation", citation), ("fact", fact));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "CitationLinks" WHERE "DeletedAt" IS NULL""", ct));
    }

    [Fact]
    public async Task A_user_row_written_with_no_role_has_the_role_none()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        TestDb testDb = new(database.ConnectionString);
        Guid user = Guid.CreateVersion7();

        await testDb.ExecuteAsync(
            """
            INSERT INTO "Users" ("Id", "UserName", "NormalizedUserName", "AccessFailedCount", "EmailConfirmed", "LockoutEnabled", "PhoneNumberConfirmed", "TwoFactorEnabled", "CreatedAt")
            VALUES (@id, 'plain', 'PLAIN', 0, false, false, false, false, now())
            """,
            ct,
            ("id", user));

        Assert.Equal(
            [nameof(UserRole.None)],
            await testDb.QueryStringsAsync("""SELECT "Role" FROM "Users" """, ct));
    }

    private static Task<List<string>> ColumnsAsync(TestDb testDb, string table, CancellationToken ct) => testDb.QueryStringsAsync(
        $"SELECT column_name FROM information_schema.columns WHERE table_name = '{table}'", ct);
}
