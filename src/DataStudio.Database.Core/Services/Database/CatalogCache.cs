using System.Collections.Concurrent;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// The little bounded, expiring cache the two schema catalogs share.
/// </summary>
/// <remarks>
/// <para>
/// <b>Both things it does are corrections, not optimisations.</b> A cache with no expiry remembers a
/// migration that has since happened: somebody adds a duplicated field, applies it from the Schema screen
/// or from their own deployment, and every documents page in every circuit goes on selecting the old
/// column set until the process restarts. A cache with no bound grows with the number of distinct tables
/// a long-lived process is ever asked about — which on a multi-database, multi-tenant host is not a small
/// number, and is attacker-influenced, because the table name comes from a URL.
/// </para>
/// <para>
/// Overflow clears the whole thing rather than evicting least-recently-used. An LRU needs per-entry
/// bookkeeping and a lock on the read path to be correct; the cost of being wrong here is one extra read
/// of a system view, so the cheap answer is the right one.
/// </para>
/// <para>
/// <b><see cref="MaxEntries"/> is flat at 512 on purpose, and it is a safety valve rather than a sizing
/// decision.</b> A key is one table of one database, so a single-store host uses a handful of entries and
/// never approaches it; what the bound is defending against is the part of the key that comes from a URL
/// on a host with many databases, where the set of things the cache can be asked about is not the set of
/// things that exist. Deriving it from the mapping count would tie the valve to the wrong number — the
/// mappings are per store, the keys are per database <em>and</em> per discovered table, and a host with
/// six hundred tenant databases would get a bound six hundred times too small for its own legitimate
/// traffic. When 512 is exceeded the cost is that everything is read once more, which is a slow page and
/// not a wrong one.
/// </para>
/// </remarks>
/// <typeparam name="TValue">What is cached.</typeparam>
internal sealed class CatalogCache<TValue>
{
    private readonly ConcurrentDictionary<string, Entry> entries = new(StringComparer.Ordinal);

    /// <summary>How long an entry stays usable. Sixty seconds by default.</summary>
    public TimeSpan Ttl { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How many entries the cache holds before it forgets everything and starts again.</summary>
    public int MaxEntries { get; init; } = 512;

    /// <summary>The cached value, when there is one that has not expired.</summary>
    public bool TryGet(string key, out TValue value)
    {
        if (entries.TryGetValue(key, out var entry) && entry.ExpiresAt > Environment.TickCount64)
        {
            value = entry.Value;
            return true;
        }

        value = default!;
        return false;
    }

    /// <summary>Remembers a value until the TTL runs out.</summary>
    public void Set(string key, TValue value)
    {
        // Checked before the insert, so the dictionary never holds more than MaxEntries + the racing
        // writers that got past this line, which is bounded by the number of threads.
        if (entries.Count >= MaxEntries)
        {
            entries.Clear();
        }

        entries[key] = new Entry(value, Environment.TickCount64 + (long) Ttl.TotalMilliseconds);
    }

    /// <summary>Forgets one key.</summary>
    public void Remove(string key) => entries.TryRemove(key, out _);

    /// <summary>Forgets everything.</summary>
    public void Clear() => entries.Clear();

    /// <summary>How many entries are held, expired ones included. For tests.</summary>
    internal int Count => entries.Count;

    private readonly record struct Entry(TValue Value, long ExpiresAt);
}
