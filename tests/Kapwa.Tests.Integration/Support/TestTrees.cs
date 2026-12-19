using Kapwa.Core;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

public static class TestTrees
{
    public static async Task<Guid> AddPersonAsync(IServiceProvider services, Actor actor, string name, string sex, CancellationToken ct) =>
        (await new TestCreates(services).PersonAsync(actor, new NewPerson(name, sex), ct)).PersonId;
}