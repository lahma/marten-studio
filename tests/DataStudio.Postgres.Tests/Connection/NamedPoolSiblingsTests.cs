using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Connection;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Diagnostics;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Health.Checks;
using DataStudio.Postgres.Services.Health.Export;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Postgres.Tests.Connection;

/// <summary>
/// Issue #56: C18 counts the pools of data sources the host <em>named</em>. Npgsql reports a named data source's pool to its
/// meter under the name, not the connection string, so the name alone says nothing; the studio identifies it through the data
/// sources it already resolves - the one swept, the registered and listed sources - and says "not judged" for a named pool it
/// cannot identify, instead of "nothing found". The pool names come from a meter of the test's own, the data sources are real
/// <see cref="NpgsqlDataSource" />s that never connect, and the sources are the studio's real provider.
/// </summary>
public sealed class NamedPoolSiblingsTests
{
    private const string Own = "Host=127.0.0.1;Port=1;Database=orders;Username=app;Timeout=1";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static NpgsqlDataSource Source(string? name, string connectionString) =>
        new NpgsqlDataSourceBuilder(connectionString) { Name = name }.Build();

    /// <summary>The name Npgsql reports <paramref name="dataSource" />'s pool under - the connection string, unless it was named.</summary>
    private static string PoolOf(NpgsqlDataSource dataSource) =>
        NamedPoolIdentities.NameOf(dataSource) ?? throw new InvalidOperationException("The restored Npgsql has no readable data source name.");

    // ----------------------------------------------------------------------------------------------
    // The counting
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_named_pool_with_an_identity_counts_like_an_unnamed_pool_of_that_identity()
    {
        string identity = ConnectionPoolSiblings.IdentityOf(Own)!;
        NpgsqlPoolReading[] readings =
        [
            new(Own, 0, 0, 100),
            new("scheduler", 0, 0, 20),
            new("somewhere-else", 0, 0, 50),
        ];

        ConnectionPoolSiblings siblings = ConnectionPoolSiblings.Count(
            identity,
            readings,
            new Dictionary<string, string>
            {
                ["scheduler"] = identity,
                ["somewhere-else"] = ConnectionPoolSiblings.IdentityOf("Host=127.0.0.1;Port=1;Database=other;Username=app")!,
            });

        siblings.Should().Be(new ConnectionPoolSiblings(2, 120, 0), "the other database's named pool is identified and not counted, and is not unidentified either");
    }

    [Fact]
    public void A_named_pool_nobody_identifies_stays_unidentified_and_is_counted_as_such()
    {
        string identity = ConnectionPoolSiblings.IdentityOf(Own)!;
        NpgsqlPoolReading[] readings = [new(Own, 0, 0, 100), new("ghost", 0, 0, 100), new("scheduler", 0, 0, 100)];

        ConnectionPoolSiblings.NamedPools(readings).Should().BeEquivalentTo("ghost", "scheduler");

        ConnectionPoolSiblings.Count(identity, readings).Should().Be(new ConnectionPoolSiblings(1, 100, 2), "as before the identification");
        ConnectionPoolSiblings.Count(identity, readings, new Dictionary<string, string> { ["scheduler"] = identity })
            .Should().Be(new ConnectionPoolSiblings(2, 200, 1));
    }

    // ----------------------------------------------------------------------------------------------
    // The verdict
    // ----------------------------------------------------------------------------------------------

    private static HealthVerdict Verdict(ConnectionFacts facts) =>
        new SiblingPoolsCheck().Evaluate(facts, HealthEvaluation.At(ConnectionCheckFacts.At));

    [Theory]
    [InlineData(0, 1, "Not judged for 1 named pool(s) of this process that the studio cannot identify", "no pool it can identify connects to this database as this login.")]
    [InlineData(1, 3, "Not judged for 3 named pool(s) of this process that the studio cannot identify", "one pool of this process connects to this database as this login.")]
    public void A_quiet_verdict_with_unidentified_named_pools_says_it_did_not_judge_them(int pools, int unidentified, string first, string second)
    {
        HealthVerdict verdict = Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(pools, pools == 0 ? null : 100, unidentified)));

        verdict.Findings.Should().BeEmpty("quiet, not unavailable: no variant, no new code");
        verdict.Note.Should().Contain(first).And.Contain("a data source named with NpgsqlDataSourceBuilder.Name, or on Npgsql 11 given an Application Name, that the studio does not resolve").And.EndWith(second);
    }

    [Theory]
    [InlineData(2, "this data source's pool shares its name with 1 other pool of this process, which cannot be told apart.")]
    [InlineData(3, "this data source's pool shares its name with 2 other pools of this process, which cannot be told apart.")]
    public void A_shared_name_of_the_sweeps_own_pool_is_said_as_such_and_no_finding_is_invented(int reporters, string sentence)
    {
        // Npgsql 11 names a pool after its Application Name: the own data source and its siblings report under one name.
        string identity = ConnectionPoolSiblings.IdentityOf(Own)!;
        NpgsqlPoolReading[] readings = [new("my-app", 0, 0, 100, Reporters: reporters)];

        ConnectionPoolSiblings siblings = ConnectionPoolSiblings.Count(
            identity,
            readings,
            new Dictionary<string, string> { ["my-app"] = identity },
            ownPoolName: "my-app");

        siblings.Should().Be(new ConnectionPoolSiblings(0, null, reporters, SharedOwnName: reporters - 1), "not judged, and counted as pools not names");

        HealthVerdict verdict = Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: siblings));

        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Contain("Not judged for " + reporters + " named pool(s)").And.EndWith("; " + sentence).And.NotContain("no pool it can identify");
    }

    [Fact]
    public void A_pool_alone_under_its_name_is_identified_and_a_shared_name_of_another_pool_is_not_the_sweeps_own()
    {
        string identity = ConnectionPoolSiblings.IdentityOf(Own)!;
        Dictionary<string, string> named = new() { ["my-app"] = identity, ["theirs"] = identity };

        ConnectionPoolSiblings.Count(identity, [new("my-app", 0, 0, 100)], named, ownPoolName: "my-app")
            .Should().Be(new ConnectionPoolSiblings(1, 100, 0));

        ConnectionPoolSiblings.Count(identity, [new("my-app", 0, 0, 100), new("theirs", 0, 0, 100, Reporters: 2)], named, ownPoolName: "my-app")
            .Should().Be(new ConnectionPoolSiblings(1, 100, 2), "two other pools share a name, which is not the sweep's own");
    }

    [Fact]
    public void With_pools_identified_beside_a_shared_own_name_the_note_says_both()
    {
        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(1, 100, 2, SharedOwnName: 1))).Note
            .Should().EndWith("this data source's pool shares its name with 1 other pool of this process, which cannot be told apart; besides it, one pool of this process connects to this database as this login.");
    }

    [Fact]
    public void A_finding_says_the_own_pool_is_not_among_the_pools_it_counted_when_its_name_is_shared()
    {
        HealthFinding finding = Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(2, 200, 3, SharedOwnName: 2))).Findings.Single();

        finding.Caveat.Should().Contain("This data source's pool shares its name with 2 other pools of this process, which cannot be told apart, so it is not among the pools counted.");

        HealthFinding unshared = Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(2, 200, 1))).Findings.Single();

        unshared.Caveat.Should().NotContain("not among the pools counted");
    }

    [Fact]
    public void C01s_ambiguity_text_is_true_when_pools_of_other_databases_share_an_Application_Name()
    {
        // On Npgsql 11 a pool is named after its Application Name, so the pools that cannot be told apart need not share the connection string.
        string text = PostgresText.Instance.AmbiguousPoolNotChecked;

        text.Should().Contain("reports under the name of this data source's pool - its connection string, or on Npgsql 11 its Application Name")
            .And.Contain("on Npgsql 11 a data source of another database with the same Application Name")
            .And.Contain("naming the other data source (NpgsqlDataSourceBuilder.Name), or giving its connections an Application Name of their own, tells them apart", "the remedy is kept")
            .And.NotContain("uses this database's connection string");
    }

    [Fact]
    public void A_lone_multi_host_data_source_is_told_as_its_own_hosts_and_not_as_another_data_source()
    {
        const string Hosts = "Host=127.0.0.1,127.0.0.2;Port=1;Database=orders;Username=app";
        string identity = ConnectionPoolSiblings.IdentityOf(Hosts)!;

        // Npgsql reports one pool per host under the data source's name, and the multi-host data source itself none.
        ConnectionPoolSiblings alone = ConnectionPoolSiblings.Count(identity, [new("two-hosts", 0, 0, 100, Reporters: 2)], ownPoolName: "two-hosts");

        alone.Should().Be(new ConnectionPoolSiblings(0, null, 2, SharedOwnName: 1, OwnHosts: 2));

        string? note = Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: alone)).Note;

        note.Should().EndWith("this data source's 2 pools, one for each of its hosts, report under one name, which cannot be told apart.")
            .And.NotContain("other pool");

        // A third pool under the same name is another data source's, and is said so.
        ConnectionPoolSiblings crowded = ConnectionPoolSiblings.Count(identity, [new("two-hosts", 0, 0, 100, Reporters: 3)], ownPoolName: "two-hosts");

        crowded.Should().Be(new ConnectionPoolSiblings(0, null, 3, SharedOwnName: 2, OwnHosts: 2));
        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: crowded)).Note
            .Should().EndWith("this data source's 2 pools, one for each of its hosts, share their name with 1 other pool of this process, which cannot be told apart.");

        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(1, 100, 2, SharedOwnName: 1, OwnHosts: 2))).Note
            .Should().EndWith("report under one name, which cannot be told apart; besides them, one pool of this process connects to this database as this login.");
    }

    [Fact]
    public void With_every_pool_identified_the_quiet_verdicts_are_as_they_were()
    {
        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(1, 100, 0))).Note
            .Should().Be("Only one Npgsql pool in this process connects to this database as this login.");
        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(0, null, 0))).Note
            .Should().StartWith("No Npgsql pool of this process that connects to this database as this login reports to Npgsql's meter")
            .And.Contain("pooling is off, or the pools are named or multi-host", "the hedge stays: a named or multi-host pool the meter reports under another name is not this one");
    }

    [Fact]
    public void The_quiet_note_gives_the_reasons_that_are_true_and_counts_pools_not_names()
    {
        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(1, 100, 1))).Note
            .Should().NotContain("naming no host").And.NotContain("in time");

        // A hostless pool is not a named pool: it is counted and said apart.
        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(1, 100, 3, NoHost: 2))).Note
            .Should().Contain("Not judged for 1 named pool(s)").And.Contain("and for 2 pool(s) whose name is a connection string naming no host").And.NotContain("in time");

        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(1, 100, 2, NoHost: 2))).Note
            .Should().StartWith("Not judged for 2 pool(s) whose name is a connection string naming no host").And.NotContain("named pool");

        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(1, 100, 3, CutOff: 2))).Note
            .Should().Contain("2 of them not judged because the studio could not identify them in time");
    }

    [Fact]
    public void Several_reporters_under_one_identified_name_are_not_judged_and_a_hostless_connection_string_is_counted_as_such()
    {
        string identity = ConnectionPoolSiblings.IdentityOf(Own)!;
        NpgsqlPoolReading[] readings =
        [
            new(Own, 0, 0, 100),
            new("shared-name", 0, 0, 100, Reporters: 3),
            new("Database=orders;Username=app", 0, 0, 100, Reporters: 2),
        ];

        ConnectionPoolSiblings siblings = ConnectionPoolSiblings.Count(
            identity,
            readings,
            new Dictionary<string, string> { ["shared-name"] = identity });

        siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 5, NoHost: 2), "pools, not names: three under the shared name and two without a host");
        ConnectionPoolSiblings.NamedPools(readings).Should().BeEquivalentTo("shared-name");
    }

    [Fact]
    public void A_finding_counts_the_named_pools_it_could_not_identify_under_its_new_label()
    {
        HealthFinding finding = Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(2, 200, 1))).Findings.Single();

        finding.Evidence.Should().Contain(x => x.Label == "Named pools not identified" && x.Value == "1");
        finding.Caveat.Should().Contain("counted when the studio resolves it").And.Contain("(1 here)");
    }

    [Fact]
    public void The_texts_that_say_why_a_pool_is_not_judged_name_both_causes_of_a_pool_name()
    {
        // The same words on every Npgsql: on 11 the Application Name names a pool, on 9 and 10 only the builder's Name does.
        HealthFinding finding = Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(2, 200, 1))).Findings.Single();

        finding.Caveat.Should().Contain("given a Name of its own - or, on Npgsql 11, an Application Name, which names its pool when it has no Name -");

        Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(1, 100, 1))).Note
            .Should().Contain("NpgsqlDataSourceBuilder.Name, or on Npgsql 11 given an Application Name,");

        PoolSaturationCheck.PoolNotReported.Should().Contain("NpgsqlDataSourceBuilder.Name").And.Contain("its Application Name on Npgsql 11");
    }

    // ----------------------------------------------------------------------------------------------
    // The read, through the studio's own source provider
    // ----------------------------------------------------------------------------------------------

    /// <summary>The facts the sweep reads, and what the studio logged while it did, at Trace.</summary>
    private sealed record Read(ConnectionFacts Facts, string Logs);

    /// <summary>
    /// Reads <see cref="ConnectionFacts" /> for <paramref name="target" /> in a container with the studio's real source provider,
    /// where Npgsql's meter is a meter of the test's own that reports <paramref name="reported" /> as the process's pools.
    /// </summary>
    private static async Task<Read> ReadAsync(
        NpgsqlDataSource target,
        string[] reported,
        Action<PostgresDiagnosticsOptions>? configure = null,
        Action<IServiceCollection>? services = null)
    {
        await using ReadRig rig = new(target, reported, configure, services);

        return await rig.ReadAsync();
    }

    /// <summary>One container, read as often as a test wants: what is kept across reads (the asks in flight) is the container's.</summary>
    private sealed class ReadRig : IAsyncDisposable
    {
        private readonly NpgsqlDataSource target;
        private readonly Meter meter;
        private readonly CapturingProvider logs = new();
        private readonly ServiceProvider provider;

        public ReadRig(
            NpgsqlDataSource target,
            string[] reported,
            Action<PostgresDiagnosticsOptions>? configure,
            Action<IServiceCollection>? services)
        {
            this.target = target;

            string meterName = "DataStudio.Postgres.Tests.Named." + Guid.NewGuid().ToString("N");
            meter = new Meter(meterName);

            NpgsqlPoolInstruments names = NpgsqlPoolInstruments.UpToNpgsql9;
            meter.CreateObservableUpDownCounter(names.Usage, () => reported.SelectMany(pool => new[]
            {
                new Measurement<int>(0, new KeyValuePair<string, object?>(names.PoolNameTag, pool), new KeyValuePair<string, object?>(names.StateTag, "idle")),
                new Measurement<int>(0, new KeyValuePair<string, object?>(names.PoolNameTag, pool), new KeyValuePair<string, object?>(names.StateTag, "used")),
            }));
            meter.CreateObservableUpDownCounter(names.Max, () => reported.Select(pool => new Measurement<int>(100, new KeyValuePair<string, object?>(names.PoolNameTag, pool))));

            ServiceCollection collection = new();
            collection.AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
            collection.AddSingleton(new SessionPoolObserver(meterName));
            collection.AddSingleton(target);
            services?.Invoke(collection);
            collection.AddPostgresDiagnostics(configure);

            provider = collection.BuildServiceProvider();
        }

        /// <summary>The asks of the identity sources still running in this container.</summary>
        public PoolIdentityAsks Asks => provider.GetRequiredService<PoolIdentityAsks>();

        public async Task<Read> ReadAsync()
        {
            await using AsyncServiceScope scope = provider.CreateAsyncScope();

            DataSourceOnly database = new(target);
            ResolvedSource resolved = new(new StudioScope("default", "default", null), new StudioSourceRegistration("default", "Default", StudioSourceKind.DataSource), database);
            await using HealthConnection connection = new(database);

            HealthCheckContext context = new(
                resolved,
                scope.ServiceProvider.GetRequiredService<IDiagnosticsSettings>(),
                NoStudioRuntime.Instance,
                scope.ServiceProvider,
                new HealthSqlRunner(connection, new ReadOnlySqlOptions(), null),
                ConnectionCheckFacts.At,
                new HealthSweepMemo(),
                Token);

            ConnectionFacts facts = await ConnectionFacts.ReadAsync(context, Token);
            facts.Siblings.Should().NotBeNull("the observer is the test's, and the data source's identity parses");

            return new Read(facts, logs.Text());
        }

        public async ValueTask DisposeAsync()
        {
            await provider.DisposeAsync();
            meter.Dispose();
        }
    }

    [Fact]
    public async Task A_named_source_the_studio_lists_beside_an_unnamed_one_to_the_same_identity_is_two_pools()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");

        // A keyed registration, listed under a name of the studio's own: the way a host hands the studio a source of its own.
        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), "scheduler-pool"],
            configure: o => o.AddDataSource("scheduler", sp => sp.GetRequiredKeyedService<NpgsqlDataSource>("scheduler")),
            services: s => s.AddKeyedSingleton("scheduler", scheduler));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0));

        HealthFinding finding = Verdict(read.Facts).Findings.Should().ContainSingle().Subject;
        finding.Evidence.Should().Contain(x => x.Label == "Pools to this database as this login" && x.Value == "2");
        finding.Evidence.Should().NotContain(static x => x.Label.StartsWith("Named pools", StringComparison.Ordinal), "none was left out");
    }

    // ----------------------------------------------------------------------------------------------
    // IPostgresPoolIdentitySource (issue #209): identified, never listed
    // ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_named_pool_known_only_through_an_identity_source_is_counted_and_C18_judges_it()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        IdentitySource identity = new(scheduler);

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), PoolOf(scheduler)], services: s => s.AddSingleton<IPostgresPoolIdentitySource>(identity));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0));
        identity.Calls.Should().Be(1);

        HealthFinding finding = Verdict(read.Facts).Findings.Should().ContainSingle().Subject;
        finding.Evidence.Should().Contain(x => x.Label == "Pools to this database as this login" && x.Value == "2");
        finding.Evidence.Should().NotContain(static x => x.Label.StartsWith("Named pools", StringComparison.Ordinal), "none was left out");
    }

    [Fact]
    public async Task Two_identity_sources_are_both_asked_until_every_named_pool_is_identified()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        await using NpgsqlDataSource orm = Source("orm-pool", Own + ";Application Name=orm");
        await using NpgsqlDataSource later = Source("later-pool", Own + ";Application Name=later");
        IdentitySource first = new(scheduler);
        IdentitySource second = new(orm);
        IdentitySource third = new(later);

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), PoolOf(scheduler), PoolOf(orm)],
            services: s => s.AddSingleton<IPostgresPoolIdentitySource>(first).AddSingleton<IPostgresPoolIdentitySource>(second).AddSingleton<IPostgresPoolIdentitySource>(third));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(3, 300, 0));
        first.Calls.Should().Be(1);
        second.Calls.Should().Be(1);
        third.Calls.Should().Be(0, "every named pool was identified before it: nothing is asked beyond what is needed");
    }

    [Fact]
    public async Task An_identity_source_is_not_asked_when_every_pool_name_parses_nor_at_registration()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        // Not an Application Name: Npgsql 11 reports an unnamed data source's pool under its application name when it has one.
        await using NpgsqlDataSource sibling = Source(null, Own + ";Command Timeout=7");
        IdentitySource identity = new() { Throws = new InvalidOperationException("S3NT1NEL identity source") };

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), PoolOf(sibling)], services: s => s.AddSingleton<IPostgresPoolIdentitySource>(identity));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0));
        identity.Calls.Should().Be(0, "neither registration, the container's build nor a read whose names all parse asks it");
    }

    [Fact]
    public async Task An_identity_source_that_throws_is_contained_and_the_next_one_is_still_asked()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        IdentitySource broken = new() { Throws = new InvalidOperationException("the host's source failed") };
        IdentitySource good = new(scheduler);

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), PoolOf(scheduler), "ghost"],
            services: s => s.AddSingleton<IPostgresPoolIdentitySource>(broken).AddSingleton<IPostgresPoolIdentitySource>(good));

        broken.Calls.Should().Be(1);
        good.Calls.Should().Be(1);
        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 1), "the ghost stays not identified, and nothing else broke");
    }

    [Fact]
    public async Task An_identity_source_that_cannot_be_resolved_is_no_source()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), "ghost"],
            services: s => s.AddSingleton<IPostgresPoolIdentitySource>(_ => throw new InvalidOperationException("the host's constructor failed")));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1));
    }

    [Fact]
    public async Task A_slow_identity_source_is_cut_off_by_QueryTimeout_and_the_pools_it_would_have_identified_are_said_not_identified_in_time()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        using ManualResetEventSlim release = new(false);
        IdentitySource slow = new(scheduler) { Gate = release };
        IdentitySource after = new(scheduler);

        try
        {
            // The source is gated on an event that nothing sets until the end: it never returns within the budget, however fast the machine.
            Read read = await ReadAsync(
                unnamed,
                [PoolOf(unnamed), PoolOf(scheduler)],
                configure: o => o.QueryTimeout = TimeSpan.FromSeconds(1),
                services: s => s.AddSingleton<IPostgresPoolIdentitySource>(slow).AddSingleton<IPostgresPoolIdentitySource>(after));

            read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, CutOff: 1));
            slow.Calls.Should().Be(1);
            after.Calls.Should().Be(0, "the budget is over: no source is asked after it");
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task A_source_that_never_returns_is_asked_by_one_caller_at_a_time_and_again_once_it_has_returned()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        using ManualResetEventSlim release = new(false);
        IdentitySource blocked = new(scheduler) { Gate = release };
        string[] reported = [PoolOf(unnamed), PoolOf(scheduler)];

        await using ReadRig rig = new(
            unnamed,
            reported,
            o => o.QueryTimeout = TimeSpan.FromSeconds(1),
            s => s.AddSingleton<IPostgresPoolIdentitySource>(blocked));

        try
        {
            Read first = await rig.ReadAsync();
            first.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, CutOff: 1), "the budget gave it up");
            blocked.Calls.Should().Be(1);
            rig.Asks.Running.Should().Be(1, "its thread is still blocked in the host's code");

            Read second = await rig.ReadAsync();
            second.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, CutOff: 1), "not asked again, and its pool is not identified in time");
            blocked.Calls.Should().Be(1, "one call at a time: no second thread is parked");
        }
        finally
        {
            release.Set();
        }

        SpinWait.SpinUntil(() => rig.Asks.Running == 0, TimeSpan.FromSeconds(30)).Should().BeTrue("the abandoned ask finishes once the source returns, and is removed");

        Read third = await rig.ReadAsync();
        third.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0));
        blocked.Calls.Should().Be(2, "once it has returned it is asked again");
    }

    [Fact]
    public async Task Two_overlapping_walks_over_a_healthy_source_both_count_the_pool_and_neither_is_cut_off()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        using ManualResetEventSlim release = new(false);
        IdentitySource source = new(scheduler) { Gate = release };

        await using ReadRig rig = new(unnamed, [PoolOf(unnamed), PoolOf(scheduler)], null, s => s.AddSingleton<IPostgresPoolIdentitySource>(source));

        try
        {
            Task<Read> first = Task.Run(() => rig.ReadAsync(), Token);
            SpinWait.SpinUntil(() => source.Calls == 1, TimeSpan.FromSeconds(30)).Should().BeTrue("the first walk's ask is running");

            // The second walk finds the first's ask running and waits for it; or, if it is late, finds nothing running. Either way it asks itself.
            Task<Read> second = Task.Run(() => rig.ReadAsync(), Token);

            release.Set();

            Read[] reads = await Task.WhenAll(first, second);

            foreach (Read read in reads)
            {
                read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0), "a healthy source that two walks overlap on leaves neither walk cut off");
            }

            source.Calls.Should().Be(2, "each walk asked for itself; an answer is never another walk's");
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task A_walk_whose_budget_ends_while_the_first_ask_is_still_running_is_cut_off_and_never_calls_the_source()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        using ManualResetEventSlim release = new(false);
        IdentitySource blocked = new(scheduler) { Gate = release };

        await using ReadRig rig = new(
            unnamed,
            [PoolOf(unnamed), PoolOf(scheduler)],
            o => o.QueryTimeout = TimeSpan.FromSeconds(1),
            s => s.AddSingleton<IPostgresPoolIdentitySource>(blocked));

        try
        {
            Task<Read> first = Task.Run(() => rig.ReadAsync(), Token);
            SpinWait.SpinUntil(() => blocked.Calls == 1, TimeSpan.FromSeconds(30)).Should().BeTrue("the first walk's ask is running, and stays so");

            Task<Read> waiter = Task.Run(() => rig.ReadAsync(), Token);

            Read[] reads = await Task.WhenAll(first, waiter);

            foreach (Read read in reads)
            {
                read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, CutOff: 1), "the budget ended before it had asked and been answered");
            }

            blocked.Calls.Should().Be(1, "the waiter never called the source: one thread is parked, not two");
            rig.Asks.Running.Should().Be(1);
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task A_source_that_throws_after_it_was_abandoned_raises_no_unobserved_task_exception()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        using ManualResetEventSlim release = new(false);
        IdentitySource late = new(scheduler) { Gate = release, Throws = new InvalidOperationException("S3NT1NEL-abandoned-failure") };
        ConcurrentQueue<string> unobserved = new();

        // The event is process-wide and other classes run beside this one: only what carries this test's own sentinel is its.
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            string text = args.Exception.ToString();

            if (text.Contains("S3NT1NEL-abandoned-failure", StringComparison.Ordinal))
            {
                unobserved.Enqueue(text);
            }
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;

        try
        {
            await using ReadRig rig = new(
                unnamed,
                [PoolOf(unnamed), PoolOf(scheduler)],
                o => o.QueryTimeout = TimeSpan.FromSeconds(1),
                s => s.AddSingleton<IPostgresPoolIdentitySource>(late));

            Read read = await rig.ReadAsync();
            read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, CutOff: 1));

            release.Set();
            SpinWait.SpinUntil(() => rig.Asks.Running == 0, TimeSpan.FromSeconds(30)).Should().BeTrue("the abandoned ask threw and ended");

            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            unobserved.Should().BeEmpty("what an abandoned source threw is read and dropped, never left to the finalizer");
            read.Logs.Should().NotContain("S3NT1NEL-abandoned-failure", "and never logged");
        }
        finally
        {
            release.Set();
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    [Fact]
    public async Task A_null_source_is_skipped_and_the_sources_after_it_are_still_asked()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        IdentitySource after = new(scheduler);

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), PoolOf(scheduler)],
            services: s => s.AddSingleton<IPostgresPoolIdentitySource>(_ => null!).AddSingleton<IPostgresPoolIdentitySource>(after));

        after.Calls.Should().Be(1);
        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0));
    }

    [Fact]
    public async Task An_endless_sequence_of_null_elements_is_read_no_further_than_the_cap_and_says_it_was_cut_off()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        int produced = 0;
        IEnumerable<NpgsqlDataSource> Nulls()
        {
            while (true)
            {
                Interlocked.Increment(ref produced);
                yield return null!;
            }
        }

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), "ghost"],
            services: s => s.AddSingleton<IPostgresPoolIdentitySource>(new LazySource(Nulls)));

        produced.Should().Be(NamedPoolIdentities.MaxExamined + 1, "null elements count toward the look, so the thread is not held for the whole budget: the cap's room (one held by the studio), then one more to see there is more");
        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, CutOff: 1));
    }

    [Fact]
    public async Task A_scoped_and_a_transient_identity_source_are_resolved_in_the_walks_scope_and_disposed_with_it()
    {
        // The Connection page's reader is a singleton over the root provider, and scopes are validated: a scoped source resolved from the
        // root would throw, so it is asked in the scope of the walk, which disposes what it made.
        const string Own = "Host=127.0.0.1;Port=1;Database=orders;Username=app;Timeout=1";

        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scoped = Source("scoped-pool", Own + ";Application Name=scoped");
        await using NpgsqlDataSource transient = Source("transient-pool", Own + ";Application Name=transient");
        Probe probe = new(scoped, transient);

        string meterName = "DataStudio.Postgres.Tests.Named." + Guid.NewGuid().ToString("N");
        using Meter meter = new(meterName);
        NpgsqlPoolInstruments names = NpgsqlPoolInstruments.UpToNpgsql9;
        string[] reported = [PoolOf(unnamed), "scoped-pool", "transient-pool"];
        meter.CreateObservableUpDownCounter(names.Usage, () => reported.SelectMany(pool => new[]
        {
            new Measurement<int>(0, new KeyValuePair<string, object?>(names.PoolNameTag, pool), new KeyValuePair<string, object?>(names.StateTag, "idle")),
            new Measurement<int>(0, new KeyValuePair<string, object?>(names.PoolNameTag, pool), new KeyValuePair<string, object?>(names.StateTag, "used")),
        }));
        meter.CreateObservableUpDownCounter(names.Max, () => reported.Select(pool => new Measurement<int>(100, new KeyValuePair<string, object?>(names.PoolNameTag, pool))));

        ServiceCollection collection = new();
        collection.AddLogging();
        collection.AddSingleton(new SessionPoolObserver(meterName));
        collection.AddSingleton(unnamed);
        collection.AddSingleton(probe);
        collection.AddScoped<IPostgresPoolIdentitySource, ScopedPools>();
        collection.AddTransient<IPostgresPoolIdentitySource, TransientPools>();
        collection.AddDataStudio().AddPostgres();

        await using ServiceProvider root = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });

        DataSourceOnly database = new(unnamed);
        ResolvedSource resolved = new(new StudioScope("default", "default", null), new StudioSourceRegistration("default", "Default", StudioSourceKind.DataSource), database);

        ConnectionFacts facts = await root.GetRequiredService<DataStudio.Postgres.Services.Connection.IConnectionFactsSource>().GetAsync(resolved, Token);

        facts.Siblings.Should().Be(new ConnectionPoolSiblings(3, 300, 0), "both were asked, each in the walk's scope");
        probe.ScopedDisposed.Should().BeTrue("the scoped source is disposed with the walk's scope");
        probe.TransientDisposed.Should().BeTrue("so is the transient one");
    }

    private sealed record Probe(NpgsqlDataSource Scoped, NpgsqlDataSource Transient)
    {
        public bool ScopedDisposed { get; set; }

        public bool TransientDisposed { get; set; }
    }

    private sealed class ScopedPools(Probe probe) : IPostgresPoolIdentitySource, IDisposable
    {
        public IEnumerable<NpgsqlDataSource> GetDataSources() => [probe.Scoped];

        public void Dispose() => probe.ScopedDisposed = true;
    }

    private sealed class TransientPools(Probe probe) : IPostgresPoolIdentitySource, IDisposable
    {
        public IEnumerable<NpgsqlDataSource> GetDataSources() => [probe.Transient];

        public void Dispose() => probe.TransientDisposed = true;
    }

    [Fact]
    public void The_quiet_note_and_the_caveat_name_the_identity_source_as_the_remedy_of_a_pool_the_studio_cannot_identify_and_only_of_that()
    {
        const string Remedy = "registering an IPostgresPoolIdentitySource that returns the data source lets the advisor identify the pool";

        HealthVerdict quiet = Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(1, 100, 2)));
        string note = quiet.Note!;

        note.Should().Contain("that the studio does not resolve (" + Remedy + "), or several data sources that share one name");
        note.Should().NotContain("share one name (", "the remedy is not said to fix several data sources that share one name");
        note.Should().NotContain("listing the data source", "the alternative is the Postgres module's, and is in the docs");

        HealthFinding finding = Verdict(ConnectionCheckFacts.Facts("Host=db.example", siblings: new ConnectionPoolSiblings(2, 200, 1))).Findings.Should().ContainSingle().Subject;

        finding.Caveat.Should().Contain("A named pool the studio does not resolve can be identified by registering an IPostgresPoolIdentitySource that returns the data source. Several pools");
        finding.Caveat.Should().NotContain("share one name (", "nor is the remedy said to fix a shared name");
        finding.Caveat.Should().NotContain("listing the data source");
        finding.Caveat.Should().NotContain("MartenOptions").And.NotContain("AddMarten");
    }

    [Fact]
    public async Task A_null_result_and_a_null_element_of_an_identity_source_are_ignored()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        IdentitySource none = new() { ReturnsNull = true };
        IdentitySource holes = new(null, scheduler, null);

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), PoolOf(scheduler)],
            services: s => s.AddSingleton<IPostgresPoolIdentitySource>(none).AddSingleton<IPostgresPoolIdentitySource>(holes));

        none.Calls.Should().Be(1);
        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0));
    }

    [Fact]
    public async Task The_identity_sources_share_the_walks_cap_the_last_admitted_source_is_looked_at_and_the_next_is_cut_off()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource other = Source("someone-elses", "Host=127.0.0.1;Port=1;Database=reports;Username=app;Timeout=1");
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");

        // The studio's own sources use all but one of the cap: the identity source's first data source is the last one admitted.
        CountingProvider room = new() { Yields = other, YieldCount = NamedPoolIdentities.MaxExamined - 1 };
        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), PoolOf(scheduler)],
            services: s => s.AddScoped<IStudioSourceProvider>(_ => room).AddSingleton<IPostgresPoolIdentitySource>(new IdentitySource(scheduler)));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0));

        // All of the cap is used: the identity source's data source is beyond it.
        CountingProvider full = new() { Yields = other, YieldCount = NamedPoolIdentities.MaxExamined };
        IdentitySource beyond = new(scheduler);
        read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), PoolOf(scheduler)],
            services: s => s.AddScoped<IStudioSourceProvider>(_ => full).AddSingleton<IPostgresPoolIdentitySource>(beyond));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, CutOff: 1));
    }

    [Fact]
    public async Task An_identity_source_is_read_no_further_than_the_cap_allows()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource other = Source("someone-elses", "Host=127.0.0.1;Port=1;Database=reports;Username=app;Timeout=1");
        int produced = 0;
        IEnumerable<NpgsqlDataSource> Endless()
        {
            while (true)
            {
                Interlocked.Increment(ref produced);
                yield return other;
            }
        }

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), "ghost"],
            services: s => s.AddSingleton<IPostgresPoolIdentitySource>(new LazySource(Endless)));

        // The studio's own provider held one (the data source the application registered), so the cap has MaxExamined - 1 left.
        // Room plus one are looked at, and one more is produced to see there is more.
        produced.Should().Be(NamedPoolIdentities.MaxExamined + 1, "the sequence is read until one element beyond the cap's room shows up, and no further");
        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, CutOff: 1));
    }

    [Fact]
    public async Task An_identity_sources_data_sources_never_become_sources_of_the_studio()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource scheduler = Source("scheduler-pool", Own + ";Application Name=scheduler");
        IdentitySource identity = new(scheduler);

        ServiceCollection collection = new();
        collection.AddLogging();
        collection.AddSingleton(unnamed);
        collection.AddSingleton<IPostgresPoolIdentitySource>(identity);
        collection.AddDataStudio().AddPostgres();

        await using ServiceProvider provider = collection.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IStudioSourceProvider sources = scope.ServiceProvider.GetRequiredService<IStudioSourceProvider>();

        sources.Registrations().Should().ContainSingle("the picker lists the one data source the application registered, never the identity source's");

        List<System.Data.Common.DbDataSource> held = [];

        await foreach (System.Data.Common.DbDataSource dataSource in sources.HeldDataSourcesAsync(Token))
        {
            held.Add(dataSource);
        }

        held.Should().NotContain(scheduler);
        identity.Calls.Should().Be(0, "listing the studio's sources, like registering, never asks an identity source");
    }

    [Fact]
    public async Task A_named_source_the_studio_does_not_resolve_is_not_judged_and_the_verdict_says_so()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource hidden = Source("kept-to-itself", Own + ";Application Name=hidden");

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), PoolOf(hidden)]);

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1));

        HealthVerdict verdict = Verdict(read.Facts);
        verdict.Findings.Should().BeEmpty();
        verdict.Note.Should().Contain("Not judged for 1 named pool(s)").And.EndWith("one pool of this process connects to this database as this login.");
    }

    [Fact]
    public async Task Of_two_named_pools_the_one_the_studio_resolves_is_counted_and_the_other_is_not_judged()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource listed = Source("listed-pool", Own + ";Application Name=listed");
        await using NpgsqlDataSource hidden = Source("kept-to-itself", Own + ";Application Name=hidden");

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), PoolOf(listed), PoolOf(hidden)],
            configure: o => o.AddDataSource("listed", _ => listed));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 1));

        HealthFinding finding = Verdict(read.Facts).Findings.Should().ContainSingle().Subject;
        finding.Evidence.Should().Contain(x => x.Label == "Named pools not identified" && x.Value == "1");
    }

    [Fact]
    public async Task The_data_source_being_swept_is_identified_when_the_host_named_it()
    {
        // A host that sets NpgsqlDataSourceBuilder.Name on the data source the studio reads: its own pool reports a name, and used
        // to be "not found" - zero pools to the very database being read.
        await using NpgsqlDataSource named = Source("orders-db", Own);

        Read read = await ReadAsync(named, [PoolOf(named)]);

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 0));
    }

    [Fact]
    public async Task A_named_pool_to_another_database_is_identified_and_is_neither_counted_nor_unidentified()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource other = Source("reports-db", "Host=127.0.0.1;Port=1;Database=reports;Username=app;Timeout=1");

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), PoolOf(other)], configure: o => o.AddDataSource("reports", _ => other));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 0));
    }

    [Fact]
    public async Task A_hosts_database_source_is_never_asked_for_a_data_source_by_the_identification()
    {
        // IPostgresDatabaseSource promises the studio asks only for a database somebody opens or a sweep reaches: a host that builds
        // lazily would have every tenant's data source built by the first sweep.
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource tenant = Source("tenant-a-pool", Own + ";Application Name=a");
        HostDatabases tenants = new(("a", tenant));

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), "tenant-a-pool"], configure: o => o.AddDatabaseSource("tenants", _ => tenants));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1), "the tenant's named pool is not judged");
        tenants.Opened.Should().BeEmpty("GetDataSourceAsync is never called by the walk");
        tenants.Listed.Should().Be(0, "nor is the list read, nor the host's factory called");
    }

    [Fact]
    public async Task Nothing_is_asked_of_the_studios_sources_when_every_pool_name_is_a_connection_string()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        // Not an Application Name: Npgsql 11 reports an unnamed data source's pool under its application name when it has one, which
        // is not a connection string - the case this test is not about.
        await using NpgsqlDataSource sibling = Source(null, Own + ";Command Timeout=7");
        CountingProvider provider = new();

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), PoolOf(sibling)], services: s => s.AddScoped<IStudioSourceProvider>(_ => provider));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 0));
        provider.Walks.Should().Be(0, "the identification is asked for only when a pool name did not parse");
    }

    [Fact]
    public async Task A_source_that_fails_leaves_what_was_identified_standing_and_the_rest_unidentified()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource listed = Source("listed-pool", Own + ";Application Name=listed");

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), PoolOf(listed), "ghost"],
            configure: o => o
                .AddDataSource("listed", _ => listed)
                .AddDataSource("broken", _ => throw new InvalidOperationException("S3NT1NEL factory failure")));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 1));
    }

    [Fact]
    public async Task A_hosts_own_cancellation_inside_the_walk_is_contained_and_the_connection_facts_still_read()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        CountingProvider provider = new() { Throws = new TaskCanceledException("the host's own cancellation") };

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), "ghost"], services: s => s.AddScoped<IStudioSourceProvider>(_ => provider));

        provider.Walks.Should().Be(1);
        read.Facts.Settings.Readable.Should().BeTrue();
        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1), "not judged, and not 'in time': the bound did not run out");
    }

    [Fact]
    public async Task A_walk_that_outlasts_QueryTimeout_stops_and_says_the_pools_it_did_not_reach_were_not_identified_in_time()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        CountingProvider provider = new() { Hangs = true };

        Read read = await ReadAsync(
            unnamed,
            [PoolOf(unnamed), "ghost-a", "ghost-b"],
            configure: o => o.QueryTimeout = TimeSpan.FromSeconds(1),
            services: s => s.AddScoped<IStudioSourceProvider>(_ => provider));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 2, CutOff: 2));
        Verdict(read.Facts).Note.Should().Contain("2 of them not judged because the studio could not identify them in time");
    }

    [Fact]
    public async Task A_walk_stops_after_the_attempt_cap_and_says_so()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource other = Source("someone-elses", "Host=127.0.0.1;Port=1;Database=reports;Username=app;Timeout=1");
        CountingProvider provider = new() { Yields = other, YieldCount = NamedPoolIdentities.MaxExamined * 2 };

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), "ghost"], services: s => s.AddScoped<IStudioSourceProvider>(_ => provider));

        provider.Yielded.Should().Be(NamedPoolIdentities.MaxExamined + 1, "the cap is reached when a source beyond it shows up");
        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, CutOff: 1));
    }

    [Fact]
    public async Task A_walk_whose_last_source_is_the_one_at_the_cap_is_not_cut_off()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource other = Source("someone-elses", "Host=127.0.0.1;Port=1;Database=reports;Username=app;Timeout=1");
        CountingProvider provider = new() { Yields = other, YieldCount = NamedPoolIdentities.MaxExamined };

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), "ghost"], services: s => s.AddScoped<IStudioSourceProvider>(_ => provider));

        provider.Yielded.Should().Be(NamedPoolIdentities.MaxExamined);
        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1), "every source was looked at: the ghost is simply not anybody's, and not 'in time'");
    }

    [Fact]
    public async Task Several_reporters_under_one_name_the_swept_source_among_them_are_not_judged()
    {
        // A factory that names every tenant's data source alike: three pools, one name, one tally in the meter.
        await using NpgsqlDataSource swept = Source("tenant-pool", Own);
        await using NpgsqlDataSource second = Source("tenant-pool", Own + ";Application Name=second");
        await using NpgsqlDataSource third = Source("tenant-pool", Own + ";Application Name=third");

        Read read = await ReadAsync(
            swept,
            ["tenant-pool", "tenant-pool", "tenant-pool"],
            configure: o => o.AddDataSource("second", _ => second).AddDataSource("third", _ => third));

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(0, null, 3, SharedOwnName: 2));

        HealthVerdict verdict = Verdict(read.Facts);
        verdict.Findings.Should().BeEmpty("three pools under one name are no finding: they cannot be told apart");
        verdict.Note.Should().Contain("Not judged for 3 named pool(s)").And.EndWith("this data source's pool shares its name with 2 other pools of this process, which cannot be told apart.");
    }

    [Fact]
    public async Task A_named_multi_host_data_source_whose_every_per_host_pool_reports_its_name_is_not_a_finding()
    {
        await using NpgsqlMultiHostDataSource twoHosts = new NpgsqlDataSourceBuilder("Host=127.0.0.1,127.0.0.2;Port=1;Database=orders;Username=app;Timeout=1") { Name = "two-hosts" }.BuildMultiHost();

        NamedPoolIdentities.NameOf(twoHosts).Should().Be("two-hosts");

        Read read = await ReadAsync(twoHosts, ["two-hosts", "two-hosts"]);

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(0, null, 2, SharedOwnName: 1, OwnHosts: 2), "the per-host pools are one name with two reporters, and both are the sweep's own");
        Verdict(read.Facts).Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task The_connection_page_reader_over_the_root_provider_reads_with_scopes_validated()
    {
        // ConnectionFactsSource is a singleton over the root provider, and the source provider is scoped: with ValidateScopes (the
        // Development default) resolving it from the root throws. The walk takes a scope of its own.
        await using NpgsqlDataSource unnamed = Source(null, Own);
        await using NpgsqlDataSource listed = Source("listed-pool", Own + ";Application Name=listed");

        string meterName = "DataStudio.Postgres.Tests.Named." + Guid.NewGuid().ToString("N");
        using Meter meter = new(meterName);
        NpgsqlPoolInstruments names = NpgsqlPoolInstruments.UpToNpgsql9;
        string[] reported = [PoolOf(unnamed), "listed-pool"];
        meter.CreateObservableUpDownCounter(names.Usage, () => reported.SelectMany(pool => new[]
        {
            new Measurement<int>(0, new KeyValuePair<string, object?>(names.PoolNameTag, pool), new KeyValuePair<string, object?>(names.StateTag, "idle")),
            new Measurement<int>(0, new KeyValuePair<string, object?>(names.PoolNameTag, pool), new KeyValuePair<string, object?>(names.StateTag, "used")),
        }));
        meter.CreateObservableUpDownCounter(names.Max, () => reported.Select(pool => new Measurement<int>(100, new KeyValuePair<string, object?>(names.PoolNameTag, pool))));

        ServiceCollection collection = new();
        collection.AddLogging();
        collection.AddSingleton(new SessionPoolObserver(meterName));
        collection.AddSingleton(unnamed);
        collection.AddDataStudio().AddPostgres(o => o.AddDataSource("listed", _ => listed));

        await using ServiceProvider root = collection.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });

        Action rootResolution = () => root.GetRequiredService<IStudioSourceProvider>();
        rootResolution.Should().Throw<InvalidOperationException>("the premise: the source provider is scoped");

        DataSourceOnly database = new(unnamed);
        ResolvedSource resolved = new(new StudioScope("default", "default", null), new StudioSourceRegistration("default", "Default", StudioSourceKind.DataSource), database);

        ConnectionFacts facts = await root.GetRequiredService<DataStudio.Postgres.Services.Connection.IConnectionFactsSource>().GetAsync(resolved, Token);

        facts.Settings.Readable.Should().BeTrue();
        facts.Siblings.Should().Be(
            new ConnectionPoolSiblings(2, 200, 0),
            "the named pool is identified through the provider of the walk's own scope: resolved from the root it would throw, be contained, and leave the pool not judged");
    }

    [Fact]
    public async Task A_pool_name_that_is_a_connection_string_naming_no_host_is_not_judged()
    {
        await using NpgsqlDataSource unnamed = Source(null, Own);

        Read read = await ReadAsync(unnamed, [PoolOf(unnamed), "Database=orders;Username=app"]);

        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(1, 100, 1, NoHost: 1));
        Verdict(read.Facts).Note.Should().StartWith("Not judged for 1 pool(s) whose name is a connection string naming no host").And.NotContain("named pool");
    }

    [Fact]
    public async Task The_restored_Npgsql_has_a_data_source_name_the_studio_can_read_and_a_builder_name_reaches_it()
    {
        // Name is internal in Npgsql 9.0.4 and 10.0.3: if a release renames it, every named pool would silently go unidentified.
        NamedPoolIdentities.CanReadNames.Should().BeTrue();

        await using NpgsqlDataSource named = Source("a-readable-name", Own);
        await using NpgsqlDataSource unnamed = Source(null, Own);

        NamedPoolIdentities.NameOf(named).Should().Be("a-readable-name");
        NamedPoolIdentities.NameOf(unnamed).Should().StartWith("Host=127.0.0.1", "an unnamed data source reports its connection string");
        ConnectionPoolSiblings.IdentityOf(NamedPoolIdentities.NameOf(unnamed)).Should().Be(ConnectionPoolSiblings.IdentityOf(Own));
    }

    // ----------------------------------------------------------------------------------------------
    // D33: nothing the map holds leaves the reader
    // ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_pool_name_connection_string_host_or_password_of_a_named_source_reaches_the_facts_the_finding_the_export_or_the_logs(bool throughIdentitySource)
    {
        const string Name = "S3NT1NEL-pool-name";
        const string Host = "s3nt1nel-host.invalid";
        const string Password = "S3NT1NEL-password";
        const string Ghost = "S3NT1NEL-unresolved-name";

        string sentinelString = $"Host={Host};Port=5999;Database=sentinel_db;Username=sentinel_user;Password={Password};Persist Security Info=true;Timeout=1";

        await using NpgsqlDataSource target = Source("S3NT1NEL-target-name", sentinelString);
        await using NpgsqlDataSource sibling = Source(Name, sentinelString + ";Application Name=S3NT1NEL-app");

        // The sibling is the studio's own source, or is known to the studio only through an identity source (issue #209), and a second
        // identity source fails with the sentinel in its message: none of it may be said.
        Read read = await ReadAsync(
            target,
            [PoolOf(target), PoolOf(sibling), Ghost],
            configure: o =>
            {
                o.AddDataSource("broken", _ => throw new InvalidOperationException("the host's factory failed"));

                if (!throughIdentitySource)
                {
                    o.AddDataSource("sibling", _ => sibling);
                }
            },
            services: throughIdentitySource
                ? s => s
                    .AddSingleton<IPostgresPoolIdentitySource>(new IdentitySource { Throws = new InvalidOperationException("S3NT1NEL identity failure " + Host) })
                    .AddSingleton<IPostgresPoolIdentitySource>(new IdentitySource(sibling))
                : null);

        // The broken source is the studio's own warning (9210), so the captured logs are not empty.
        read.Facts.Siblings.Should().Be(new ConnectionPoolSiblings(2, 200, 1), "the sentinel sources are identified and counted, the ghost is not");

        HealthFinding finding = Verdict(read.Facts).Findings.Should().ContainSingle().Subject;
        HealthVerdict quiet = Verdict(read.Facts with { Siblings = new ConnectionPoolSiblings(1, 100, 1) });

        HealthCheckResult result = new(
            new HealthCheckInfo("C18", HealthArea.Connections.AsInfo(), HealthCostTier.Catalog, HealthGate.Database, "A check", null, typeof(object)),
            HealthCheckOutcome.Checked,
            [finding],
            quiet.Note,
            null,
            [],
            TimeSpan.Zero);
        HealthSweep sweep = new("default", "db", HealthSweepKind.Regular, ConnectionCheckFacts.At, TimeSpan.Zero, [result]);
        HealthExportSummary summary = HealthExportSummary.From(ConnectionCheckFacts.At, [sweep]);

        // The snapshot the diagnostics API builds from the same results, through the host gate.
        (IReadOnlyList<PostgresFinding> snapshotFindings, IReadOnlyList<PostgresCheck> snapshotChecks, int _) = DiagnosticsSnapshotBuilder.Findings(
            [result],
            new HostGate(includeActivity: true, StatementScreen.Unchecked(hidesDocumentTypes: false)),
            NoStudioRuntime.Instance,
            "default",
            new StudioScope("default", "default", null));

        snapshotFindings.Should().ContainSingle("the finding is in the snapshot, so the dump is not vacuous");

        JsonSerializerOptions json = new() { IncludeFields = true, MaxDepth = 64 };

        // The whole of the facts - every field, not only the counts - without the exception a refused connection kept for the checks to
        // throw again: that is the driver's, it names the host it could not reach, and no page, finding or log shows it. The facts
        // show the swept data source's own host, database and login (the Connection page's job), so what they may not hold is the
        // pool names, the sibling's Application Name and every password.
        ConnectionFacts wholeFacts = read.Facts with { ObservedFailure = null };
        string factsDump = JsonSerializer.Serialize(wholeFacts, json) + "\n" + wholeFacts.ObservedNotRead;

        foreach (string sentinel in (string[]) [Name, Ghost, "S3NT1NEL-target-name", "S3NT1NEL-app", Password])
        {
            factsDump.Should().NotContain(sentinel);
        }

        string everything = string.Join(
            '\n',
            JsonSerializer.Serialize(read.Facts.Siblings, json),
            JsonSerializer.Serialize(finding, json),
            ConnectionCheckFacts.Everything(finding),
            quiet.Note,
            summary.Describe(TimeSpan.FromSeconds(60), DataStudio.Postgres.Services.Postgres.PostgresText.Instance),
            JsonSerializer.Serialize(summary.ToData(), json),
            JsonSerializer.Serialize(summary, json),
            JsonSerializer.Serialize(snapshotFindings, json),
            JsonSerializer.Serialize(snapshotChecks, json),
            read.Logs);

        factsDump.Should().Contain("Settings", "the facts dump is not vacuous");
        everything.Should().Contain("Pools to this database as this login", "the dump is not vacuous");
        read.Logs.Should().NotBeEmpty("the studio logged at Trace while it read, so the capture is not vacuous");

        foreach (string sentinel in (string[]) [Name, Ghost, Host, Password, "S3NT1NEL", "sentinel_db", "sentinel_user", "Host="])
        {
            everything.Should().NotContain(sentinel);
        }
    }

    // ----------------------------------------------------------------------------------------------
    // Fakes
    // ----------------------------------------------------------------------------------------------

    private sealed class DataSourceOnly(NpgsqlDataSource dataSource) : IStudioDatabase
    {
        public string Identity => "default";

        public string Name => "orders";

        public string Server => "127.0.0.1:1";

        public System.Data.Common.DbDataSource? DataSource => dataSource;

        public System.Data.Common.DbConnection CreateConnection(StudioConnectionUsage usage) => dataSource.CreateConnection();
    }

    /// <summary>A source provider that holds one stated data source, repeatedly, or throws, or never answers - and counts its walks.</summary>
    private sealed class CountingProvider : IStudioSourceProvider
    {
        private int walks;
        private int yielded;

        public Exception? Throws { get; init; }

        public bool Hangs { get; init; }

        public NpgsqlDataSource? Yields { get; init; }

        public int YieldCount { get; init; }

        public int Walks => Volatile.Read(ref walks);

        public int Yielded => Volatile.Read(ref yielded);

        public long Generation => 0;

        public IReadOnlyList<StudioSourceRegistration> Registrations() => [];

        public StudioSourceRegistration? Find(string? key) => null;

        public StoreAvailability TryResolve(StudioSourceRegistration registration, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IStudioSource? source)
        {
            source = null;
            return StoreAvailability.Unavailable("not used", DateTimeOffset.UnixEpoch);
        }

        public void Invalidate()
        {
        }

        public IAsyncEnumerable<StudioListedDatabase> ListUnattendedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<StudioUnattendedResolution> ResolveUnattendedAsync(string sourceKey, string databaseId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<System.Data.Common.DbDataSource> HeldDataSourcesAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref walks);

            if (Throws is not null)
            {
                throw Throws;
            }

            if (Hangs)
            {
                await new TaskCompletionSource().Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            for (int i = 0; Yields is not null && i < YieldCount; i++)
            {
                Interlocked.Increment(ref yielded);
                yield return Yields;
                await Task.Yield();
            }
        }
    }

    /// <summary>An identity source over stated data sources, recording how often it was asked.</summary>
    private sealed class IdentitySource(params NpgsqlDataSource?[] dataSources) : IPostgresPoolIdentitySource
    {
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        public Exception? Throws { get; init; }

        /// <summary>Blocks the call until it is set, as a source that is slow or never returns does.</summary>
        public ManualResetEventSlim? Gate { get; init; }

        public bool ReturnsNull { get; init; }

        public IEnumerable<NpgsqlDataSource> GetDataSources()
        {
            Interlocked.Increment(ref calls);

            Gate?.Wait();

            if (Throws is not null)
            {
                throw Throws;
            }

            return ReturnsNull ? null! : (IEnumerable<NpgsqlDataSource>)(object)dataSources;
        }
    }

    /// <summary>An identity source over a lazy sequence.</summary>
    private sealed class LazySource(Func<IEnumerable<NpgsqlDataSource>> sequence) : IPostgresPoolIdentitySource
    {
        public IEnumerable<NpgsqlDataSource> GetDataSources() => sequence();
    }

    /// <summary>A host's database source over stated data sources, recording which it was asked to hand over.</summary>
    private sealed class HostDatabases(params (string Name, NpgsqlDataSource DataSource)[] databases) : IPostgresDatabaseSource
    {
        private readonly ConcurrentQueue<string> opened = new();
        private int listed;

        public IReadOnlyCollection<string> Opened => opened;

        public int Listed => Volatile.Read(ref listed);

        public async IAsyncEnumerable<string> ListAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref listed);

            foreach ((string name, _) in databases)
            {
                await Task.Yield();
                yield return name;
            }
        }

        public ValueTask<NpgsqlDataSource?> GetDataSourceAsync(string name, CancellationToken cancellationToken)
        {
            opened.Enqueue(name);
            return ValueTask.FromResult<NpgsqlDataSource?>(databases.FirstOrDefault(x => x.Name == name).DataSource);
        }
    }

    private sealed class CapturingProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> lines = new();

        public string Text() => string.Join('\n', lines);

        public ILogger CreateLogger(string categoryName) => new Capture(lines, categoryName);

        public void Dispose()
        {
        }

        private sealed class Capture(ConcurrentQueue<string> lines, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue(category + ": " + formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
        }
    }

    [Fact]
    public void The_pool_check_says_it_reads_the_pool_and_not_configuration() =>
        typeof(PoolSaturationCheck).GetCustomAttributes(typeof(HealthCheckAttribute), inherit: false).Should().ContainSingle()
            .Which.Should().BeOfType<HealthCheckAttribute>().Which.Reads.Should().Be("pool", "it reads what the pool says, at the tier's cost");
}
