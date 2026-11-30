using Kapwa.Core;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests;

public static class TestServices
{
    public static ServiceProvider Build(string connectionString, Action<IServiceCollection>? overrides = null)
    {
        ServiceCollection services = new();
        overrides?.Invoke(services);
        services.AddKapwaCore(connectionString);
        return services.BuildServiceProvider();
    }
}