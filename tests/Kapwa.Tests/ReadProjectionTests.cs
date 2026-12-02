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
    public async Task Tree_reads_pass_through_the_projection_unchanged()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        RecordingProjection recorder = new();

        await using (ServiceProvider provider = TestServices.Build(
            postgres.ConnectionString,
            services => services.AddSingleton<IReadProjection>(recorder)))
        {
            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            await CreateUsersAsync(scope.ServiceProvider, id, ct);
            Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
            TreeService trees = scope.ServiceProvider.GetRequiredService<TreeService>();

            BatchResult created = await trees.CreateAsync(owner, $"Tree-{id}", null, ct);
            TreeView? view = await trees.GetAsync(owner, created.TreeId, ct);

            Assert.Equal("projected", view?.Name);
            Assert.Equal(owner, recorder.Actor);
            Assert.Equal(new TreeView(created.TreeId, $"Tree-{id}", 1), recorder.Received);
        }

        await using (ServiceProvider provider = TestServices.Build(postgres.ConnectionString))
        {
            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
            Actor other = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"other-{id}", ct);
            TreeService trees = scope.ServiceProvider.GetRequiredService<TreeService>();
            BatchResult created = await trees.CreateAsync(owner, $"Real-{id}", null, ct);

            Assert.Equal(new TreeView(created.TreeId, $"Real-{id}", 1), await trees.GetAsync(owner, created.TreeId, ct));
            Assert.Null(await trees.GetAsync(other, created.TreeId, ct));
        }
    }

    [Fact]
    public async Task Person_reads_pass_through_the_projection()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        RecordingProjection recorder = new();

        await using ServiceProvider provider = TestServices.Build(
            postgres.ConnectionString,
            services => services.AddSingleton<IReadProjection>(recorder));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await new UserService(scope.ServiceProvider.GetRequiredService<KapwaDbContext>(), TimeProvider.System).CreateAsync($"owner-{id}", ct);
        Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        BatchResult tree = await scope.ServiceProvider.GetRequiredService<TreeService>().CreateAsync(owner, $"Tree-{id}", null, ct);
        ConclusionService conclusions = scope.ServiceProvider.GetRequiredService<ConclusionService>();
        CreateConclusionResult created = await conclusions.CreateAsync(
            owner, tree.TreeId, new NewConclusion("person", new NewPerson("Ana", "female"), null, null), null, ct);
        Guid personId = created.Id;

        PersonView? view = await scope.ServiceProvider.GetRequiredService<PersonService>().GetAsync(owner, tree.TreeId, personId, ct);

        Assert.Equal("other", view?.Sex);
        Assert.Equal(owner, recorder.Actor);
        PersonView received = Assert.IsType<PersonView>(recorder.Received);
        Assert.Equal((personId, "female"), (received.Id, received.Sex));
    }

    [Fact]
    public async Task Citation_reads_pass_through_the_projection()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        RecordingProjection recorder = new();

        await using ServiceProvider provider = TestServices.Build(
            postgres.ConnectionString,
            services => services.AddSingleton<IReadProjection>(recorder));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await new UserService(scope.ServiceProvider.GetRequiredService<KapwaDbContext>(), TimeProvider.System).CreateAsync($"owner-{id}", ct);
        Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        BatchResult tree = await scope.ServiceProvider.GetRequiredService<TreeService>().CreateAsync(owner, $"Tree-{id}", null, ct);
        BatchResult evidence = await scope.ServiceProvider.GetRequiredService<BatchExecutor>().ExecuteAsync(
            owner,
            new BatchRequest(
                tree.TreeId,
                [
                    new CreateSourceOperation("s", $"Libro-{id}", null, null),
                    new CreateCitationOperation("cit", new RecordRef(null, "s"), null, null, null, "7", "F", "1", null, null, null, null),
                ]),
            ct);
        Guid citationId = evidence.Results[1].RecordId;

        CitationView? view = await scope.ServiceProvider.GetRequiredService<CitationService>().GetAsync(owner, tree.TreeId, citationId, ct);

        Assert.Equal("7", view?.Untrusted.EntryNumber);
        Assert.Equal(owner, recorder.Actor);
        CitationView received = Assert.IsType<CitationView>(recorder.Received);
        Assert.Equal(citationId, received.Id);
    }

    [Fact]
    public async Task Pedigree_reads_pass_through_the_projection()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        RecordingProjection recorder = new();

        await using ServiceProvider provider = TestServices.Build(
            postgres.ConnectionString,
            services => services.AddSingleton<IReadProjection>(recorder));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        (Actor owner, Guid treeId) = await TestTrees.NewTreeAsync(scope.ServiceProvider, id, ct);
        Guid personId = await TestTrees.AddPersonAsync(scope.ServiceProvider, owner, treeId, "Ana", "female", ct);

        PedigreeView? view = await scope.ServiceProvider.GetRequiredService<PedigreeService>().GetAsync(owner, treeId, personId, ct);

        Assert.Equal(owner, recorder.Actor);
        PedigreeView received = Assert.IsType<PedigreeView>(recorder.Received);
        Assert.Equal(personId, received.RootPersonId);
        Assert.Equal(received, view);
    }

    [Fact]
    public async Task Search_results_pass_through_the_projection()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        RecordingProjection recorder = new();

        await using ServiceProvider provider = TestServices.Build(
            postgres.ConnectionString,
            services => services.AddSingleton<IReadProjection>(recorder));
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await new UserService(scope.ServiceProvider.GetRequiredService<KapwaDbContext>(), TimeProvider.System).CreateAsync($"owner-{id}", ct);
        Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        BatchResult tree = await scope.ServiceProvider.GetRequiredService<TreeService>().CreateAsync(owner, $"Tree-{id}", null, ct);
        CreateConclusionResult created = await scope.ServiceProvider.GetRequiredService<ConclusionService>().CreateAsync(
            owner, tree.TreeId, new NewConclusion("person", new NewPerson("Ana", "female"), null, null), null, ct);

        SearchResult? result = await scope.ServiceProvider.GetRequiredService<SearchService>()
            .SearchAsync(owner, tree.TreeId, "person", "ana", 20, ct);

        Assert.Equal(owner, recorder.Actor);
        SearchResult received = Assert.IsType<SearchResult>(recorder.Received);
        Assert.Equal(created.Id, Assert.Single(received.Results).Id);
        Assert.Equal(received, result);
    }

    [Fact]
    public async Task A_conclusion_only_contradicted_by_a_claim_is_still_unsourced()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string id = Guid.NewGuid().ToString("N");
        await using ServiceProvider provider = TestServices.Build(postgres.ConnectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        await new UserService(scope.ServiceProvider.GetRequiredService<KapwaDbContext>(), TimeProvider.System).CreateAsync($"owner-{id}", ct);
        Actor owner = await TestActors.ReadWriteAsync(scope.ServiceProvider, $"owner-{id}", ct);
        Guid treeId = (await scope.ServiceProvider.GetRequiredService<TreeService>().CreateAsync(owner, $"Tree-{id}", null, ct)).TreeId;
        BatchExecutor executor = scope.ServiceProvider.GetRequiredService<BatchExecutor>();

        static RecordRef Ref(string name) => new(null, name);

        BatchOperation[] evidenceOperations =
        [
            new CreateSourceOperation("s", $"Register {id}", null, null),
            new CreateCitationOperation("cit", Ref("s"), null, null, null, "1", "F", "1", null, null, null, null),
            new CreateRecordPersonOperation("kid", Ref("cit"), 0, "Ana"),
            new CreateClaimOperation("baptism", Ref("cit"), 0, "baptism", null, null, null, null, "primary"),
            new CreateClaimParticipantOperation(null, Ref("baptism"), Ref("kid"), "child", null, true),
        ];
        BatchResult evidence = await executor.ExecuteAsync(owner, new BatchRequest(treeId, evidenceOperations), ct);
        Guid kid = evidence.Results[2].RecordId;
        Guid baptism = evidence.Results[3].RecordId;
        CreateConclusionResult person = await scope.ServiceProvider.GetRequiredService<ConclusionService>().CreateAsync(
            owner, treeId, new NewConclusion("person", new NewPerson("Ana", "female"), null, null), null, ct);
        await executor.ExecuteAsync(
            owner,
            new BatchRequest(treeId, [new CreateIdentityLinkOperation(null, new RecordRef(kid, null), new RecordRef(person.Id, null), "high", null)]),
            ct);
        CreateConclusionResult fact = await scope.ServiceProvider.GetRequiredService<ConclusionService>().CreateAsync(
            owner,
            treeId,
            new NewConclusion("fact", null, new NewFact("baptism", [new NewFactParticipant(person.Id, "child", null, true)]), null),
            null,
            ct);
        await executor.ExecuteAsync(
            owner,
            new BatchRequest(treeId, [new CreateSupportLinkOperation(null, new RecordRef(baptism, null), "fact", new RecordRef(fact.Id, null), "contradicts", null)]),
            ct);

        PersonView? view = await scope.ServiceProvider.GetRequiredService<PersonService>().GetAsync(owner, treeId, person.Id, ct);

        FactView shown = Assert.Single(view!.Facts);
        Assert.True(shown.Unsourced);
        Assert.Equal("contradicts", Assert.Single(shown.Support).Stance);
    }

    private static async Task CreateUsersAsync(IServiceProvider services, string id, CancellationToken ct)
    {
        UserService users = services.GetRequiredService<UserService>();
        await users.CreateAsync($"owner-{id}", ct);
        await users.CreateAsync($"other-{id}", ct);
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
                TreeView view => (T)(object)(view with { Name = "projected" }),
                PersonView person => (T)(object)(person with { Sex = "other" }),
                _ => value,
            };
        }
    }
}