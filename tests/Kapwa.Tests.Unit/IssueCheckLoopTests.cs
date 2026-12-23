using System.Threading.Channels;

using Kapwa.Core.Issues;

using Microsoft.Extensions.Time.Testing;

using Xunit;

namespace Kapwa.Tests.Unit;

public class IssueCheckLoopTests
{
    // How long to wait, in real time, for what the loop does next. Far more than it needs, so a loaded machine passes.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static readonly DateTimeOffset Start = new(2026, 3, 4, 12, 0, 0, TimeSpan.Zero);

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Checks_at_startup_and_again_at_midnight_UTC()
    {
        DateTimeOffset start = new(2026, 3, 4, 23, 0, 0, TimeSpan.Zero);
        await using Harness h = new(start);

        Check first = await h.NextCheckAsync();
        Assert.Equal(start, first.At);
        first.End(IssueCheckOutcome.Unchanged);
        Assert.Equal(TimeSpan.FromHours(1), await h.Clock.NextWaitAsync());

        h.Clock.Advance(TimeSpan.FromMinutes(59));
        h.AssertNoCheck();

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Check midnight = await h.NextCheckAsync();
        Assert.Equal(start.AddHours(1), midnight.At);
        midnight.End(IssueCheckOutcome.Failed);
        Assert.Equal(Seconds(5), await h.Clock.NextWaitAsync());

        h.Clock.Advance(Seconds(5));
        Check again = await h.NextCheckAsync();
        Assert.Equal(start.AddHours(1).AddSeconds(5), again.At);
        again.End(IssueCheckOutcome.Unchanged);
        Assert.Equal(TimeSpan.FromDays(1) - Seconds(5), await h.Clock.NextWaitAsync());
        h.AssertNoCheck();
    }

    [Fact]
    public async Task A_burst_of_writes_is_checked_within_ten_seconds_and_not_once_for_each()
    {
        await using Harness h = new(Start);
        await h.FinishStartupAsync();

        // A write each second from the first second to the twelfth, the first at the start.
        for (int second = 0; second < 10; second++)
        {
            h.Loop.TreeChanged();
            Assert.Equal(Seconds(Math.Min(2, 10 - second)), await h.Clock.NextWaitAsync());
            h.AssertNoCheck();
            h.Clock.Advance(Seconds(1));
        }

        Check during = await h.NextCheckAsync();
        Assert.Equal(Start.AddSeconds(10), during.At);
        during.End(IssueCheckOutcome.Unchanged);
        await h.Clock.NextWaitAsync();

        h.Loop.TreeChanged();
        Assert.Equal(Seconds(2), await h.Clock.NextWaitAsync());
        h.Clock.Advance(Seconds(1));
        h.Loop.TreeChanged();
        Assert.Equal(Seconds(2), await h.Clock.NextWaitAsync());
        h.Clock.Advance(Seconds(1));
        h.AssertNoCheck();

        h.Clock.Advance(Seconds(1));
        Check after = await h.NextCheckAsync();
        Assert.Equal(Start.AddSeconds(13), after.At);
        after.End(IssueCheckOutcome.Unchanged);
        await h.Clock.NextWaitAsync();
        Assert.False(h.Loop.IsBehind);
        h.AssertNoCheck();
    }

    [Fact]
    public async Task A_write_during_a_check_is_covered_by_another_and_no_two_overlap()
    {
        await using Harness h = new(Start);
        Check first = await h.NextCheckAsync();

        h.Loop.TreeChanged();
        h.Clock.Advance(Seconds(20));
        h.AssertNoCheck();
        first.End(IssueCheckOutcome.Unchanged);

        // The write has waited more than the longest quiet wait, so its check starts as soon as the first ends.
        Check second = await h.NextCheckAsync();
        Assert.Equal(Start.AddSeconds(20), second.At);
        Assert.True(h.Loop.IsBehind);

        h.Loop.TreeChanged();
        h.Clock.Advance(Seconds(1));
        h.AssertNoCheck();
        second.End(IssueCheckOutcome.Unchanged);
        Assert.Equal(Seconds(1), await h.Clock.NextWaitAsync());
        Assert.True(h.Loop.IsBehind);

        h.Clock.Advance(Seconds(1));
        Check third = await h.NextCheckAsync();
        third.End(IssueCheckOutcome.Unchanged);
        await h.Clock.NextWaitAsync();
        Assert.False(h.Loop.IsBehind);
        Assert.Equal(1, h.MostAtOnce);
    }

    [Fact]
    public async Task Says_the_list_changed_only_after_recording_the_check()
    {
        await using Harness h = new(Start);
        await h.FinishStartupAsync();
        Assert.Empty(h.Said);

        foreach (IssueCheckOutcome outcome in new[] { IssueCheckOutcome.Unchanged, IssueCheckOutcome.Failed })
        {
            h.Loop.TreeChanged();
            await h.Clock.NextWaitAsync();
            h.Clock.Advance(Seconds(2));
            (await h.NextCheckAsync()).End(outcome);
            await h.Clock.NextWaitAsync();
            Assert.Empty(h.Said);
        }

        h.Clock.Advance(Seconds(5));
        Check changed = await h.NextCheckAsync();
        changed.End(IssueCheckOutcome.Changed);
        await h.Clock.NextWaitAsync();

        (DateTimeOffset? checkedAt, bool behind) = Assert.Single(h.Said);
        Assert.Equal(changed.At, checkedAt);
        Assert.False(behind);
    }

    [Fact]
    public async Task A_failed_check_is_tried_again_with_growing_delays()
    {
        await using Harness h = new(Start);
        Assert.Null(h.Loop.CheckedAt);
        Assert.True(h.Loop.IsBehind);
        await h.FinishStartupAsync();

        h.Loop.TreeChanged();
        await h.Clock.NextWaitAsync();
        h.Clock.Advance(Seconds(2));
        Check check = await h.NextCheckAsync();

        foreach (int delay in new[] { 5, 10, 20, 40, 80, 160, 300, 300 })
        {
            check.End(IssueCheckOutcome.Failed);
            Assert.Equal(Seconds(delay), await h.Clock.NextWaitAsync());
            Assert.Equal(Start, h.Loop.CheckedAt);
            Assert.True(h.Loop.IsBehind);

            // Neither a write nor a caller waiting to catch up cuts the delay short.
            h.Loop.TreeChanged();
            Task<bool> caughtUp = h.Loop.CatchUpAsync(Seconds(1), Ct);
            await h.Clock.NextWaitAsync();
            h.Clock.Advance(Seconds(1));
            Assert.False(await caughtUp.WaitAsync(Limit, Ct));
            h.AssertNoCheck();

            h.Clock.Advance(Seconds(delay - 1));
            check = await h.NextCheckAsync();
        }

        check.End(IssueCheckOutcome.Unchanged);
        await h.Clock.NextWaitAsync();
        Assert.Equal(check.At, h.Loop.CheckedAt);
        Assert.False(h.Loop.IsBehind);

        // A success starts the delays over.
        h.Loop.TreeChanged();
        await h.Clock.NextWaitAsync();
        h.Clock.Advance(Seconds(2));
        (await h.NextCheckAsync()).End(IssueCheckOutcome.Failed);
        Assert.Equal(Seconds(5), await h.Clock.NextWaitAsync());
    }

    [Fact]
    public async Task Catching_up_skips_the_quiet_wait_and_gives_up_after_the_time_given()
    {
        await using Harness h = new(Start);
        await h.FinishStartupAsync();
        Assert.True(await h.Loop.CatchUpAsync(Seconds(10), Ct));

        h.Loop.TreeChanged();
        await h.Clock.NextWaitAsync();
        Task<bool> caughtUp = h.Loop.CatchUpAsync(Seconds(10), Ct);
        Assert.Equal(Seconds(10), await h.Clock.NextWaitAsync());
        Check check = await h.NextCheckAsync();
        Assert.Equal(Start, check.At);
        Assert.False(caughtUp.IsCompleted);
        check.End(IssueCheckOutcome.Unchanged);
        Assert.True(await caughtUp.WaitAsync(Limit, Ct));
        await h.Clock.NextWaitAsync();

        h.Loop.TreeChanged();
        await h.Clock.NextWaitAsync();
        Task<bool> givesUp = h.Loop.CatchUpAsync(Seconds(10), Ct);
        await h.Clock.NextWaitAsync();
        using CancellationTokenSource cancelled = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task<bool> abandoned = h.Loop.CatchUpAsync(Seconds(10), cancelled.Token);
        await h.Clock.NextWaitAsync();
        Check held = await h.NextCheckAsync();

        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned.WaitAsync(Limit, Ct));
        h.Clock.Advance(Seconds(9));
        Assert.False(givesUp.IsCompleted);
        h.Clock.Advance(Seconds(1));
        Assert.False(await givesUp.WaitAsync(Limit, Ct));
        Assert.True(h.Loop.IsBehind);
        held.End(IssueCheckOutcome.Unchanged);
    }

    // A check the loop started, which goes on until the test ends it.
    private sealed class Check(DateTimeOffset at)
    {
        private readonly TaskCompletionSource<IssueCheckOutcome> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DateTimeOffset At { get; } = at;

        public Task<IssueCheckOutcome> Outcome => _outcome.Task;

        public void End(IssueCheckOutcome outcome) => _outcome.SetResult(outcome);
    }

    // A fake clock that tells the test of each wait started on it, so the test moves time only once the wait is there.
    private sealed class WatchedClock(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private readonly Channel<TimeSpan> _waits = Channel.CreateUnbounded<TimeSpan>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            _waits.Writer.TryWrite(dueTime);
            return timer;
        }

        // How long the next wait not yet seen is for.
        public async Task<TimeSpan> NextWaitAsync() => await _waits.Reader.ReadAsync(Ct).AsTask().WaitAsync(Limit, Ct);
    }

    // A running loop with a check the test controls.
    private sealed class Harness : IAsyncDisposable
    {
        private readonly Channel<Check> _checks = Channel.CreateUnbounded<Check>();
        private readonly CancellationTokenSource _stopping = new();
        private readonly Task _running;
        private int _atOnce;

        public Harness(DateTimeOffset start)
        {
            Clock = new WatchedClock(start);
            Loop = new IssueCheckLoop(Clock);
            _running = Task.Run(() => Loop.RunAsync(RunCheckAsync, SayChangedAsync, _stopping.Token));
        }

        public WatchedClock Clock { get; }

        public IssueCheckLoop Loop { get; }

        public int MostAtOnce { get; private set; }

        // What the loop showed each time it said the list changed.
        public List<(DateTimeOffset? CheckedAt, bool IsBehind)> Said { get; } = [];

        public async Task<Check> NextCheckAsync() => await _checks.Reader.ReadAsync(Ct).AsTask().WaitAsync(Limit, Ct);

        public void AssertNoCheck() => Assert.False(_checks.Reader.TryPeek(out _), "A check started when none was due.");

        public async Task FinishStartupAsync()
        {
            (await NextCheckAsync()).End(IssueCheckOutcome.Unchanged);
            await Clock.NextWaitAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await _stopping.CancelAsync();
            await _running.WaitAsync(Limit);
            _stopping.Dispose();
        }

        private async Task<IssueCheckOutcome> RunCheckAsync(CancellationToken ct)
        {
            Check check = new(Clock.GetUtcNow());
            MostAtOnce = Math.Max(MostAtOnce, Interlocked.Increment(ref _atOnce));
            _checks.Writer.TryWrite(check);
            try
            {
                return await check.Outcome.WaitAsync(ct);
            }
            finally
            {
                Interlocked.Decrement(ref _atOnce);
            }
        }

        private Task SayChangedAsync()
        {
            Said.Add((Loop.CheckedAt, Loop.IsBehind));
            return Task.CompletedTask;
        }
    }
}
