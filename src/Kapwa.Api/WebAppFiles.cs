using System.IO.Compression;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;

namespace Kapwa.Api;

// How the built web app's files are sent: compressed, and kept by the browser when their names carry a hash.
public static partial class WebAppFiles
{
    private const string IndexFile = "index.html";

    // Shared by the files asked for by name and the fallback page, which is the index file at every address of the app.
    private static readonly StaticFileOptions Options = new() { OnPrepareResponse = SetCacheControl };

    // EnableForHttps stays off, which is what keeps an API answer uncompressed: over https the static files opt in for
    // themselves (StaticFileOptions.HttpsCompression) and nothing else does. A secret in a compressed https answer can be
    // guessed from the answer's size (the BREACH attack). The MIME types, which no API answer has, are the second guard,
    // and the only one when Kapwa sees plain http.
    // A file's compressed and plain copies share one ETag, which HTTP says should differ. That does no harm for these files,
    // which browsers ask for whole.
    public static IServiceCollection AddWebAppCompression(this IServiceCollection services) =>
        services
            .AddResponseCompression(o =>
            {
                o.MimeTypes = ["text/javascript", "text/css", "image/svg+xml", "text/html"];
                o.Providers.Add<BrotliCompressionProvider>();
                o.Providers.Add<GzipCompressionProvider>();
            })
            .Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Optimal)
            .Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Optimal);

    public static IApplicationBuilder UseWebAppFiles(this IApplicationBuilder app) =>
        app.UseResponseCompression().UseStaticFiles(Options);

    // Every address with no endpoint of its own is a page of the app, unless it looks like a file.
    public static IEndpointConventionBuilder MapWebAppPages(this IEndpointRouteBuilder app) =>
        app.MapFallbackToFile(IndexFile, Options).AllowAnonymous();

    // The index file names the current build's files, so it is checked with the server every time. A file with a hash in its
    // name never changes under that name, so the browser keeps it. Any other file is left to the browser.
    private static void SetCacheControl(StaticFileResponseContext context)
    {
        // The fallback route sets the path to the index file's.
        string path = context.Context.Request.Path.Value ?? "";
        if (path == $"/{IndexFile}")
        {
            context.Context.Response.Headers.CacheControl = "no-cache";
        }
        else if (HashedFile().IsMatch(path))
        {
            context.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        }
    }

    // The names Angular's build gives its scripts and stylesheets, at the web root. A hash can hold - and _.
    [GeneratedRegex(@"^/(main|chunk|styles)-[A-Za-z0-9_-]{8}\.(js|css)$")]
    private static partial Regex HashedFile();
}