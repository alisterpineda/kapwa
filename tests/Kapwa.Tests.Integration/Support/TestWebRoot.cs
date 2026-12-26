using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kapwa.Tests.Integration.Support;

// A temporary folder to serve as the built web app, deleted when disposed.
public sealed class TestWebRoot : IDisposable
{
    public TestWebRoot() => Directory.CreateDirectory(Path);

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kapwa-webroot-" + Guid.NewGuid().ToString("N"));

    public Task WriteAsync(string fileName, string contents, CancellationToken ct) =>
        File.WriteAllTextAsync(System.IO.Path.Combine(Path, fileName), contents, ct);

    // The host with this folder as its web root, so it serves the files written here as the built web app.
    public WebApplicationFactory<Program> ServedBy(WebApplicationFactory<Program> factory) =>
        factory.WithWebHostBuilder(b => b.UseWebRoot(Path));

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
