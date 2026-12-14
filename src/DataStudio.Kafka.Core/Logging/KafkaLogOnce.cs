using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace DataStudio.Kafka.Core.Logging;

/// <summary>Which of the helper's two sets a key belongs to; every caller says, so that a new caller cannot land in the wrong set by omission.</summary>
internal enum KafkaLogKeyKind
{
    /// <summary>
    /// A key whose every part is the cluster's configured key, a constant, or one of a fixed set in code (a call kind, an API name, an
    /// exception type's name). Their number is bounded by the host's configuration and the code: they are never capped and never evicted
    /// before their window ends.
    /// </summary>
    Bounded,

    /// <summary>
    /// A key any part of which names a topic, a partition, a group, an offset or anything else a broker or a visitor supplies. Only these are
    /// capped, at <see cref="KafkaLogOnce.MaxKeys" />.
    /// </summary>
    Resource,
}

/// <summary>
/// Logs an expected, repeatable state once per window per key (decision 5.4): a refusal by an ACL, an API a broker does not have, a
/// cluster that cannot be reached. A refusal is never a warning, and a page polling at five seconds must not write a line each time.
/// </summary>
/// <remarks>
/// The helper holds two sets of keys, one instance. The <see cref="KafkaLogKeyKind.Bounded" /> keys are kept for their whole window, so that a
/// burst of per-resource lines can never make a bounded key's Warning repeat. The <see cref="KafkaLogKeyKind.Resource" /> keys are capped at
/// <see cref="MaxKeys" />, which is sized against one scan over a topic with thousands of partitions (a key for each of them) so that it does
/// not churn the set: a key evicted before its window ended can answer "first" once more, which is the side to err on, one more line and never
/// one fewer.
/// </remarks>
internal sealed class KafkaLogOnce(TimeProvider timeProvider)
{
    /// <summary>The window: the same key is not logged again within it.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    /// <summary>The most <see cref="KafkaLogKeyKind.Resource" /> keys the helper remembers at once (about a megabyte at most).</summary>
    public const int MaxKeys = 16_384;

    private readonly ConcurrentDictionary<string, DateTimeOffset> boundedKeys = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> resourceKeys = new(StringComparer.Ordinal);

    /// <summary>Taken by every write, never by a read of a key inside its window; internal so that a test can hold it and prove that.</summary>
    internal readonly Lock Gate = new();

    /// <summary>How many <see cref="KafkaLogKeyKind.Resource" /> keys are remembered right now, for a test and for nothing else.</summary>
    internal int ResourceCount => resourceKeys.Count;

    /// <summary>How many <see cref="KafkaLogKeyKind.Bounded" /> keys are remembered right now, for a test and for nothing else.</summary>
    internal int ClusterCount => boundedKeys.Count;

    /// <summary>Whether <paramref name="key" /> was not logged within the window; when it was not, the key is recorded as logged now.</summary>
    /// <param name="key">What is being logged: for example the cluster, the call and the resource.</param>
    /// <param name="kind">Which set the key belongs to.</param>
    public bool ShouldLog(string key, KafkaLogKeyKind kind) => Acquire(key, kind);

    /// <summary>
    /// <see cref="LogLevel.Warning" /> the first time <paramref name="key" /> is seen within the window and <see cref="LogLevel.Debug" />
    /// afterwards: a cluster that cannot be reached is worth one warning, not one per poll.
    /// </summary>
    /// <param name="once">The window's owner.</param>
    /// <param name="key">What is being logged.</param>
    /// <param name="kind">Which set the key belongs to.</param>
    /// <remarks>
    /// Static, and named as the studios' <c>StudioLogThrottle.WarningOrDebug</c> is, because DataStudio.Kafka.Core cannot reference the
    /// Diagnostics assembly (the fence) and the log-level roster test recognises a throttle by that name.
    /// </remarks>
    public static LogLevel WarningOrDebug(KafkaLogOnce once, string key, KafkaLogKeyKind kind) =>
        once.Acquire(key, kind) ? LogLevel.Warning : LogLevel.Debug;

    /// <remarks>
    /// The read is lock-free: a key that is present and inside its window answers <c>false</c> after one <c>TryGetValue</c>, which is what the
    /// hot callers (a scan's payload and decoder calls, many a second for a key inside its window) pay. Every write is made under
    /// <see cref="Gate" />, which decides again from what is there now, so "first" is the write that happened and nothing else.
    /// A resource key that is new while that set holds <see cref="MaxKeys" /> makes room first: every key whose window has passed is dropped,
    /// or, if none has, the one logged longest ago. That scan, of at most <see cref="MaxKeys" /> entries, is the whole cost the cap adds, and it
    /// is paid only when a new resource key arrives at a full set. The cluster set is never scanned.
    /// </remarks>
    private bool Acquire(string key, KafkaLogKeyKind kind)
    {
        ConcurrentDictionary<string, DateTimeOffset> keys = kind switch
        {
            KafkaLogKeyKind.Bounded => boundedKeys,
            KafkaLogKeyKind.Resource => resourceKeys,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of log key."),
        };

        DateTimeOffset now = timeProvider.GetUtcNow();

        if (keys.TryGetValue(key, out DateTimeOffset previous) && now - previous < Window)
        {
            return false;
        }

        lock (Gate)
        {
            if (keys.TryGetValue(key, out previous))
            {
                if (now - previous < Window)
                {
                    return false;
                }
            }
            else if (kind == KafkaLogKeyKind.Resource && keys.Count >= MaxKeys)
            {
                MakeRoom(keys, now);
            }

            keys[key] = now;
            return true;
        }
    }

    /// <summary>Drops every key whose window has passed, and the one logged longest ago if that freed nothing. Called under <see cref="Gate" />.</summary>
    private static void MakeRoom(ConcurrentDictionary<string, DateTimeOffset> keys, DateTimeOffset now)
    {
        string? oldest = null;
        DateTimeOffset oldestAt = DateTimeOffset.MaxValue;
        bool removed = false;

        foreach (KeyValuePair<string, DateTimeOffset> pair in keys)
        {
            if (now - pair.Value >= Window)
            {
                removed |= keys.TryRemove(pair);
            }
            else if (pair.Value < oldestAt)
            {
                oldest = pair.Key;
                oldestAt = pair.Value;
            }
        }

        if (!removed && oldest is not null)
        {
            keys.TryRemove(oldest, out _);
        }
    }
}
