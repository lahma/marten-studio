using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Core.Logging;

/// <summary>
/// Logs an expected, repeatable state once per window per key (decision 5.4): a refusal by an ACL, an API a broker does not have, a
/// cluster that cannot be reached. A refusal is never a warning, and a page polling at five seconds must not write a line each time.
/// </summary>
/// <remarks>
/// The helper remembers at most <see cref="MaxKeys" /> keys. A key evicted before its window ended can answer "first" once more, which
/// is the side to err on: one more line, never one fewer.
/// </remarks>
internal sealed class KafkaLogOnce(TimeProvider timeProvider)
{
    /// <summary>The window: the same key is not logged again within it.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    /// <summary>The most keys the helper remembers at once.</summary>
    public const int MaxKeys = 1_024;

    private readonly ConcurrentDictionary<string, DateTimeOffset> lastLogged = new(StringComparer.Ordinal);

    /// <summary>Taken by every write, never by a read of a key inside its window; internal so that a test can hold it and prove that.</summary>
    internal readonly Lock Gate = new();

    /// <summary>How many keys are remembered right now, for a test and for nothing else.</summary>
    internal int Count => lastLogged.Count;

    /// <summary>Whether <paramref name="key" /> was not logged within the window; when it was not, the key is recorded as logged now.</summary>
    /// <param name="key">What is being logged: for example the cluster, the call and the resource.</param>
    public bool ShouldLog(string key) => Acquire(key);

    /// <summary>
    /// <see cref="LogLevel.Warning" /> the first time <paramref name="key" /> is seen within the window and <see cref="LogLevel.Debug" />
    /// afterwards: a cluster that cannot be reached is worth one warning, not one per poll.
    /// </summary>
    /// <param name="once">The window's owner.</param>
    /// <param name="key">What is being logged.</param>
    /// <remarks>
    /// Static, and named as the studios' <c>StudioLogThrottle.WarningOrDebug</c> is, because DataStudio.Kafka.Core cannot reference the
    /// Diagnostics assembly (the fence) and the log-level roster test recognises a throttle by that name.
    /// </remarks>
    public static LogLevel WarningOrDebug(KafkaLogOnce once, string key) => once.Acquire(key) ? LogLevel.Warning : LogLevel.Debug;

    /// <remarks>
    /// The read is lock-free: a key that is present and inside its window answers <c>false</c> after one <c>TryGetValue</c>, which is what the
    /// hot callers (a scan's payload and decoder calls, many a second for a key inside its window) pay. Every write is made under
    /// <see cref="Gate" />, which decides again from what is there now, so "first" is the write that happened and nothing else.
    /// A key that is new while the helper holds <see cref="MaxKeys" /> makes room first: every key whose window has passed is dropped, or,
    /// if none has, the one logged longest ago. That scan, of at most <see cref="MaxKeys" /> entries, is the whole cost the cap adds, and it
    /// is paid only when a new key arrives at a full helper.
    /// </remarks>
    private bool Acquire(string key)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        if (lastLogged.TryGetValue(key, out DateTimeOffset previous) && now - previous < Window)
        {
            return false;
        }

        lock (Gate)
        {
            if (lastLogged.TryGetValue(key, out previous))
            {
                if (now - previous < Window)
                {
                    return false;
                }
            }
            else if (lastLogged.Count >= MaxKeys)
            {
                MakeRoom(now);
            }

            lastLogged[key] = now;
            return true;
        }
    }

    /// <summary>Drops every key whose window has passed, and the one logged longest ago if that freed nothing. Called under <see cref="Gate" />.</summary>
    private void MakeRoom(DateTimeOffset now)
    {
        string? oldest = null;
        DateTimeOffset oldestAt = DateTimeOffset.MaxValue;
        bool removed = false;

        foreach (KeyValuePair<string, DateTimeOffset> pair in lastLogged)
        {
            if (now - pair.Value >= Window)
            {
                removed |= lastLogged.TryRemove(pair);
            }
            else if (pair.Value < oldestAt)
            {
                oldest = pair.Key;
                oldestAt = pair.Value;
            }
        }

        if (!removed && oldest is not null)
        {
            lastLogged.TryRemove(oldest, out _);
        }
    }
}
