using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests;

public static class TestTrees
{
    public static async Task<Guid> AddPersonAsync(IServiceProvider services, Actor actor, string name, string sex, CancellationToken ct) =>
        (await services.GetRequiredService<ConclusionService>().CreateAsync(
            actor, new NewConclusion("person", new NewPerson(name, sex), null, null), null, ct)).Id;
}