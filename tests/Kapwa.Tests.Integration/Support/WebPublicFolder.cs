using System.Buffers.Binary;
using System.Net;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

// The web app's own public folder, whose files the built app serves as they are.
public static class WebPublicFolder
{
    // The host with the public folder as its web root, so it serves the icons without a build of the web app.
    public static WebApplicationFactory<Program> ServedBy(WebApplicationFactory<Program> factory) =>
        factory.WithWebHostBuilder(b => b.UseWebRoot(Path.Combine(RepositoryRoot.Find(), "src", "Kapwa.Web", "public")));

    // The size of the PNG served at the path, as "192x192".
    public static async Task<string> PngSizeAsync(HttpClient web, string path, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(path, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);

        // A PNG's header holds its width and then its height.
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(ct);
        return $"{BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16))}x{BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20))}";
    }
}
