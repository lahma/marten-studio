namespace DataStudio.Marten.Tests.Support;

/// <summary>
/// A clock a test moves by hand, so a cache window - or a budget measured on a timer - can be tested without waiting for one.
/// </summary>
/// <remarks>
/// Hand-written rather than taken from <c>Microsoft.Extensions.TimeProvider.Testing</c>: the package
/// budget is complete (AGENTS.md hard rule 1) and this is small. It overrides <c>GetUtcNow</c> and
/// <c>CreateTimer</c>: a timer fires only when <see cref="Advance" /> moves the clock to or past its due time, on the thread that
/// called <see cref="Advance" />, outside the clock's lock; a periodic timer is re-armed; a timer created with an infinite
/// due time never fires until <c>Change</c> gives it one. A timer whose due time is zero fires on the next <see cref="Advance" />,
/// even by zero, not on creation. <c>GetTimestamp</c> stays the system's.
/// </remarks>
public sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
{
    private readonly object gate = new();
    private readonly List<FakeTimer> timers = [];
    private DateTimeOffset utcNow = now;

    public override DateTimeOffset GetUtcNow()
    {
        lock (gate)
        {
            return utcNow;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);

        FakeTimer timer = new(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Moves the clock forward, then fires every timer that is due, re-arming the periodic ones.</summary>
    public void Advance(TimeSpan by)
    {
        List<FakeTimer> due = [];

        lock (gate)
        {
            utcNow = utcNow.Add(by);

            foreach (FakeTimer timer in timers)
            {
                if (timer.DueAt is { } at && at <= utcNow)
                {
                    due.Add(timer);
                }
            }

            foreach (FakeTimer timer in due)
            {
                timer.Rearm(utcNow);
            }
        }

        foreach (FakeTimer timer in due)
        {
            timer.Fire();
        }
    }

    private sealed class FakeTimer(FakeTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan period = Timeout.InfiniteTimeSpan;
        private bool disposed;

        /// <summary>When the timer next fires, or <see langword="null" /> when it never will. Read under the owner's gate.</summary>
        public DateTimeOffset? DueAt { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan newPeriod)
        {
            lock (owner.gate)
            {
                if (disposed)
                {
                    return false;
                }

                period = newPeriod;
                DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : owner.utcNow + dueTime;

                if (!owner.timers.Contains(this))
                {
                    owner.timers.Add(this);
                }

                return true;
            }
        }

        /// <summary>Called under the owner's gate, once the timer has been found due: the next period, or never.</summary>
        public void Rearm(DateTimeOffset now)
        {
            DueAt = period > TimeSpan.Zero ? now + period : null;
        }

        /// <summary>Called outside the owner's gate.</summary>
        public void Fire()
        {
            lock (owner.gate)
            {
                if (disposed)
                {
                    return;
                }
            }

            callback(state);
        }

        public void Dispose()
        {
            lock (owner.gate)
            {
                disposed = true;
                DueAt = null;
                owner.timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
