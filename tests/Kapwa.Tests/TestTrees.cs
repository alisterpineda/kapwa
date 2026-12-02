using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests;

public static class TestTrees
{
    /// <summary>Creates a user <c>owner-&lt;id&gt;</c> and a tree <c>tree-&lt;id&gt;</c> that user owns.</summary>
    public static async Task<(Actor Actor, Guid TreeId)> NewTreeAsync(IServiceProvider services, string id, CancellationToken ct)
    {
        await services.GetRequiredService<UserService>().CreateAsync($"owner-{id}", ct);
        Actor actor = await TestActors.ReadWriteAsync(services, $"owner-{id}", ct);
        BatchResult tree = await services.GetRequiredService<TreeService>().CreateAsync(actor, $"tree-{id}", null, ct);
        return (actor, tree.TreeId);
    }

    public static async Task<Guid> AddPersonAsync(IServiceProvider services, Actor actor, Guid treeId, string name, string sex, CancellationToken ct) =>
        (await services.GetRequiredService<ConclusionService>().CreateAsync(
            actor, treeId, new NewConclusion("person", new NewPerson(name, sex), null, null), null, ct)).Id;
}