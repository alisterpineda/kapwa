namespace Kapwa.Api.Security;

public static class SecurityHeaders
{
    private const string FrameAncestorsPolicy = "frame-ancestors 'none'";

    // No page of Kapwa's is ever meant to sit in a frame. A response that sets its own policy, such as a stored
    // file's, keeps it; every other response gets one that refuses framing.
    public static IApplicationBuilder UseFrameProtection(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            HttpResponse response = context.Response;
            response.OnStarting(() =>
            {
                response.Headers.XFrameOptions = "DENY";
                if (!response.Headers.ContainsKey("Content-Security-Policy"))
                {
                    response.Headers.ContentSecurityPolicy = FrameAncestorsPolicy;
                }

                return Task.CompletedTask;
            });

            await next();
        });
}