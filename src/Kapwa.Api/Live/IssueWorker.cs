using Kapwa.Core.Issues;

using Microsoft.AspNetCore.SignalR;

namespace Kapwa.Api.Live;

// Checks the tree for issues for as long as the host runs, when the loop says a check is due, and tells the open tabs of
// viewers, editors and admins when a check changed the list.
public sealed class IssueWorker(
    IssueCheckLoop loop, IServiceScopeFactory scopes, IHubContext<LiveHub> hub, ILogger<IssueWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        loop.RunAsync(CheckAsync, () => TellFullReadersAsync(stoppingToken), stoppingToken);

    // Nothing but the host stopping leaves this, since what leaves the loop stops the host. A check that fails leaves the
    // stored list as it was.
    private async Task<IssueCheckOutcome> CheckAsync(CancellationToken stopping)
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            bool changed = await scope.ServiceProvider.GetRequiredService<IssueCheck>().RunAsync(stopping);
            return changed ? IssueCheckOutcome.Changed : IssueCheckOutcome.Unchanged;
        }
        catch (Exception e) when (e is not OperationCanceledException || !stopping.IsCancellationRequested)
        {
            logger.LogError(e, "Checking the tree for issues failed. It is tried again.");
            return IssueCheckOutcome.Failed;
        }
    }

    // A send that fails is only logged: the list is stored already, and a tab reads it again when it next loads it.
    private async Task TellFullReadersAsync(CancellationToken stopping)
    {
        try
        {
            await hub.Clients.Group(LiveHub.FullReaders).SendAsync(LiveHub.IssuesChanged, stopping);
        }
        catch (Exception e) when (e is not OperationCanceledException || !stopping.IsCancellationRequested)
        {
            logger.LogError(e, "Telling the open tabs that the issues changed failed.");
        }
    }
}
