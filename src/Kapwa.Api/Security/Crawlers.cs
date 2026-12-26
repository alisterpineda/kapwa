namespace Kapwa.Api.Security;

// Kapwa asks every search engine and crawler to stay out, whatever the settings: a header on every response
// and a disallow-all robots.txt. Neither blocks a bot that ignores them.
public static class Crawlers
{
    private const string NoIndexPolicy = "noindex, nofollow";
    private const string RobotsTxt = "User-agent: *\nDisallow: /\n";

    // Set when the response starts, as the frame protection is, so a static file, the app's fallback page and
    // an authorization or rate-limit refusal carry it too.
    public static IApplicationBuilder UseNoIndex(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            HttpResponse response = context.Response;
            response.OnStarting(() =>
            {
                response.Headers["X-Robots-Tag"] = NoIndexPolicy;
                return Task.CompletedTask;
            });

            await next();
        });

    // An endpoint and not a file in the web app's public folder, which UseWebAppFiles would serve ahead of it.
    public static IEndpointRouteBuilder MapRobotsTxt(this IEndpointRouteBuilder app)
    {
        app.MapGet("/robots.txt", () => Results.Text(RobotsTxt, "text/plain"))
            .AllowAnonymous()
            .ExcludeFromDescription();
        return app;
    }
}
