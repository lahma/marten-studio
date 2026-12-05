using System.Globalization;

namespace DataStudio.Database.Services.Health;

/// <summary>One number a check contributes to a sweep's sample.</summary>
/// <remarks>
/// <para>
/// <b>A series is read at or below its writer's gate.</b> The history is the one place a number crosses from
/// one check to another - a rate one check measures becomes another's evidence - so it is also the one place a
/// number could cross a gate: a session count by role that an <see cref="HealthGate.Activity" /> check samples
/// must not become the evidence of a check every visitor sees. So every part carries the gate of the check that
/// wrote it (the sweep stamps it: <see cref="Gate" /> is raised to the writer's gate and never lowered), and an
/// evaluator is handed only the series written at or below its own check's gate
/// (<see cref="HealthHistoryView.VisibleAt" />). A check may name a stricter gate for one part than its own -
/// a count at <see cref="HealthGate.None" /> beside a per-role breakdown at <see cref="HealthGate.Activity" /> -
/// and never a looser one.
/// </para>
/// <para>
/// Two checks writing one series in the same sweep is a bug, and fails the second.
/// </para>
/// </remarks>
/// <param name="Series">
/// The series it belongs to - <c>daemon.highest-sequence</c>, <c>daemon.shard-position:OrderSummary:All</c>.
/// Lower case, the area first, a qualifier after a colon.
/// </param>
/// <param name="Value">
/// The value. A <see cref="double" /> holds every counter and sequence a database hands out exactly up to
/// 2^53, which is well past anything a sample will see.
/// </param>
internal sealed record HealthSamplePart(string Series, double Value)
{
    /// <summary>
    /// Who may read this part through the history: the stricter of what the check says here and the check's own
    /// gate, which the sweep stamps.
    /// </summary>
    public HealthGate Gate { get; init; } = HealthGate.None;

    /// <summary>
    /// Whether this part is a sighting rather than a number: the history keeps when it first saw the series - beyond its
    /// ring of samples, in the database's first-seen map (<see cref="HealthHistoryView.FirstSeen" />) - and nothing of its
    /// <see cref="Value" />, which is not put in the sample at all (W5-V1).
    /// </summary>
    /// <remarks>
    /// For T14's holder identities, which date a hold by the first sweep that saw it unchanged: a series name that carries an
    /// identity is a hash, never the identity, so nothing it is made of - a process id, a slot's name - is in the history.
    /// </remarks>
    public bool Remembered { get; init; }
}

/// <summary>What one sweep recorded: when, and a bag of numbers keyed by series.</summary>
/// <remarks>
/// A bag rather than a type with a property per number, so that a later check adds its numbers by naming a
/// series, without editing a type every other check shares.
/// </remarks>
/// <param name="At">When the sweep read the facts.</param>
/// <param name="Values">Every check's parts, by series.</param>
internal sealed record HealthSample(DateTimeOffset At, IReadOnlyDictionary<string, double> Values)
{
    private static readonly IReadOnlyDictionary<string, HealthGate> NoGates = new Dictionary<string, HealthGate>();

    /// <summary>
    /// The gate each series was written at (<see cref="HealthSamplePart.Gate" />). A series with no entry is read
    /// as <see cref="HealthGate.Activity" />: a number whose writer is unknown is shown to nobody short of the
    /// strictest gate.
    /// </summary>
    public IReadOnlyDictionary<string, HealthGate> Gates { get; init; } = NoGates;

    /// <summary>The gate <paramref name="series" /> was written at.</summary>
    public HealthGate GateOf(string series) => Gates.TryGetValue(series, out HealthGate gate) ? gate : HealthGate.Activity;
}

/// <summary>One series over the samples that have it, oldest first.</summary>
/// <param name="Series">The series.</param>
/// <param name="Points">Every sample's value for it, oldest first.</param>
internal sealed record HealthTrend(string Series, IReadOnlyList<(DateTimeOffset At, double Value)> Points)
{
    /// <summary>Whether a rate exists: two samples, at two different times.</summary>
    public bool HasRate => Points.Count >= 2 && Points[^1].At > Points[0].At;

    /// <summary>How long this series has been watched: the first sample to the last.</summary>
    public TimeSpan Watched => Points.Count == 0 ? TimeSpan.Zero : Points[^1].At - Points[0].At;

    /// <summary>The latest value, or <see langword="null" /> when there is none.</summary>
    public double? Latest => Points.Count == 0 ? null : Points[^1].Value;

    /// <summary>
    /// The change per second between the first sample and the last, or <see langword="null" /> before
    /// <see cref="HasRate" />. A rate over the whole window, not the last step: one slow sweep must not make
    /// a steady drain look stalled.
    /// </summary>
    public double? PerSecond => HasRate
        ? (Points[^1].Value - Points[0].Value) / Watched.TotalSeconds
        : null;
}

/// <summary>A database's history as a check's evaluator is handed it: immutable, oldest first.</summary>
/// <param name="Samples">The samples, oldest first.</param>
/// <param name="WatchingSince">
/// When the first regular sweep of the database ran in this process - which is when watching began, whether
/// or not any check has contributed a number yet.
/// </param>
internal sealed record HealthHistoryView(IReadOnlyList<HealthSample> Samples, DateTimeOffset? WatchingSince = null)
{
    private static readonly IReadOnlyDictionary<string, HealthSighting> NoSightings = new Dictionary<string, HealthSighting>();

    /// <summary>A history that has seen nothing.</summary>
    public static HealthHistoryView Empty { get; } = new([]);

    /// <summary>When watching began, or <see langword="null" /> before the first sweep.</summary>
    public DateTimeOffset? Since => WatchingSince ?? (Samples.Count == 0 ? null : Samples[0].At);

    /// <summary>
    /// The database's first-seen map: for each remembered series (<see cref="HealthSamplePart.Remembered" />), when a sweep
    /// first saw it and the gate it was written at. It outlives the ring, and is dropped with the database's history.
    /// </summary>
    public IReadOnlyDictionary<string, HealthSighting> Sightings { get; init; } = NoSightings;

    /// <summary>When a remembered series was first seen, or <see langword="null" /> when it never was (or is above this view's gate).</summary>
    public DateTimeOffset? FirstSeen(string series)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(series);
        return Sightings.TryGetValue(series, out HealthSighting? sighting) ? sighting.First : null;
    }

    /// <summary>
    /// The history as a check at <paramref name="gate" /> may read it: only the series written at or below that
    /// gate, and only the samples left with any number in them. What the sweeper hands each evaluator.
    /// </summary>
    public HealthHistoryView VisibleAt(HealthGate gate)
    {
        if (gate >= HealthGate.Activity)
        {
            return this;
        }

        List<HealthSample> visible = [];

        foreach (HealthSample sample in Samples)
        {
            Dictionary<string, double> values = new(StringComparer.Ordinal);
            Dictionary<string, HealthGate> gates = new(StringComparer.Ordinal);

            foreach ((string series, double value) in sample.Values)
            {
                HealthGate written = sample.GateOf(series);
                if (written <= gate)
                {
                    values[series] = value;
                    gates[series] = written;
                }
            }

            if (values.Count > 0)
            {
                visible.Add(new HealthSample(sample.At, values) { Gates = gates });
            }
        }

        return new HealthHistoryView(visible, Since)
        {
            Sightings = Sightings.Where(x => x.Value.Gate <= gate).ToDictionary(static x => x.Key, static x => x.Value, StringComparer.Ordinal),
        };
    }

    /// <summary>
    /// One series over every sample that has it. A sample from a sweep that did not run the check simply has
    /// no value for it, and is skipped rather than read as zero.
    /// </summary>
    public HealthTrend Trend(string series)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(series);

        List<(DateTimeOffset At, double Value)> points = [];
        foreach (HealthSample sample in Samples)
        {
            if (sample.Values.TryGetValue(series, out double value))
            {
                points.Add((sample.At, value));
            }
        }

        return new HealthTrend(series, points);
    }

    /// <summary>
    /// What the page says about how long the advisor has been watching: "watching for 4 min", or, before a
    /// second sample makes a rate possible, that it has only just started.
    /// </summary>
    public string Describe(DateTimeOffset now)
    {
        if (Since is not { } since)
        {
            return "Not watched yet: rates appear once two checks, one interval apart, have run.";
        }

        TimeSpan watched = now - since;
        string span = watched < TimeSpan.FromMinutes(1)
            ? "under a minute"
            : ((int) watched.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min";

        return Samples.Count switch
        {
            0 => "Watching for " + span + ". No check here measures a rate yet.",
            1 => "Watching for " + span + " (one sample): rates appear after the next check.",
            _ => "Watching for " + span + " (" + Samples.Count.ToString(CultureInfo.InvariantCulture)
                + " samples). History is kept in memory, only while a page is open, and is gone after a restart.",
        };
    }
}

/// <summary>When the history first and last saw a remembered series, and the gate it was written at.</summary>
/// <param name="First">The first sweep that saw it.</param>
/// <param name="Last">The latest.</param>
/// <param name="Gate">Who may read it through the history: its writer's gate.</param>
internal sealed record HealthSighting(DateTimeOffset First, DateTimeOffset Last, HealthGate Gate);
