using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Evidence;
using Kapwa.Core.ExternalIds;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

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
            new NewSource($"Libro-{id}", Holdings: [new NewHolding($"Archivo-{id}")]),
            new NewCitation(Film: "F", ImageNumber: "1", EntryNumber: "9"),
            Names:
            [
                new NewCitationName("ana", "Ana", "niña", Person: new NewCitationPerson("Ana")),
                new NewCitationName("pedro", "Pedro", "padrino"),
                new NewCitationName("rosa", "Rosa", Person: new NewCitationPerson("Rosa")),
            ],
            Facts: [new NewCitationFact("baptism", [new NewCitationFactParticipant("ana", "child")])],
            Relationships: [new NewCitationRelationship("rosa", "ana")]);

        SourceBundleResult result = await scope.ServiceProvider.GetRequiredService<EvidenceService>().AddSourceBundleAsync(actor, bundle, null, ct);
        CitationService citations = scope.ServiceProvider.GetRequiredService<CitationService>();
        CitationView view = (await citations.GetAsync(actor, result.CitationId, ct))!;

        Assert.Equal($"Libro-{id}", view.Source.Untrusted.Title);
        Assert.Equal([$"Archivo-{id}"], view.Source.Holdings.Select(h => h.Untrusted.RepositoryName).ToArray());
        Assert.Equal("9", view.Untrusted.EntryNumber);
        Assert.Equal(["Ana", "Pedro", "Rosa"], view.Names.Select(n => n.Untrusted.NameAsWritten).ToArray());
        Assert.Equal([0, 1, 2], view.Names.Select(n => n.Position).ToArray());
        Assert.Equal("niña", view.Names[0].Untrusted.Description);
        Assert.Null(view.Names[1].Person);
        Assert.Equal(result.Names[0].PersonId, view.Names[0].Person!.PersonId);
        Assert.Equal("Ana", view.Names[0].Person!.Untrusted.NameAsWritten);

        Assert.Equal(["fact", "relationship"], view.Cites.Select(c => c.TargetType).ToArray());
        Assert.Equal(["baptism", "parent_child"], view.Cites.Select(c => c.ConclusionType).ToArray());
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
    public async Task A_citation_reads_with_its_locator_and_each_copy_with_its_repository_and_holding_link()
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
            new NewSource($"Libro-{id}", Holdings: [new NewHolding($"Parish B-{id}", Url: "https://parish.example/b")]),
            new NewCitation(
                ExternalId: new NewExternalId("familysearch", $"1:1:READ-{id}"),
                Locator: "f. 153v, no. 85",
                Repositories:
                [
                    new NewCitationRepository($"Parish B-{id}", Locator: "p. 4"),
                    new NewCitationRepository($"Archive A-{id}", Url: "https://archive.example/85"),
                ]),
            Names: [new NewCitationName("ana", "Ana", Person: new NewCitationPerson("Ana"))]);
        SourceBundleResult result = await scope.ServiceProvider.GetRequiredService<EvidenceService>().AddSourceBundleAsync(actor, bundle, null, ct);

        CitationView view = (await scope.ServiceProvider.GetRequiredService<CitationService>().GetAsync(actor, result.CitationId, ct))!;

        Assert.Equal("f. 153v, no. 85", view.Untrusted.Locator);
        Assert.Equal(
            [($"Archive A-{id}", null, "https://archive.example/85", null), ($"Parish B-{id}", "p. 4", null, "https://parish.example/b")],
            view.Repositories.Select(r => (r.Untrusted.RepositoryName, r.Untrusted.Locator, r.Untrusted.Url, r.Untrusted.HoldingUrl)).ToArray());
        Assert.All(view.Repositories, r =>
        {
            Assert.NotEqual(Guid.Empty, r.Id);
            Assert.NotEqual(Guid.Empty, r.HoldingId);
            Assert.NotEqual(Guid.Empty, r.RepositoryId);
        });
        Assert.Equal(view.Source.Holdings.Single(h => h.Untrusted.RepositoryName == $"Parish B-{id}").Id, view.Repositories[1].HoldingId);
        Assert.Equal(view.Source.Holdings.Single(h => h.Untrusted.RepositoryName == $"Parish B-{id}").RepositoryId, view.Repositories[1].RepositoryId);

        CitationListItem listed = (await scope.ServiceProvider.GetRequiredService<BrowseService>().CitationsAsync(actor, $"Libro-{id}", 10, ct)).Results.Single();
        Assert.Equal("f. 153v, no. 85", listed.Untrusted.Locator);

        PersonView person = (await scope.ServiceProvider.GetRequiredService<PersonService>().GetAsync(actor, result.Names[0].PersonId!.Value, ct))!;
        CitationLocatorView named = Assert.Single(person.NamedIn).Locator!;
        Assert.Equal("f. 153v, no. 85", named.Untrusted.Locator);
        Assert.Equal(
            [($"Archive A-{id}", null, "https://archive.example/85", null), ($"Parish B-{id}", "p. 4", null, "https://parish.example/b")],
            named.Repositories.Select(r => (r.Untrusted.RepositoryName, r.Untrusted.Locator, r.Untrusted.Url, r.Untrusted.HoldingUrl)).ToArray());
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

    [Fact]
    public async Task A_citation_read_carries_each_cited_fact_and_relationship_in_full_and_how_many_citations_cite_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement baptismRead = await WebTestClient.GetOkAsync(web, $"/api/citations/{baptism.CitationId}", ct);
        JsonElement[] cites = baptismRead.GetProperty("cites").EnumerateArray().ToArray();

        JsonElement baptismFact = cites.Single(c => c.GetProperty("conclusionType").GetString() == "baptism");
        JsonElement fact = baptismFact.GetProperty("fact");
        Assert.False(fact.GetProperty("untrusted").TryGetProperty("dateAsWritten", out _));
        Assert.Equal("1917-10-14", fact.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(JsonValueKind.Null, fact.GetProperty("place").ValueKind);
        JsonElement participant = Assert.Single(fact.GetProperty("participants").EnumerateArray());
        Assert.Equal("child", participant.GetProperty("role").GetString());
        Assert.Equal(baptism.Persons["child"], participant.GetProperty("personId").GetGuid());
        Assert.Equal(1, baptismFact.GetProperty("citedByCount").GetInt32());

        JsonElement residence = cites.Single(c =>
            c.GetProperty("conclusionType").GetString() == "residence"
            && c.GetProperty("fact").GetProperty("participants")[0].GetProperty("personId").GetGuid() == baptism.Persons["father"]);
        JsonElement place = residence.GetProperty("fact").GetProperty("place");
        Assert.Equal("Jandig", place.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.NotEqual(Guid.Empty, place.GetProperty("id").GetGuid());

        static JsonElement ParentLink(JsonElement[] all, Guid from, Guid to) => all.Single(c =>
            c.GetProperty("targetType").GetString() == "relationship"
            && c.GetProperty("persons")[0].GetProperty("personId").GetGuid() == from
            && c.GetProperty("persons")[1].GetProperty("personId").GetGuid() == to);

        JsonElement grandfatherToFather = ParentLink(cites, baptism.Persons["paternalGrandfather"], baptism.Persons["father"]);
        Assert.Equal("birth", grandfatherToFather.GetProperty("relationship").GetProperty("relationshipType").GetString());
        Assert.Equal("proven", grandfatherToFather.GetProperty("relationship").GetProperty("status").GetString());
        Assert.Equal(2, grandfatherToFather.GetProperty("citedByCount").GetInt32());
        Assert.Equal(1, ParentLink(cites, baptism.Persons["father"], baptism.Persons["child"]).GetProperty("citedByCount").GetInt32());

        JsonElement marriageRead = await WebTestClient.GetOkAsync(web, $"/api/citations/{marriage.CitationId}", ct);
        JsonElement birthCite = Assert.Single(
            marriageRead.GetProperty("cites").EnumerateArray(),
            c => c.GetProperty("conclusionType").GetString() == "birth"
                && c.GetProperty("fact").GetProperty("participants")[0].GetProperty("personId").GetGuid() == marriage.Persons["groom"]);
        Assert.Equal(1, birthCite.GetProperty("citedByCount").GetInt32());
    }

    [Fact]
    public async Task A_source_and_a_citation_s_source_list_the_holdings_oldest_first()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        await scope.ServiceProvider.GetRequiredService<UserService>().CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        SourceBundleResult result = await scope.ServiceProvider.GetRequiredService<EvidenceService>().AddSourceBundleAsync(
            actor,
            new SourceBundle(null, new NewSource($"Libro-{id}"), new NewCitation(Film: "F", ImageNumber: "1", EntryNumber: "9"), [new NewCitationName("ana", "Ana")]),
            null,
            ct);
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult attached = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateRepositoryOperation("zeta", $"Zeta-{id}"),
                    new CreateHoldingOperation("hz", Id(result.SourceId), Ref("zeta"), "original register"),
                ]),
            ct);
        BatchResult second = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateRepositoryOperation("alpha", $"Alpha-{id}"),
                    new CreateHoldingOperation("ha", Id(result.SourceId), Ref("alpha")),
                ]),
            ct);
        await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateSourceOperation("other", $"Otro-{id}"),
                    new CreateRepositoryOperation("third", $"Third-{id}"),
                    new CreateHoldingOperation("ht", Ref("other"), Ref("third")),
                ]),
            ct);

        CitationView citation = (await scope.ServiceProvider.GetRequiredService<CitationService>().GetAsync(actor, result.CitationId, ct))!;
        SourcePageView page = (await scope.ServiceProvider.GetRequiredService<BrowseService>().SourceAsync(actor, result.SourceId, ct))!;

        foreach (IReadOnlyList<HoldingView> holdings in new[] { citation.Source.Holdings, page.Holdings })
        {
            Assert.Equal(
                [
                    (attached.Results[1].RecordId, attached.Results[0].RecordId, $"Zeta-{id}", "original register"),
                    (second.Results[1].RecordId, second.Results[0].RecordId, $"Alpha-{id}", null),
                ],
                holdings.Select(h => (h.Id, h.RepositoryId, h.Untrusted.RepositoryName, h.Untrusted.Note)).ToArray());
        }
    }

    [Fact]
    public async Task A_source_a_citation_s_source_and_a_repository_read_with_each_holding_s_url()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using ServiceProvider provider = TestServices.Build(database.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        string id = Guid.NewGuid().ToString("N");
        await scope.ServiceProvider.GetRequiredService<UserService>().CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        SourceBundleResult result = await scope.ServiceProvider.GetRequiredService<EvidenceService>().AddSourceBundleAsync(
            actor,
            new SourceBundle(null, new NewSource($"Libro-{id}"), new NewCitation(Film: "F", ImageNumber: "1", EntryNumber: "9"), [new NewCitationName("ana", "Ana")]),
            null,
            ct);
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();
        static RecordRef Ref(string name) => new(null, name);
        static RecordRef Id(Guid value) => new(value, null);

        BatchResult written = await executor.ExecuteAsync(
            actor,
            new BatchRequest(
                [
                    new CreateRepositoryOperation("first", $"First-{id}", null, "https://archive.example/"),
                    new CreateRepositoryOperation("second", $"Second-{id}"),
                    new CreateHoldingOperation("h1", Id(result.SourceId), Ref("first"), null, "https://example.org/catalog/1"),
                    new CreateHoldingOperation("h2", Id(result.SourceId), Ref("second")),
                ]),
            ct);
        Guid firstRepository = written.Results[0].RecordId;
        Guid secondRepository = written.Results[1].RecordId;

        CitationView citation = (await scope.ServiceProvider.GetRequiredService<CitationService>().GetAsync(actor, result.CitationId, ct))!;
        SourcePageView page = (await scope.ServiceProvider.GetRequiredService<BrowseService>().SourceAsync(actor, result.SourceId, ct))!;
        foreach (IReadOnlyList<HoldingView> holdings in new[] { citation.Source.Holdings, page.Holdings })
        {
            Assert.Equal(["https://example.org/catalog/1", null], holdings.Select(h => h.Untrusted.Url).ToArray());
        }

        RepositoryService repositories = scope.ServiceProvider.GetRequiredService<RepositoryService>();
        RepositoryPageView first = (await repositories.GetAsync(actor, firstRepository, ct))!;
        Assert.Equal("https://archive.example/", first.Untrusted.Url);
        Assert.Equal("https://example.org/catalog/1", Assert.Single(first.Sources).Untrusted.Url);
        RepositoryPageView second = (await repositories.GetAsync(actor, secondRepository, ct))!;
        Assert.Null(second.Untrusted.Url);
        Assert.Null(Assert.Single(second.Sources).Untrusted.Url);
    }
}