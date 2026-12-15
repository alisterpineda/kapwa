using Kapwa.Core;
using Kapwa.Core.Media;

using Microsoft.Extensions.DependencyInjection;

namespace Kapwa.Tests;

public static class TestServices
{
    public static ServiceProvider Build(string connectionString, Action<IServiceCollection>? overrides = null)
    {
        ServiceCollection services = new();
        overrides?.Invoke(services);
        services.AddKapwaCore(connectionString, StorageFolders.Resolve(NewStoragePath(), null, null));
        return services.BuildServiceProvider();
    }

    // A storage root no other test host shares.
    public static string NewStoragePath() =>
        Path.Combine(Path.GetTempPath(), "kapwa-storage-" + Guid.NewGuid().ToString("N"));

    // A media directory no other test host shares.
    public static string NewMediaPath() =>
        Path.Combine(Path.GetTempPath(), "kapwa-media-" + Guid.NewGuid().ToString("N"));
}