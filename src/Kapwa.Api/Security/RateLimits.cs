using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;

namespace Kapwa.Api.Security;

// One limit on /api and /mcp: a fixed one-minute window per signed-in user, and per client address for
// everyone else. Everything outside them is never limited: health checks, the web app's files, /signin-oidc
// and the protected-resource metadata.
public static class RateLimits
{
    public const string UserPermitLimitSetting = "RateLimiting:User:PermitLimit";
    public const string VisitorPermitLimitSetting = "RateLimiting:Visitor:PermitLimit";
    public const int DefaultUserPermitLimit = 1000;
    public const int DefaultVisitorPermitLimit = 300;

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static IServiceCollection AddKapwaRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        int userPermitLimit = PermitLimit(configuration, UserPermitLimitSetting, DefaultUserPermitLimit);
        int visitorPermitLimit = PermitLimit(configuration, VisitorPermitLimitSetting, DefaultVisitorPermitLimit);

        return services.AddRateLimiter(o =>
        {
            // A partition's limiter is made once per key and kept, so a user's key and an address's key
            // must never be equal: each carries its kind in front.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                PathString path = context.Request.Path;
                if (!path.StartsWithSegments("/api") && !path.StartsWithSegments("/mcp"))
                {
                    return RateLimitPartition.GetNoLimiter("unlimited");
                }

                string? userId = context.User.Identity?.IsAuthenticated == true
                    ? context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    : null;
                return userId is not null
                    ? RateLimitPartition.GetFixedWindowLimiter("user:" + userId, _ => WindowOf(userPermitLimit))
                    : RateLimitPartition.GetFixedWindowLimiter("address:" + ClientAddress(context), _ => WindowOf(visitorPermitLimit));
            });
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (context, ct) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
                {
                    SetRetryAfter(context.HttpContext.Response, retryAfter);
                }

                await context.HttpContext.Response.WriteAsJsonAsync(
                    new { code = "rate_limited", message = "Too many requests. Wait a moment and try again." }, ct);
            };
        });
    }

    // The cookie is the default scheme, so UseAuthentication leaves a request that carries only an MCP token
    // without a user. The bearer check here puts that user on the request before the limiter counts it; the
    // handler keeps its result for the request, so authorization does not validate the token again.
    public static WebApplication UseKapwaRateLimits(this WebApplication app, bool mcpAuthEnabled)
    {
        if (mcpAuthEnabled)
        {
            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/mcp")
                    && context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    AuthenticateResult result = await context.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
                    if (result.Succeeded)
                    {
                        context.User = result.Principal;
                    }
                }

                await next();
            });
        }

        app.UseRateLimiter();
        return app;
    }

    private static FixedWindowRateLimiterOptions WindowOf(int permitLimit) => new()
    {
        PermitLimit = permitLimit,
        Window = Window,
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    // Says in whole seconds, rounded up, when a refused caller may try again.
    internal static void SetRetryAfter(HttpResponse response, TimeSpan wait) =>
        response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

    internal static string ClientAddress(HttpContext context)
    {
        IPAddress? address = context.Connection.RemoteIpAddress;
        if (address is null)
        {
            return "unknown";
        }

        return TrustedProxies.InIPv4Form(address).ToString();
    }

    // The client's address, or over IPv6 the /64 network it is in: one connection usually has a whole /64, so a count per
    // address would let a caller start again by changing to another one.
    internal static string ClientNetwork(HttpContext context)
    {
        IPAddress? address = context.Connection.RemoteIpAddress;
        return address is { AddressFamily: AddressFamily.InterNetworkV6, IsIPv4MappedToIPv6: false }
            ? TrustedProxies.NetworkOf(address, 64).ToString()
            : ClientAddress(context);
    }

    // A blank value means the setting is not set.
    private static int PermitLimit(IConfiguration configuration, string setting, int defaultLimit)
    {
        string? value = configuration[setting];
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultLimit;
        }

        return int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int limit) && limit >= 1
            ? limit
            : throw new InvalidOperationException(
                $"Configuration value '{setting}' must be a whole number of at least 1, not '{value}'.");
    }
}
