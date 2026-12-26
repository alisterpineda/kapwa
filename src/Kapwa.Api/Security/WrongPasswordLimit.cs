namespace Kapwa.Api.Security;

// Limits how fast an address can guess a shared password: it gets 10 wrong ones in any 15 minutes. Over IPv6 the
// address it is given is a /64 network. The times are kept in memory, so a restart clears them. A fixed window would not
// do, since attempts on both sides of its end would let nearly twice as many through.
public sealed class WrongPasswordLimit(TimeProvider clock)
{
    private const int Attempts = 10;
    private static readonly TimeSpan Span = TimeSpan.FromMinutes(15);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<DateTimeOffset>> _counted = [];

    // Counts an attempt before its password is checked, so that a burst of requests at once cannot pass the limit. It
    // refuses an address that has used up its attempts, with how long it has to wait, and counts nothing then, so trying
    // again does not lengthen the wait.
    public bool TryBegin(string address, out DateTimeOffset at, out TimeSpan wait)
    {
        lock (_gate)
        {
            at = clock.GetUtcNow();
            wait = TimeSpan.Zero;
            Prune(at);
            if (!_counted.TryGetValue(address, out List<DateTimeOffset>? times))
            {
                _counted[address] = times = [];
            }

            if (times.Count >= Attempts)
            {
                wait = times.Min() + Span - at;
                return false;
            }

            times.Add(at);
            return true;
        }
    }

    // Takes back the attempt counted at this time, for a password that was right.
    public void Forgive(string address, DateTimeOffset at)
    {
        lock (_gate)
        {
            if (_counted.TryGetValue(address, out List<DateTimeOffset>? times) && times.Remove(at) && times.Count == 0)
            {
                _counted.Remove(address);
            }
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach ((string address, List<DateTimeOffset> times) in _counted)
        {
            times.RemoveAll(time => now - time >= Span);
            if (times.Count == 0)
            {
                // A Dictionary allows removal while it is being enumerated.
                _counted.Remove(address);
            }
        }
    }
}
