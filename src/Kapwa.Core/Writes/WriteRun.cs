namespace Kapwa.Core.Writes;

// The write running in this scope: who makes it, the batch its audit rows share, and what its end still checks.
// TreeWriter sets it when a run opens and clears it when the run ends.
public sealed class WriteRun
{
    public Actor? Actor { get; set; }

    public Guid BatchId { get; set; }

    // The sequence the next audit row of the run takes.
    public int NextSequence { get; set; }

    // Whether the run saved a tree record, so it has a batch to report.
    public bool Wrote { get; set; }

    // Whether the run saved a record other than a dismissal of an issue, so there is something to check for issues again.
    public bool ChangedTree { get; set; }

    // Whether the run saved a record that people's lives are worked out from, so its end works them out again.
    public bool ChangedLives { get; set; }

    // The persons a name of whom the run removed, checked at its end for a name left.
    public HashSet<Guid> PersonsWhoLostAName { get; } = [];

    public bool Active => Actor is not null;

    internal void Start(Actor actor)
    {
        Clear();
        Actor = actor;
        BatchId = Guid.CreateVersion7();
    }

    internal void Clear()
    {
        Actor = null;
        BatchId = Guid.Empty;
        NextSequence = 0;
        Wrote = false;
        ChangedTree = false;
        ChangedLives = false;
        PersonsWhoLostAName.Clear();
    }
}
