using Kapwa.Core.Issues;

namespace Kapwa.Api.Live;

// Checks the tree for issues for as long as the host runs, when the loop says a check is due.
public sealed class IssueWorker(IssueCheckLoop loop, IServiceScopeFactory scopes, ILogger<IssueWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        loop.RunAsync(CheckAsync, () => Task.CompletedTask, stoppingToken);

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
}
