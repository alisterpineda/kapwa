namespace Kapwa.Core.Writes;

// The steps of one write, run in order inside a write run. A service reads the database while it builds the plan and
// writes only when the plan runs; Ids holds the IDs the steps made, under the keys the service gave them.
internal sealed class WritePlan
{
    private readonly List<Func<CancellationToken, Task>> steps = [];

    public WritePlan()
    {
        Ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
    }

    private WritePlan(Dictionary<string, Guid> ids)
    {
        Ids = ids;
    }

    public Dictionary<string, Guid> Ids { get; }

    // A plan whose steps are held apart until Append takes them in; the IDs its steps make are this plan's.
    public WritePlan Detached() => new(Ids);

    public void Append(WritePlan detached) => steps.AddRange(detached.steps);

    public void Add(Func<CancellationToken, Task> step) => steps.Add(step);

    public async Task RunAsync(CancellationToken ct)
    {
        foreach (Func<CancellationToken, Task> step in steps)
        {
            await step(ct);
        }
    }
}
