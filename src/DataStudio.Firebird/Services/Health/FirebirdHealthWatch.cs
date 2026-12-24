using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health;

/// <summary>
/// Since when the database has been as it is, for the two findings that are about a state that lasts: a lock for a backup (F04) and an oldest snapshot that does
/// not move (F01). The start travels in the samples themselves, as Unix seconds: each sweep takes it from the sample before while the state is still the same, and
/// otherwise starts it now. It so outlives the ring of samples, and a state that ended is not dated from its earlier run.
/// </summary>
internal static class FirebirdHealthWatch
{
    /// <summary>The series of the backup state, written by every sweep that read it, so that one that saw the database unlocked has a sample of its own.</summary>
    internal const string StateSeries = "firebird.backup-state";

    /// <summary>The series of when the present lock was first seen, in the samples that saw the database locked and no other.</summary>
    internal const string LockedSinceSeries = "firebird.locked-since";

    /// <summary>The series of the database's oldest snapshot.</summary>
    internal const string SnapshotSeries = "firebird.oldest-snapshot";

    /// <summary>The series of when that oldest snapshot was first seen.</summary>
    internal const string SnapshotSinceSeries = "firebird.oldest-snapshot-since";

    /// <summary>What a sweep adds to its sample.</summary>
    /// <param name="snapshot">The sweep's read of the monitoring tables.</param>
    /// <param name="previous">The history before this sweep's sample.</param>
    /// <param name="now">When the sweep runs.</param>
    public static IReadOnlyList<HealthSamplePart> Sample(FirebirdActivitySnapshot snapshot, HealthHistoryView previous, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(previous);

        List<HealthSamplePart> parts =
        [
            Part(SnapshotSeries, snapshot.Gap.OldestSnapshot),
            Part(SnapshotSinceSeries, SnapshotSince(previous, snapshot.Gap.OldestSnapshot, now).ToUnixTimeSeconds()),
        ];

        if (snapshot.State is { } state)
        {
            parts.Add(Part(StateSeries, state.BackupState));

            if (state.BackupState != 0)
            {
                parts.Add(Part(LockedSinceSeries, LockedSince(previous, now).ToUnixTimeSeconds()));
            }
        }

        return parts;

        static HealthSamplePart Part(string series, double value) => new(series, value) { Gate = HealthGate.Database };
    }

    /// <summary>When the lock a locked database is under was first seen: the latest sample's where that sample saw it, and otherwise <paramref name="now" />.</summary>
    /// <param name="history">The samples.</param>
    /// <param name="now">When the sweep runs.</param>
    public static DateTimeOffset LockedSince(HealthHistoryView history, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(history);

        return Latest(history) is { } latest && latest.Values.TryGetValue(LockedSinceSeries, out double since)
            ? DateTimeOffset.FromUnixTimeSeconds((long) since)
            : now;
    }

    /// <summary>When <paramref name="oldestSnapshot" /> became the oldest snapshot: the latest sample's where it had the same number, and otherwise <paramref name="now" />.</summary>
    /// <param name="history">The samples.</param>
    /// <param name="oldestSnapshot">The oldest snapshot now.</param>
    /// <param name="now">When the sweep runs.</param>
    public static DateTimeOffset SnapshotSince(HealthHistoryView history, long oldestSnapshot, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(history);

        return Latest(history) is { } latest
            && latest.Values.TryGetValue(SnapshotSeries, out double number)
            && number == oldestSnapshot
            && latest.Values.TryGetValue(SnapshotSinceSeries, out double since)
            ? DateTimeOffset.FromUnixTimeSeconds((long) since)
            : now;
    }

    private static HealthSample? Latest(HealthHistoryView history) => history.Samples.Count > 0 ? history.Samples[^1] : null;
}
