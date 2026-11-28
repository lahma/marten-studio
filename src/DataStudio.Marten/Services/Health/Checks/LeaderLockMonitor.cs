using DataStudio.Marten.Services.Configuration;

namespace DataStudio.Marten.Services.Health.Checks;

/// <summary>
/// Which lock monitor the HotCold leader runs: Weasel 10's own, a keepalive that leaves the leader idle between statements, read
/// off the <c>Weasel.Postgresql</c> this process runs.
/// </summary>
/// <remarks>
/// <para>
/// <b>What changed with Marten 10.</b> Up to Marten 9.57 the lock was <c>DistributedLock.Postgres</c>'s, in two shapes: the upstream
/// 1.3.0 of Weasel 9.33 (Marten 9.39.0), whose <c>pg_sleep</c> monitor kept the leader active, and Patched 1.3.3 (weasel#614, Weasel
/// 9.34 and later), whose keepalive left it idle, falling back to the <c>pg_sleep</c> one where the connection string set Npgsql's
/// <c>Keepalive</c> or <c>Multiplexing</c>. Weasel 10 (Marten 10) replaced DistributedLock.Postgres with its own
/// <c>AdvisoryLock</c> (weasel#908: DistributedLock read <c>NpgsqlConnectionStringBuilder.Multiplexing</c>, which Npgsql 11 removed). Its
/// monitor parks the connection in a read, and "after a minute of silence it sends <c>SELECT 1</c>" (read from
/// <c>AdvisoryLockConnection</c> at Weasel 10.0.0): a keepalive, the session idle in between, for every connection string. So there is one
/// monitor, and nothing in the process says otherwise.
/// </para>
/// </remarks>
/// <param name="Basis">What said so, for the evidence: "Weasel.Postgresql 10.0.0's own AdvisoryLock".</param>
internal sealed record LeaderLockMonitor(string Basis)
{
    /// <summary>The Weasel that holds the lock itself (weasel#908), and so the first one without a <c>pg_sleep</c> monitor to fall back to.</summary>
    public static readonly Version OwnLockSince = new(10, 0);

    /// <summary>The monitor this process runs.</summary>
    public static LeaderLockMonitor Current => Of(MartenRuntime.Current.VersionOf(RuntimePackage.WeaselPostgresql));

    /// <summary>The monitor, from Weasel's version. Pure: the unit tests hold it to each answer.</summary>
    /// <param name="weasel">Weasel's own version, or <see langword="null" /> when it could not be read.</param>
    internal static LeaderLockMonitor Of(Version? weasel) => weasel is { } version
        ? new LeaderLockMonitor("Weasel.Postgresql " + MartenRuntime.Format(version) + (version >= OwnLockSince ? "'s own AdvisoryLock (a keepalive after a minute of silence)" : " (older than Weasel 10, which Data Studio 3 does not run on)"))
        : new LeaderLockMonitor("not known; taken for the keepalive");
}
