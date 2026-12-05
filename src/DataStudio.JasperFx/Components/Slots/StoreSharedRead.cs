using DataStudio.Database.Services;

namespace DataStudio.StoreKit.Components.Slots;

/// <summary>
/// One read that several instances of a module's slot component share: the Overview's health tile and its Health region ask the same question of the same sweep on the same tick, and this keeps
/// them to one answer instead of two. The kit holds no health vocabulary, so the answer is whatever the module's component asks for.
/// </summary>
/// <remarks>
/// <para>
/// The page owns one and hands it to every instance as the slot's <c>Shared</c> parameter (an <see cref="object" />: a public component parameter cannot be an internal type). A read is reused for as
/// long as it is for the same scope and the same <c>Reload</c> (the visitor's Refresh), and either the page's <c>Refresh</c> (its poll tick) has not moved or the interval has not passed - so a tick
/// reads again only once per interval, however many instances ask, and a Refresh reads again at once.
/// </para>
/// <para>Not thread-safe, and not meant to be: every member is used on the circuit's renderer.</para>
/// </remarks>
internal sealed class StoreSharedRead
{
    private readonly TimeProvider clock;
    private Read? current;

    /// <summary>Makes a shared read.</summary>
    /// <param name="clock">The clock the interval is measured on.</param>
    public StoreSharedRead(TimeProvider? clock = null) => this.clock = clock ?? TimeProvider.System;

    /// <summary>How many reads were started: what a test counts, one per tick however many instances ask.</summary>
    public int Started { get; private set; }

    /// <summary>The answer for the scope, starting a read only when the one held is not fit to share.</summary>
    /// <typeparam name="T">What the module's component reads.</typeparam>
    /// <param name="scope">The scope the answer is for.</param>
    /// <param name="refresh">The page's poll tick.</param>
    /// <param name="reload">The page's number for the visitor's Refresh.</param>
    /// <param name="interval">How long a read answers the ticks that come after it.</param>
    /// <param name="read">Reads, when a read is due.</param>
    /// <param name="force">Reads even when one could be shared (a Retry).</param>
    public Task<T> ReadAsync<T>(StudioScope scope, long refresh, long reload, TimeSpan interval, Func<Task<T>> read, bool force = false)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(read);

        DateTimeOffset now = clock.GetUtcNow();

        if (!force
            && current is { } held
            && held.Task is Task<T> shared
            && !shared.IsCanceled
            && held.Scope == scope
            && held.Reload == reload
            && (held.Refresh == refresh || now - held.At < interval))
        {
            return shared;
        }

        Task<T> started = read();
        current = new Read(scope, refresh, reload, now, started);
        Started++;

        return started;
    }

    private sealed record Read(StudioScope Scope, long Refresh, long Reload, DateTimeOffset At, Task Task);
}
