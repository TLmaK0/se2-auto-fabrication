namespace Se2AutoFabrication.Core;

/// <summary>
/// The last blueprint the player held for placement, remembered for one session only. Fed by
/// periodic samples of what is held; a sample from another session (or none: unloaded) forgets it.
/// Not thread-safe: the plugin only touches it on the engine thread. Game-independent.
/// </summary>
/// <typeparam name="TSession">The session, compared by reference.</typeparam>
/// <typeparam name="TBlueprint">A lightweight blueprint identity, never its loaded grid.</typeparam>
public sealed class LastHeld<TSession, TBlueprint>
    where TSession : class
    where TBlueprint : class
{
    private TSession? _session;
    private TBlueprint? _last;

    /// <summary>One sample: what <paramref name="session"/> holds right now (null when nothing).</summary>
    public void Observe(TSession? session, TBlueprint? held)
    {
        if (!ReferenceEquals(session, _session))
        {
            _session = session;
            _last = null;
        }
        if (session is not null && held is not null) _last = held;
    }

    /// <summary>The last blueprint held in <paramref name="session"/>, or null when none was.</summary>
    public TBlueprint? For(TSession? session) =>
        session is not null && ReferenceEquals(session, _session) ? _last : null;
}

/// <summary>Lets a per-frame caller sample at most once per interval. Game-independent.</summary>
public sealed class SampleThrottle(long intervalMs)
{
    private long? _next;

    /// <summary>True when a sample is due at <paramref name="nowMs"/> (a monotonic clock); then starts the next interval.</summary>
    public bool Due(long nowMs)
    {
        if (_next is { } next && nowMs < next) return false;
        _next = nowMs + intervalMs;
        return true;
    }
}
