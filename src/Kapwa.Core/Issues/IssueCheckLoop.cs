namespace Kapwa.Core.Issues;

public enum IssueCheckOutcome { Failed, Unchanged, Changed }

// Decides when the tree is checked for issues, and runs one check at a time. It waits for writes to go quiet, but not for
// long, and also checks at startup and at midnight UTC, since what is an issue can change with the date alone. It knows
// nothing of how a check is made, and what it keeps is in memory only, so a restart starts it over.
public sealed class IssueCheckLoop(TimeProvider clock)
{
    // How long after the newest write, and at most how long after the oldest, a check is due.
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);

    // The wait before a failed check is tried again, which doubles with each failure in a row.
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongestRetry = TimeSpan.FromMinutes(5);

    // Guards every field below.
    private readonly Lock _lock = new();

    // The callers waiting for a check to cover the writes up to a number.
    private readonly List<(long Number, TaskCompletionSource Covered)> _waiting = [];

    // The number of writes signalled, the number the last check that succeeded covers, and the highest a caller asked to
    // have covered at once. Nothing is covered at first, not even no writes, so the loop starts behind.
    private long _written;
    private long _covered = -1;
    private long _asked = -1;

    // When the first write since the last check began came, and when the newest write came, as timestamps of the clock.
    private long? _oldestAt;
    private long _newestAt;

    private DateTimeOffset? _checkedAt;

    // Completed to make the loop work out again when the next check is due.
    private TaskCompletionSource? _wake;

    // When the last check that succeeded began; null until one has.
    public DateTimeOffset? CheckedAt
    {
        get
        {
            lock (_lock)
            {
                return _checkedAt;
            }
        }
    }

    // Whether something was written that no check has covered, or none has run yet.
    public bool IsBehind
    {
        get
        {
            lock (_lock)
            {
                return _written > _covered;
            }
        }
    }

    public void TreeChanged()
    {
        lock (_lock)
        {
            _written++;
            _newestAt = clock.GetTimestamp();
            _oldestAt ??= _newestAt;
            _wake?.TrySetResult();
        }
    }

    // Asks for a check at once and answers true when one has covered every write so far, or false after atMost.
    public async Task<bool> CatchUpAsync(TimeSpan atMost, CancellationToken ct)
    {
        (long Number, TaskCompletionSource Covered) caller;
        lock (_lock)
        {
            if (_covered >= _written)
            {
                return true;
            }

            caller = (_written, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            _waiting.Add(caller);
            _asked = _written;
            _wake?.TrySetResult();
        }

        try
        {
            await caller.Covered.Task.WaitAsync(atMost, clock, ct);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        finally
        {
            lock (_lock)
            {
                _waiting.Remove(caller);
            }
        }
    }

    // Runs until stopping. Changed is called after a check that changed the list has been recorded.
    public async Task RunAsync(Func<CancellationToken, Task<IssueCheckOutcome>> check, Func<Task> changed, CancellationToken stopping)
    {
        TimeSpan retry = FirstRetry;
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                long covering;
                DateTimeOffset began;
                lock (_lock)
                {
                    covering = _written;
                    began = clock.GetUtcNow();
                    _oldestAt = null;
                }

                IssueCheckOutcome outcome = await check(stopping);
                if (outcome == IssueCheckOutcome.Failed)
                {
                    // Nothing cuts this wait short, and the next try follows it directly.
                    await Task.Delay(retry, clock, stopping);
                    retry = TimeSpan.FromTicks(Math.Min(retry.Ticks * 2, LongestRetry.Ticks));
                    continue;
                }

                retry = FirstRetry;
                Record(covering, began);
                if (outcome == IssueCheckOutcome.Changed)
                {
                    await changed();
                }

                await WaitUntilDueAsync(stopping);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
    }

    private void Record(long covering, DateTimeOffset began)
    {
        lock (_lock)
        {
            _covered = covering;
            _checkedAt = began;
            foreach ((long number, TaskCompletionSource covered) in _waiting)
            {
                if (number <= covering)
                {
                    covered.TrySetResult();
                }
            }
        }
    }

    private async Task WaitUntilDueAsync(CancellationToken stopping)
    {
        while (true)
        {
            Task woken;
            TimeSpan wait;
            lock (_lock)
            {
                // Made under the same lock as the wait is worked out, so a write or a caller after this one wakes it.
                _wake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                woken = _wake.Task;
                wait = UntilDue();
            }

            if (wait <= TimeSpan.Zero)
            {
                return;
            }

            // Cancelled after an early wake, so the timer does not run on.
            using CancellationTokenSource timer = CancellationTokenSource.CreateLinkedTokenSource(stopping);

            // Rounded up, since a delay drops what is less than a millisecond and would then end before the check is due.
            Task delay = Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(wait.TotalMilliseconds)), clock, timer.Token);
            await Task.WhenAny(woken, delay);
            await timer.CancelAsync();
            stopping.ThrowIfCancellationRequested();
        }
    }

    // How long until the next check is due, after one that succeeded. Called under the lock.
    private TimeSpan UntilDue()
    {
        if (_written <= _covered)
        {
            // No longer than a day, so that a clock set far back does not ask for a longer wait than a delay can be.
            TimeSpan untilMidnight = _checkedAt!.Value.UtcDateTime.Date.AddDays(1) - clock.GetUtcNow().UtcDateTime;
            return untilMidnight < TimeSpan.FromDays(1) ? untilMidnight : TimeSpan.FromDays(1);
        }

        if (_asked > _covered)
        {
            return TimeSpan.Zero;
        }

        // Writes are timed by timestamps, which go on when the clock's date is held still.
        TimeSpan quiet = Quiet - clock.GetElapsedTime(_newestAt);
        TimeSpan longest = LongestWait - clock.GetElapsedTime(_oldestAt!.Value);
        return quiet < longest ? quiet : longest;
    }
}
