using Kapwa.Core;
using Kapwa.Core.Media;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests.Integration.Support;

public static class TestServices
{
    public static ServiceProvider Build(string connectionString, Action<IServiceCollection>? overrides = null)
    {
        ServiceCollection services = new();
        overrides?.Invoke(services);
        services.AddKapwaCore(connectionString, StorageFolders.Resolve(TestPaths.NewStoragePath(), null, null));
        return services.BuildServiceProvider();
    }
}
