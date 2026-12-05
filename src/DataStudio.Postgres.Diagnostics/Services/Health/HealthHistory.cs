using DataStudio.Database.Services.Health;

namespace DataStudio.Postgres.Services.Health;

/// <summary>
/// What the advisor has seen of each database, so that a later sweep can compute a rate.
/// </summary>
/// <remarks>
/// <para>
/// <b>Filled only by a sweep</b>, and a sweep runs only when a page asks (plan §3.5): a ring of
/// <see cref="Capacity" /> samples per store and database - an hour at the default interval - kept in memory
/// and lost on a restart, deliberately. There is no timer here and nothing that outlives the process's
/// interest in it.
/// </para>
/// <para>
/// <b>What it costs.</b> A sample holds one number per series its checks write: a few per check, one per async
/// shard or projection for the daemon checks and up to four more per shard D05 saw failed or paused, and one per
/// replication slot on the server for R01 - every slot,
/// another database's included, at most <c>HealthServerQueries.MaxSlots</c> (200), most WAL first. So a database's
/// ring is <see cref="Capacity" /> times that many numbers and their series names: tens of kilobytes for an
/// ordinary store, up to a few megabytes for one with hundreds of shards or slots. A store with a database per
/// tenant keeps a ring per database it has been swept for, each carrying the same server's slots, so R01's part is
/// bounded by <c>MaxSlots</c> × the databases swept × <see cref="Capacity" /> - the one place this grows with the
/// deployment. A database whose statement checks or Statements page were run has a second ring (<see cref="RingOf" />), of
/// at most <c>HealthStatementQueries.MaxTexts</c> (120, or 220 on Aurora) statements' seven or eight series a sample (W5-Q1),
/// written only when a visitor through the activity gate runs the statement checks or opens the Statements page - at most
/// one sample per statement sweep, every five minutes - and with each series name shared between samples
/// (<c>StatementReads.SeriesName</c>): about 25 KB a sample, so up to about 1.5 MB a database for a full ring at its worst,
/// never a number per statement the extension holds. Beside it, the statement checks' <c>StatementTextCache</c> holds up to
/// 256 texts of at most 4,096 characters per database whose statement checks have run, for the life of the process - about
/// 2 MB a database at its worst - so it, too, grows with the number of databases swept, and with nothing else. Since 0.5
/// that number is bounded: the 64 databases swept or read most recently keep their rings and their texts, and the least
/// recently used past them loses both (<see cref="HealthDatabaseBound" />, API design §3.5).
/// </para>
/// <para>
/// Singleton. Two circuits watching one database are watching one history: the sweep is shared, so its
/// sample is too.
/// </para>
/// <para>
/// <b>Regular sweeps only, and read per gate.</b> A deeper or statement sweep adds nothing to a database's history: a
/// number only a gated tier-3 sweep could read must not become readable to an ungated evaluator through
/// <see cref="HealthEvaluation.History" />, which would be a channel across the gates. A statement sweep keeps a
/// history of its own instead - a second ring per database (<see cref="RingOf" />), which only statement sweeps
/// append to and read, so the statement checks can judge a window rather than the totals since a reset, and every
/// check that reads it is behind the activity gate (the registry refuses a tier-3 check that is not). Within a
/// regular sweep the same holds check by check: every series carries its writer's gate, and an evaluator reads only the series at
/// or below its own (<see cref="HealthSamplePart" />). And a sample is kept only if it is newer than the newest one
/// already held and at least <c>minimumSpacing</c> after it - the sweeper passes half of
/// <c>EffectiveHealthInterval</c> - so a page and the opt-in health check sweeping the same database do not
/// fill the ring twice as fast and halve the hour it covers. A sample with no numbers in it marks only when
/// watching began.
/// </para>
/// </remarks>
internal sealed class HealthHistory : IPerDatabaseState
{
    /// <summary>How many samples a database keeps.</summary>
    public const int Capacity = 60;

    /// <param name="bound">
    /// The process's bound on databases with state (API design §3.5), which forgets a database's rings - its first-seen map
    /// with them - once it is the least recently used past the bound; <see langword="null" /> for no bound, in a test.
    /// </param>
    public HealthHistory(HealthDatabaseBound? bound = null)
    {
        bound?.Register(this);
    }

    /// <summary>
    /// How many remembered series a database's first-seen map keeps (W5-V1): T14's holder identities, at most twenty
    /// sessions, twenty standbys and two hundred slots a sweep. Past it the series seen longest ago goes first, and a new one
    /// is dated from a later sweep - a bound that comes out shorter, never longer.
    /// </summary>
    public const int SightingCapacity = 512;

    private readonly Dictionary<string, Ring> rings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock gate = new();

    /// <summary>How many databases have a history, for a test and for nothing else.</summary>
    internal int DatabaseCount
    {
        get
        {
            lock (gate)
            {
                return rings.Count;
            }
        }
    }

    /// <summary>
    /// Adds a regular sweep's sample, dropping the oldest past <see cref="Capacity" />, unless it is not newer
    /// than the newest one held by at least <paramref name="minimumSpacing" /> or carries no numbers.
    /// </summary>
    /// <param name="storeKey">The store.</param>
    /// <param name="databaseId">The database's ring (<see cref="RingOf" />).</param>
    /// <param name="sample">The sweep's numbers.</param>
    /// <param name="minimumSpacing">How long after the newest sample held this one must be to be kept.</param>
    /// <param name="remembered">
    /// The sweep's sightings (<see cref="HealthSamplePart.Remembered" />), with the gate each was written at: recorded in the
    /// first-seen map whether or not the sample is kept, because a sighting is an observation, not a number.
    /// </param>
    /// <returns>Whether the sample was kept.</returns>
    public bool Append(
        string storeKey,
        string databaseId,
        HealthSample sample,
        TimeSpan minimumSpacing = default,
        IReadOnlyDictionary<string, HealthGate>? remembered = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(storeKey);
        ArgumentNullException.ThrowIfNull(databaseId);
        ArgumentNullException.ThrowIfNull(sample);

        string key = KeyFor(storeKey, databaseId);

        lock (gate)
        {
            if (!rings.TryGetValue(key, out Ring? ring))
            {
                ring = new Ring(sample.At);
                rings[key] = ring;
            }

            if (remembered is { Count: > 0 })
            {
                ring.See(remembered, sample.At);
            }

            if (sample.Values.Count == 0)
            {
                return false;
            }

            if (ring.Samples.Count > 0)
            {
                DateTimeOffset newest = ring.Samples.Last().At;
                if (sample.At <= newest || sample.At - newest < minimumSpacing)
                {
                    return false;
                }
            }

            ring.Samples.Enqueue(sample);

            while (ring.Samples.Count > Capacity)
            {
                ring.Samples.Dequeue();
            }

            ring.Forget();

            return true;
        }
    }

    /// <summary>The database's history, oldest first, as an immutable copy.</summary>
    public HealthHistoryView Read(string storeKey, string databaseId)
    {
        lock (gate)
        {
            return rings.TryGetValue(KeyFor(storeKey, databaseId), out Ring? ring)
                ? new HealthHistoryView([.. ring.Samples], ring.WatchingSince)
                {
                    Sightings = ring.Sightings.ToDictionary(static x => x.Key, static x => x.Value, StringComparer.Ordinal),
                }
                : HealthHistoryView.Empty;
        }
    }

    /// <summary>
    /// Which ring a sweep of <paramref name="kind" /> appends to and reads: the database's own, or - for a statement
    /// sweep - the statement history beside it, which nothing else reads.
    /// </summary>
    public static string RingOf(string databaseId, HealthSweepKind kind)
    {
        ArgumentNullException.ThrowIfNull(databaseId);
        return kind == HealthSweepKind.Statements ? databaseId + StatementsRingSuffix : databaseId;
    }

    /// <summary>What a statement history's ring is keyed by after the database's identity.</summary>
    internal const string StatementsRingSuffix = "|statements";

    /// <inheritdoc />
    /// <remarks>Both of the database's rings - its own and its statement history - and the first-seen map that is part of each.</remarks>
    public void Forget(string storeKey, string databaseId)
    {
        ArgumentNullException.ThrowIfNull(storeKey);
        ArgumentNullException.ThrowIfNull(databaseId);

        lock (gate)
        {
            rings.Remove(KeyFor(storeKey, RingOf(databaseId, HealthSweepKind.Regular)));
            rings.Remove(KeyFor(storeKey, RingOf(databaseId, HealthSweepKind.Statements)));
        }
    }

    private static string KeyFor(string storeKey, string databaseId) => storeKey + "|" + databaseId;

    /// <summary>One database: when watching began, its samples, and its first-seen map - dropped together.</summary>
    private sealed class Ring(DateTimeOffset watchingSince)
    {
        public DateTimeOffset WatchingSince { get; } = watchingSince;

        public Queue<HealthSample> Samples { get; } = new(Capacity);

        public Dictionary<string, HealthSighting> Sightings { get; } = new(StringComparer.Ordinal);

        /// <summary>Records one sweep's sightings: a new series is first seen now, a known one is seen again.</summary>
        public void See(IReadOnlyDictionary<string, HealthGate> remembered, DateTimeOffset at)
        {
            foreach ((string series, HealthGate gate) in remembered)
            {
                if (Sightings.TryGetValue(series, out HealthSighting? known))
                {
                    Sightings[series] = known with { Last = at > known.Last ? at : known.Last, Gate = gate > known.Gate ? gate : known.Gate };
                    continue;
                }

                if (Sightings.Count >= SightingCapacity)
                {
                    // The one seen longest ago goes first; if every one was seen in this very sweep, the new one waits.
                    KeyValuePair<string, HealthSighting> stalest = Sightings.MinBy(static x => x.Value.Last);
                    if (stalest.Value.Last >= at)
                    {
                        continue;
                    }

                    Sightings.Remove(stalest.Key);
                }

                Sightings[series] = new HealthSighting(at, at, gate);
            }
        }

        /// <summary>
        /// Drops every sighting not seen since the oldest sample the ring still holds: what no sweep in the window saw has
        /// ended - an identity carries its own transaction id, so it does not come back.
        /// </summary>
        public void Forget()
        {
            if (Samples.Count < Capacity)
            {
                return;
            }

            DateTimeOffset oldest = Samples.Peek().At;

            foreach (string gone in Sightings.Where(x => x.Value.Last < oldest).Select(static x => x.Key).ToList())
            {
                Sightings.Remove(gone);
            }
        }
    }
}
