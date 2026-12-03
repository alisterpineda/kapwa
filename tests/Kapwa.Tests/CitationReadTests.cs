using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Evidence;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class CitationReadTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_citation_lists_its_names_with_their_people_and_the_facts_and_relationships_that_cite_it()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        await scope.ServiceProvider.GetRequiredService<UserService>().CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        SourceBundle bundle = new(
            null,
            new NewSource($"Libro-{id}", RepositoryName: $"Archivo-{id}"),
            new NewCitation(Film: "F", ImageNumber: "1", EntryNumber: "9"),
            Names:
            [
                new NewEntryName("ana", "Ana", "niña", Person: new NewEntryPerson("Ana")),
                new NewEntryName("pedro", "Pedro", "padrino"),
                new NewEntryName("rosa", "Rosa", Person: new NewEntryPerson("Rosa")),
            ],
            Facts: [new NewEntryFact("baptism", [new NewEntryFactParticipant("ana", "child")], Quote: "bautizó")],
            Relationships: [new NewEntryRelationship("parent_child", "rosa", "ana", Quote: "hija de")]);

        SourceBundleResult result = await scope.ServiceProvider.GetRequiredService<EvidenceService>().AddSourceBundleAsync(actor, bundle, null, ct);
        CitationService citations = scope.ServiceProvider.GetRequiredService<CitationService>();
        CitationView view = (await citations.GetAsync(actor, result.CitationId, ct))!;

        Assert.Equal($"Libro-{id}", view.Source.Untrusted.Title);
        Assert.Equal($"Archivo-{id}", view.Source.Untrusted.RepositoryName);
        Assert.Equal("9", view.Untrusted.EntryNumber);
        Assert.Equal(["Ana", "Pedro", "Rosa"], view.Names.Select(n => n.Untrusted.NameAsWritten).ToArray());
        Assert.Equal([0, 1, 2], view.Names.Select(n => n.Position).ToArray());
        Assert.Equal("niña", view.Names[0].Untrusted.Description);
        Assert.Null(view.Names[1].Person);
        Assert.Equal(result.Names[0].PersonId, view.Names[0].Person!.PersonId);
        Assert.Equal("Ana", view.Names[0].Person!.Untrusted.NameAsWritten);

        Assert.Equal(["fact", "relationship"], view.Cites.Select(c => c.TargetType).ToArray());
        Assert.Equal(["baptism", "parent_child"], view.Cites.Select(c => c.ConclusionType).ToArray());
        Assert.Equal(["bautizó", "hija de"], view.Cites.Select(c => c.Untrusted.Quote).ToArray());
        Assert.Equal(result.Facts[0].FactId, view.Cites[0].TargetId);
        Assert.Equal(["Ana"], view.Cites[0].Persons.Select(p => p.Untrusted.NameAsWritten).ToArray());
        Assert.Equal(["Rosa", "Ana"], view.Cites[1].Persons.Select(p => p.Untrusted.NameAsWritten).ToArray());
        Assert.All(view.Cites, c => Assert.False(c.TargetDeleted));

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            Fact fact = await db.Facts.SingleAsync(f => f.Id == result.Facts[0].FactId, ct);
            fact.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        view = (await citations.GetAsync(actor, result.CitationId, ct))!;
        CitedConclusionView deleted = view.Cites[0];
        Assert.True(deleted.TargetDeleted);
        Assert.Null(deleted.ConclusionType);
        Assert.Empty(deleted.Persons);
    }

    [Fact]
    public async Task A_citation_is_read_by_a_user_who_did_not_write_it()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        await scope.ServiceProvider.GetRequiredService<UserService>().CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        SourceBundle bundle = new(null, new NewSource($"Libro-{id}"), new NewCitation(Film: "F", ImageNumber: "1", EntryNumber: "112"), Names: []);
        SourceBundleResult loaded = await scope.ServiceProvider.GetRequiredService<EvidenceService>().AddSourceBundleAsync(actor, bundle, null, ct);
        await scope.ServiceProvider.GetRequiredService<UserService>().CreateAsync($"other-{id}", ct);
        Actor other = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"other-{id}", ct);

        CitationService citations = scope.ServiceProvider.GetRequiredService<CitationService>();
        CitationView? written = await citations.GetAsync(actor, loaded.CitationId, ct);
        CitationView? view = await citations.GetAsync(other, loaded.CitationId, ct);

        Assert.NotNull(view);
        Assert.Equal(written!.Id, view.Id);
        Assert.Equal(written.Source.Untrusted.Title, view.Source.Untrusted.Title);
    }
}