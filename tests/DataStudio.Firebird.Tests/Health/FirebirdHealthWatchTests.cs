using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;
using DataStudio.Postgres.Tests.Support;

namespace DataStudio.Firebird.Tests.Health;

/// <summary>What one check carries to the next: sweeps of the whole module on a clock the test moves, over snapshots the test states.</summary>
public sealed class FirebirdHealthWatchTests
{
    private static FirebirdActivitySnapshot Database(int backupState = 0) => ActivitySamples.Empty() with
    {
        State = new FirebirdDatabaseState(20_000, true, false, backupState),
        OwnWire = new FirebirdOwnWire("TCPv4", "10.0.0.7/50123", true),
    };

    // ------------------------------------------------------------------------------------------------------------ F01

    /// <summary>
    /// A transaction that committed and kept its context: a number and an age of a moment ago, over the snapshot it took long before. Cleanup waits behind
    /// <paramref name="oldestSnapshot" />, and the oldest active transaction is as new as the database's next one.
    /// </summary>
    private static FirebirdActivitySnapshot Retained(long oldestSnapshot = 1_000, long oldestActive = 1_000, int behind = 21_000) => Database() with
    {
        Gap = new FirebirdTransactionGap(900, oldestSnapshot + behind - 1, oldestSnapshot, oldestSnapshot + behind),
        Connections = [ActivitySamples.Connection(7, "APP_USER", "nightly")],
        Transactions = [new FirebirdActivityTransaction(oldestSnapshot + behind - 1, 7, false, 1, false, oldestActive, TimeSpan.FromSeconds(1))],
    };

    [Fact]
    public async Task An_oldest_snapshot_that_has_not_moved_for_ten_minutes_is_found_whatever_the_holders_age()
    {
        await using Watched watched = new(Retained());

        (await watched.SweepAsync()).Of("F01").Should().BeEmpty("the first check only takes the number");
        (await watched.SweepAsync(TimeSpan.FromMinutes(10))).Of("F01").Should().BeEmpty("ten minutes are not more than ten");

        HealthReportFinding finding = (await watched.SweepAsync(TimeSpan.FromMinutes(2))).Of("F01").Single();

        finding.Severity.Should().Be(HealthSeverity.Warning);
        finding.Evidence.Single(static x => x.Label == "Oldest snapshot").Value.Should().Be("1,000");
        finding.Evidence.Single(static x => x.Label == "Transactions cleanup waits behind").Value.Should().Be("21,000");
        finding.Evidence.Single(static x => x.Label == "Oldest snapshot unchanged for").Value.Should().Be("12 min");
        finding.Evidence.Single(static x => x.Label == "Held by connection").Value.Should().Be("7");
    }

    [Fact]
    public async Task An_oldest_snapshot_that_moves_starts_the_wait_again()
    {
        await using Watched watched = new(Retained());

        (await watched.SweepAsync()).Of("F01").Should().BeEmpty();

        watched.Snapshot = Retained(oldestSnapshot: 2_000, oldestActive: 2_000);
        (await watched.SweepAsync(TimeSpan.FromMinutes(11))).Of("F01").Should().BeEmpty("another snapshot is the oldest now");
        (await watched.SweepAsync(TimeSpan.FromMinutes(11))).Of("F01").Should().ContainSingle();
    }

    [Fact]
    public async Task What_cleanup_waits_behind_is_counted_from_the_oldest_snapshot_as_Monitoring_counts_it()
    {
        // 50,000 transactions since the oldest active one, and 100 since the oldest snapshot.
        FirebirdActivitySnapshot snapshot = Database() with
        {
            Gap = new FirebirdTransactionGap(900, 1_000, 50_900, 51_000),
            Connections = [ActivitySamples.Connection(7, "APP_USER", "nightly")],
            Transactions = [new FirebirdActivityTransaction(1_000, 7, false, 1, false, 1_000, TimeSpan.FromHours(2))],
        };
        await using Watched watched = new(snapshot);

        (await watched.SweepAsync()).Of("F01").Should().BeEmpty();
    }

    [Fact]
    public async Task What_no_listed_transaction_explains_is_still_found_and_said()
    {
        // The one transaction listed began long after what cleanup waits behind.
        await using Watched watched = new(Retained(oldestActive: 15_000));

        (await watched.SweepAsync()).Of("F01").Should().BeEmpty();

        HealthReportFinding finding = (await watched.SweepAsync(TimeSpan.FromMinutes(11))).Of("F01").Single();

        finding.Evidence.Select(static x => x.Label).Should().NotContain("Held by connection").And.NotContain("User");
        finding.Evidence.Single(static x => x.Label == "Held by").Value.Should().Be("No open transaction the server lists explains it.");
    }

    [Fact]
    public async Task What_a_cut_list_does_not_explain_is_not_said_of_the_server()
    {
        await using Watched watched = new(Retained(oldestActive: 15_000) with { MoreTransactions = true });

        await watched.SweepAsync();
        HealthReportFinding finding = (await watched.SweepAsync(TimeSpan.FromMinutes(11))).Of("F01").Single();

        finding.Evidence.Single(static x => x.Label == "Held by").Value.Should().Be(FirebirdWords.GapHolderCut);
    }

    // ------------------------------------------------------------------------------------------------------------ F04

    [Theory]
    [InlineData(15)]
    [InlineData(60)]
    public async Task A_lock_is_dated_from_the_first_check_of_the_run_that_saw_it(int seconds)
    {
        TimeSpan interval = TimeSpan.FromSeconds(seconds);
        await using Watched watched = new(Database(backupState: 1), interval);

        for (int i = 0; i < 3; i++)
        {
            (await watched.SweepAsync(interval)).Of("F04").Should().BeEmpty();
        }

        watched.Snapshot = Database();
        (await watched.SweepAsync(interval)).Of("F04").Should().BeEmpty();

        // The next day the database is locked again. Every check of the first hour is quiet, past the sixty samples the history keeps.
        watched.Snapshot = Database(backupState: 1);
        watched.Clock.Advance(TimeSpan.FromHours(24));
        for (TimeSpan locked = TimeSpan.Zero; locked < TimeSpan.FromHours(1); locked += interval)
        {
            (await watched.SweepAsync()).Of("F04").Should().BeEmpty("the lock has been seen for {0}", locked);
            watched.Clock.Advance(interval);
        }

        HealthReportFinding finding = (await watched.SweepAsync()).Of("F04").Single();
        finding.Evidence.Single(static x => x.Label == "Locked at every check since").Value.Should().Be("1 h ago");
    }

    // ------------------------------------------------------------------------------------------------------------ a server that cannot be reached

    [Fact]
    public async Task A_server_that_cannot_be_reached_is_said_to_be_that()
    {
        using ServiceProvider host = FirebirdHost.Build(
            options => options.AddDataSource("db", static _ => new CountingFirebirdDataSource("Data Source=127.0.0.1;Port=1;Database=/data/orders.fdb;User=app;Password=apppw")),
            services => services.AddSingleton<IFirebirdActivitySnapshots>(new HealthBed.Snapshots(Database())));

        HealthReport report = await HealthBed.ReportAsync(host);

        HealthCheckStatus catalog = report.Status("F10");
        catalog.Outcome.Should().Be(HealthCheckOutcome.Failed);
        catalog.Problem.Should().Be(FirebirdWords.ReadConnectionLost);
    }

    /// <summary>The module over a stated snapshot, on a clock the test moves.</summary>
    private sealed class Watched : IAsyncDisposable
    {
        private readonly ServiceProvider host;
        private readonly HealthBed.Snapshots snapshots;

        public Watched(FirebirdActivitySnapshot snapshot, TimeSpan? interval = null)
        {
            snapshots = new HealthBed.Snapshots(snapshot);
            host = FirebirdHost.Build(
                options =>
                {
                    options.AddDataSource("db", static _ => new CountingFirebirdDataSource(HealthBed.ConnectionString));
                    options.Capabilities.ViewDatabaseActivity = true;
                    options.HealthInterval = interval ?? options.HealthInterval;
                },
                services =>
                {
                    services.AddSingleton<TimeProvider>(Clock);
                    services.AddSingleton<IFirebirdActivitySnapshots>(snapshots);
                });
        }

        public ManualTimeProvider Clock { get; } = new(ActivitySamples.ReadAt);

        public FirebirdActivitySnapshot Snapshot
        {
            set => snapshots.Snapshot = value;
        }

        /// <summary>The report <paramref name="later" /> than the last one; a sweep runs when the last is older than the interval.</summary>
        public Task<HealthReport> SweepAsync(TimeSpan later = default)
        {
            Clock.Advance(later);

            return HealthBed.ReportAsync(host);
        }

        public ValueTask DisposeAsync() => host.DisposeAsync();
    }
}
