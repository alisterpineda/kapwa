using Kapwa.Core;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests;

public static class TestServices
{
    public static ServiceProvider Build(string connectionString, Action<IServiceCollection>? overrides = null)
    {
        ServiceCollection services = new();
        overrides?.Invoke(services);
        services.AddKapwaCore(connectionString, NewMediaPath());
        return services.BuildServiceProvider();
    }

    // A media directory no other test host shares.
    public static string NewMediaPath() =>
        Path.Combine(Path.GetTempPath(), "kapwa-media-" + Guid.NewGuid().ToString("N"));
}