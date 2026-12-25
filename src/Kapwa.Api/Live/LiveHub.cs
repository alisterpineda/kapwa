using Kapwa.Api.Auth;
using Kapwa.Core;

using Microsoft.AspNetCore.SignalR;

namespace Kapwa.Api.Live;

// The connection an open tab keeps to the API. The tabs of viewers, editors and admins are told over it that the list of
// issues changed, and every tab learns from its reconnecting that the API was restarted, as an upgrade does, and then looks
// for a newer build of the web app.
// Who may connect is checked when a connection opens and not again, so one outlasts a role taken away or public access
// turned off, and one whose role was taken away stays in the group of full readers until the next connection. The hub has no
// methods for a client to call, so its requests need no antiforgery token.
public sealed class LiveHub : Hub
{
    public const string Path = "/api/hubs/live";

    // The group holding the connections of viewers, editors and admins.
    public const string FullReaders = "full-readers";

    // Sent with no arguments: a tab reads again what it shows, with its own access.
    public const string IssuesChanged = "issuesChanged";

    // A tab that reconnects has a new connection, which joins here again.
    public override async Task OnConnectedAsync()
    {
        if (ActorClaims.AudienceOf(Context.User) == Audience.Full)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, FullReaders, Context.ConnectionAborted);
        }

        await base.OnConnectedAsync();
    }
}

public static class LiveHubEndpoints
{
    // Whoever may read the tree may connect, someone with no session included while public access is on.
    public static IEndpointRouteBuilder MapLiveHub(this IEndpointRouteBuilder app)
    {
        app.MapHub<LiveHub>(LiveHub.Path).RequireAuthorization(KapwaPolicies.TreeRead);
        return app;
    }
}
