using Kapwa.Core;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

// A tree of its own, written and read through the services as one editor.
public sealed class TestTree(ServiceProvider provider, AsyncServiceScope scope, Actor actor, CancellationToken ct) : IAsyncDisposable
{
    private readonly TestCreates _creates = new(scope.ServiceProvider);

    public Actor Actor => actor;

    public static async Task<TestTree> CreateAsync(PostgresFixture postgres, CancellationToken ct)
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        ServiceProvider provider = TestServices.Build(database.ConnectionString);
        AsyncServiceScope scope = provider.CreateAsyncScope();
        return new TestTree(provider, scope, await TestActors.CreateAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct), ct);
    }

    public T Get<T>()
        where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    public Task<Guid> PersonAsync(string name, string sex) => TestTrees.AddPersonAsync(scope.ServiceProvider, actor, name, sex, ct);

    public async Task ParentsAsync(Guid child, params Guid[] parents)
    {
        foreach (Guid parent in parents)
        {
            await _creates.RelationshipAsync(actor, new NewRelationship(parent, child), ct);
        }
    }

    public async Task FactAsync(string type, string? date, params (Guid Person, string Role)[] people) =>
        await _creates.FactAsync(actor, new NewFact(type, [.. people.Select(p => new NewFactParticipant(p.Person, p.Role))], Date: date), ct);

    public async Task<Guid> MatchAsync(Guid person, Guid other) =>
        (await Get<PossibleMatchService>().CreateAsync(actor, new NewPossibleMatch(person, other), ct)).PossibleMatchId;

    public Task SetStatusAsync(Guid possibleMatchId, string? status) =>
        Get<PossibleMatchService>().UpdateAsync(actor, possibleMatchId, new PossibleMatchEdit(status), ct);

    public async ValueTask DisposeAsync()
    {
        await scope.DisposeAsync();
        await provider.DisposeAsync();
    }
}
