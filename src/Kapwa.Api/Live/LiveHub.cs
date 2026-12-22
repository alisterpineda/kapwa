using Kapwa.Api.Auth;

using Microsoft.AspNetCore.SignalR;

namespace Kapwa.Api.Live;

// The connection an open tab keeps to the API. It carries no messages yet: a tab learns from its reconnecting that
// the API was restarted, as an upgrade does, and then looks for a newer build of the web app.
// Who may connect is checked when a connection opens and not again, so one outlasts a role taken away or public access
// turned off. The hub has no methods for a client to call, so its requests need no antiforgery token.
public sealed class LiveHub : Hub
{
    public const string Path = "/api/hubs/live";
}

public static class LiveHubEndpoints
{
    // Whoever may read the tree may connect, a visitor included while public access is on.
    public static IEndpointRouteBuilder MapLiveHub(this IEndpointRouteBuilder app)
    {
        app.MapHub<LiveHub>(LiveHub.Path).RequireAuthorization(KapwaPolicies.TreeRead);
        return app;
    }
}
