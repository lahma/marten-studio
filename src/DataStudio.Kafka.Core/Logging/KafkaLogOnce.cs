using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Core.Logging;

/// <summary>
/// Logs an expected, repeatable state once per window per key (decision 5.4): a refusal by an ACL, an API a broker does not have, a
/// cluster that cannot be reached. A refusal is never a warning, and a page polling at five seconds must not write a line each time.
/// </summary>
internal sealed class KafkaLogOnce(TimeProvider timeProvider)
{
    /// <summary>The window: the same key is not logged again within it.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private const int PruneThreshold = 1_024;

    private readonly ConcurrentDictionary<string, DateTimeOffset> lastLogged = new(StringComparer.Ordinal);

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
    /// "First" is decided by the write that succeeded and by nothing else: a flag set inside <c>AddOrUpdate</c>'s factories would be set by
    /// every thread whose factory ran, and the add factory runs on more than one thread for one key (the loser's add is retried through the
    /// update factory, which returns the winner's value and sets nothing back). So the key is added with <c>TryAdd</c> or, once its window has
    /// passed, replaced with <c>TryUpdate</c> from the very value read, and the thread that loses either race re-reads and finds a fresh
    /// entry: it is not first, somebody else has just logged. The loop turns again only when a pruned entry vanished between the read and the
    /// update, so that the key is added instead.
    /// </remarks>
    private bool Acquire(string key)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        bool first;

        while (true)
        {
            if (!lastLogged.TryGetValue(key, out DateTimeOffset previous))
            {
                if (lastLogged.TryAdd(key, now))
                {
                    first = true;
                    break;
                }

                continue;
            }

            if (now - previous < Window)
            {
                first = false;
                break;
            }

            if (lastLogged.TryUpdate(key, now, previous))
            {
                first = true;
                break;
            }
        }

        if (first && lastLogged.Count > PruneThreshold)
        {
            foreach (KeyValuePair<string, DateTimeOffset> pair in lastLogged)
            {
                if (now - pair.Value >= Window)
                {
                    lastLogged.TryRemove(pair);
                }
            }
        }

        return first;
    }
}
