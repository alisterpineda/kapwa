using Kapwa.Core;
using Kapwa.Core.Batches;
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
            return value is TreeView view ? (T)(object)(view with { Name = "projected" }) : value;
        }
    }
}