using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Core;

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
        Actor owner = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);
        TestCreates creates = new(scope.ServiceProvider);
        CreatePersonResult created = await creates.PersonAsync(
            owner, new NewPerson("Ana", "female"), ct);
        Guid personId = created.PersonId;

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
        Actor owner = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);
        Guid citationId = default;
        await TestWrites.RunAsync(
            scope.ServiceProvider,
            owner,
            async (writes, token) =>
            {
                Guid source = await writes.CreateSourceAsync($"Libro-{id}", null, null, token);
                citationId = await writes.CreateCitationAsync(source, new CitationValues("no. 7", null, null, null), token);
            },
            ct);

        CitationView? view = await scope.ServiceProvider.GetRequiredService<CitationService>().GetAsync(owner, citationId, ct);

        Assert.Equal("no. 7", view?.Untrusted.Locator);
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
        Actor owner = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);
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
        Actor owner = await TestActors.ForUserAsync(scope.ServiceProvider, $"owner-{id}", ct);
        CreatePersonResult created = await new TestCreates(scope.ServiceProvider).PersonAsync(
            owner, new NewPerson("Ana", "female"), ct);

        SearchResult result = await scope.ServiceProvider.GetRequiredService<SearchService>()
            .SearchAsync(owner, "person", "ana", 20, ct);

        Assert.Equal(owner, recorder.Actor);
        SearchResult received = Assert.IsType<SearchResult>(recorder.Received);
        Assert.Equal(created.PersonId, Assert.Single(received.Results).Id);
        Assert.Equal(received, result);
    }

    private sealed class RecordingProjection : IReadProjection
    {
        public Actor? Actor { get; private set; }

        public object? Received { get; private set; }

        public T? Project<T>(AudienceRules rules, T value)
        {
            Actor = rules.Actor;
            Received = value;
            return value switch
            {
                PersonView person => (T)(object)(person with { Sex = "other" }),
                _ => value,
            };
        }
    }
}