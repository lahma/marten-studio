using DataStudio.Marten.Services.Configuration;
using DataStudio.Database.Services.Health;
using JasperFx.Events.Daemon;

using DataStudio.Marten.Services.Health.Checks;

using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Server;

namespace DataStudio.Marten.Tests.Health;

/// <summary>K08's evaluator at its edges: each lock scope, monitor on and off, and each timeout (W5-S2).</summary>
public class DaemonTimeoutsCheckTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);

    private static ServerSettingValue Timeout(string name, int milliseconds, string source = "user") =>
        new(name, milliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "ms", source, false, "user", "0");

    private static DaemonTimeoutsFacts Facts(
        bool transaction = true,
        bool monitored = true,
        int idleInTransaction = 0,
        int? transactionTimeout = 0,
        int idleSession = 0,
        DaemonMode mode = DaemonMode.HotCold) =>
        new(
            mode,
            transaction,
            monitored,
            TimeSpan.FromSeconds(5),
            Timeout("idle_in_transaction_session_timeout", idleInTransaction),
            transactionTimeout is { } t ? Timeout("transaction_timeout", t) : null,
            Timeout("idle_session_timeout", idleSession),
            "false - the default on Marten 10");

    private static HealthVerdict Evaluate(DaemonTimeoutsFacts facts) =>
        new DaemonTimeoutsCheck().Evaluate(facts, HealthEvaluation.At(Now)).ShouldBeWellFormedFor<DaemonTimeoutsCheck>();

    [Theory]
    [InlineData(30_000, true)]
    [InlineData(182_000, true)]
    [InlineData(183_000, false)]
    public void Idle_in_transaction_is_judged_against_three_of_the_leaders_idle_stretches(int milliseconds, bool fires)
    {
        HealthVerdict verdict = Evaluate(Facts(idleInTransaction: milliseconds));

        if (!fires)
        {
            verdict.Findings.Should().BeEmpty();
            return;
        }

        HealthFinding finding = verdict.Findings.Should().ContainSingle().Subject;
        finding.Variant.Should().Be("idle-in-transaction");
        finding.Subject.Should().Be("idle_in_transaction_session_timeout");
        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Evidence.Should().Contain(x => x.Label == "Set by" && x.Value.Contains("ALTER ROLE", StringComparison.Ordinal));
        finding.Evidence.Should().Contain(x => x.Label == "Leader idle" && x.Value.Contains("keepalives", StringComparison.Ordinal));
        finding.WhyItMatters.Should().Contain("ALTER ROLE … SET idle_in_transaction_session_timeout = 0");
        finding.Remedy!.Code.Should().Contain("opts.Events.UseAdvisoryLockTransaction = false;");
    }

    [Fact]
    public void With_the_monitor_off_any_idle_in_transaction_timeout_ends_the_leader()
    {
        Evaluate(Facts(monitored: false, idleInTransaction: 3_600_000)).Findings.Should().ContainSingle()
            .Which.Evidence.Should().Contain(x => x.Label == "Leader idle" && x.Value.Contains("for as long as it leads", StringComparison.Ordinal));
    }

    [Fact]
    public void A_transaction_timeout_ends_the_leadership_transaction_whatever_the_monitor()
    {
        HealthVerdict verdict = Evaluate(Facts(transactionTimeout: 3_600_000, idleInTransaction: 3_600_000));

        verdict.Findings.Should().ContainSingle().Which.Variant.Should().Be("transaction-timeout");
    }

    [Fact]
    public void Below_17_there_is_no_transaction_timeout_to_judge()
    {
        Evaluate(Facts(transactionTimeout: null)).Note.Should().Contain("transaction_timeout not shown or not on this server");
    }

    [Theory]
    [InlineData(true, 60_000, true)]
    [InlineData(true, 183_000, false)]
    [InlineData(false, 3_600_000, true)]
    public void A_session_scoped_lock_is_judged_on_idle_session_timeout_and_nothing_else(bool monitored, int milliseconds, bool fires)
    {
        HealthVerdict verdict = Evaluate(Facts(transaction: false, monitored: monitored, idleSession: milliseconds, idleInTransaction: 1_000, transactionTimeout: 1_000));

        if (!fires)
        {
            verdict.Findings.Should().BeEmpty("a session-scoped lock holds no transaction for the other two to end");
            return;
        }

        HealthFinding finding = verdict.Findings.Should().ContainSingle().Subject;
        finding.Variant.Should().Be("idle-session");
        finding.Remedy!.Code.Should().Contain("opts.Events.UseAdvisoryLockTransaction = true;");
    }

    [Theory]
    [InlineData(DaemonMode.Solo)]
    [InlineData(DaemonMode.Disabled)]
    [InlineData(DaemonMode.ExternallyManaged)]
    public void Only_a_HotCold_daemon_is_judged(DaemonMode mode)
    {
        HealthVerdict verdict = Evaluate(Facts(mode: mode, idleInTransaction: 1_000, transactionTimeout: 1_000));

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Contain(mode.ToString());
    }

    [Fact]
    public void Quiet_with_the_timeouts_off()
    {
        Evaluate(Facts()).Note.Should().Be(
            "The leadership lock is transaction-scoped; idle_in_transaction_session_timeout is off (0) and transaction_timeout off (0), "
            + "neither of which ends the leader's transaction.");
    }

    // ---- Which lock monitor runs: Weasel 10's own, for every connection string ----------------------------

    [Theory]
    [InlineData("10.0.0", "Weasel.Postgresql 10.0.0's own AdvisoryLock")]
    [InlineData("10.4.1", "Weasel.Postgresql 10.4.1's own AdvisoryLock")]
    [InlineData("9.57.0", "Weasel.Postgresql 9.57.0 (older than Weasel 10")]
    public void The_monitor_is_named_from_Weasels_version(string weasel, string basis)
    {
        LeaderLockMonitor.Of(Version.Parse(weasel)).Basis.Should().Contain(basis);
    }

    [Fact]
    public void A_Weasel_whose_version_cannot_be_read_is_taken_for_the_keepalive()
    {
        LeaderLockMonitor.Of(null).Basis.Should().Be("not known; taken for the keepalive");
    }

    /// <summary>
    /// Marten 10 runs Weasel 10, which holds the advisory lock itself (weasel#908): the process holds no DistributedLock.Postgres
    /// for the monitor to be read from, and says Weasel's own.
    /// </summary>
    [Fact]
    public void This_runs_monitor_is_Weasels_own()
    {
        Version weasel = DataStudio.Marten.Services.Configuration.MartenRuntime.Current.VersionOf(DataStudio.StoreKit.Services.Configuration.RuntimePackage.WeaselPostgresql)!;

        weasel.Should().BeGreaterThanOrEqualTo(LeaderLockMonitor.OwnLockSince);
        LeaderLockMonitor.Current.Basis.Should().StartWith("Weasel.Postgresql ").And.Contain("own AdvisoryLock");
        AppDomain.CurrentDomain.GetAssemblies().Select(static x => x.GetName().Name).Should().NotContain("DistributedLock.Postgres");
    }

    [Fact]
    public void It_is_Marten_own_reads_the_server_and_lists_its_three_variants()
    {
        HealthCheckInfo info = HealthCheckRegistry.Describe(typeof(DaemonTimeoutsCheck));

        info.Area.Should().Be(HealthArea.Configuration);
        info.Tier.Should().Be(HealthCostTier.Catalog);
        info.Gate.Should().Be(HealthGate.Database);
        info.Variants.Should().Equal("idle-in-transaction", "transaction-timeout", "idle-session");
        typeof(DaemonTimeoutsCheck).Assembly.Should().NotBeSameAs(typeof(HealthCheckRegistry).Assembly);
    }
}
