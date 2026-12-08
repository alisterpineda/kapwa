using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests;

public class ReadProjectionTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Person_reads_pass_through_the_projection()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        RecordingProjection recorder = new();

        await using ServiceProvider provider = TestServices.Build(
            database.ConnectionString,
            services => services.AddSingleton<IReadProjection>(recorder));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await new UserService(scope.ServiceProvider.GetRequiredService<KapwaDbContext>(), TimeProvider.System).CreateAsync($"owner-{id}", ct);
        Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        ConclusionService conclusions = scope.ServiceProvider.GetRequiredService<ConclusionService>();
        CreateConclusionResult created = await conclusions.CreateAsync(
            owner, new NewConclusion("person", new NewPerson("Ana", "female"), null, null), null, ct);
        Guid personId = created.Id;

        PersonView? view = await scope.ServiceProvider.GetRequiredService<PersonService>().GetAsync(owner, personId, ct);

        Assert.Equal("other", view?.Sex);
        Assert.Equal(owner, recorder.Actor);
        PersonView received = Assert.IsType<PersonView>(recorder.Received);
        Assert.Equal((personId, "female"), (received.Id, received.Sex));
    }

    [Fact]
    public async Task Citation_reads_pass_through_the_projection()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        RecordingProjection recorder = new();

        await using ServiceProvider provider = TestServices.Build(
            database.ConnectionString,
            services => services.AddSingleton<IReadProjection>(recorder));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await new UserService(scope.ServiceProvider.GetRequiredService<KapwaDbContext>(), TimeProvider.System).CreateAsync($"owner-{id}", ct);
        Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        BatchResult evidence = await scope.ServiceProvider.GetRequiredService<BatchExecutor>().ExecuteAsync(
            owner,
            new BatchRequest(
                [
                    new CreateSourceOperation("s", $"Libro-{id}"),
                    new CreateCitationOperation("cit", new RecordRef(null, "s"), null, null, null, "7", "F", "1", null, null),
                ]),
            ct);
        Guid citationId = evidence.Results[1].RecordId;

        CitationView? view = await scope.ServiceProvider.GetRequiredService<CitationService>().GetAsync(owner, citationId, ct);

        Assert.Equal("7", view?.Untrusted.EntryNumber);
        Assert.Equal(owner, recorder.Actor);
        CitationView received = Assert.IsType<CitationView>(recorder.Received);
        Assert.Equal(citationId, received.Id);
    }

    [Fact]
    public async Task Pedigree_reads_pass_through_the_projection()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        RecordingProjection recorder = new();

        await using ServiceProvider provider = TestServices.Build(
            database.ConnectionString,
            services => services.AddSingleton<IReadProjection>(recorder));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await new UserService(scope.ServiceProvider.GetRequiredService<KapwaDbContext>(), TimeProvider.System).CreateAsync($"owner-{id}", ct);
        Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        Guid personId = await TestTrees.AddPersonAsync(scope.ServiceProvider, owner, "Ana", "female", ct);

        PedigreeView? view = await scope.ServiceProvider.GetRequiredService<PedigreeService>().GetAsync(owner, personId, PedigreeService.DefaultGenerations, ct);

        Assert.Equal(owner, recorder.Actor);
        PedigreeView received = Assert.IsType<PedigreeView>(recorder.Received);
        Assert.Equal(personId, received.RootPersonId);
        Assert.Equal(received, view);
    }

    [Fact]
    public async Task Search_results_pass_through_the_projection()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        RecordingProjection recorder = new();

        await using ServiceProvider provider = TestServices.Build(
            database.ConnectionString,
            services => services.AddSingleton<IReadProjection>(recorder));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await new UserService(scope.ServiceProvider.GetRequiredService<KapwaDbContext>(), TimeProvider.System).CreateAsync($"owner-{id}", ct);
        Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        CreateConclusionResult created = await scope.ServiceProvider.GetRequiredService<ConclusionService>().CreateAsync(
            owner, new NewConclusion("person", new NewPerson("Ana", "female"), null, null), null, ct);

        SearchResult result = await scope.ServiceProvider.GetRequiredService<SearchService>()
            .SearchAsync(owner, "person", "ana", 20, ct);

        Assert.Equal(owner, recorder.Actor);
        SearchResult received = Assert.IsType<SearchResult>(recorder.Received);
        Assert.Equal(created.Id, Assert.Single(received.Results).Id);
        Assert.Equal(received, result);
    }

    private sealed class RecordingProjection : IReadProjection
    {
        public Actor? Actor { get; private set; }

        public object? Received { get; private set; }

        public T Project<T>(Actor actor, T value)
        {
            Actor = actor;
            Received = value;
            return value switch
            {
                PersonView person => (T)(object)(person with { Sex = "other" }),
                _ => value,
            };
        }
    }
}