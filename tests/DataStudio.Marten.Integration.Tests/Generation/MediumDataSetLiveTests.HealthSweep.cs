using System.Globalization;
using System.Security.Claims;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Marten.Integration.Tests.Health;
using DataStudio.Marten.Services;
using DataStudio.Postgres.Services.Health;
using DataStudio.Sample.Marten.Domain;
using Marten;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataStudio.Marten.Integration.Tests.Generation;

/// <summary>
/// The 0.4 plan's whole-sweep cost budget: one regular health sweep of every area over the hundred-thousand-row set,
/// through the studio's own sweeper, stays inside a stated statement count and database time, holds no lock beyond a
/// catalog read and the plain read of Marten's own bookkeeping tables its daemon and HiLo checks make, and runs no DDL.
/// </summary>
/// <remarks>
/// <para>
/// <b>In this class, on this class's fixture.</b> A partial of <see cref="MediumDataSetLiveTests" /> rather than a class
/// of its own, so the sweep runs over the very data set the responsiveness budgets measure, generated once: a second
/// <c>IClassFixture&lt;MediumDataSetFixture&gt;</c> would generate the hundred thousand documents and events a second
/// time in every run of the suite.
/// </para>
/// <para>
/// <b>Two sweeps, because the lock probe costs time.</b> <see cref="HealthSweepProbe" /> reads <c>pg_locks</c> from a
/// second connection inside every statement's transaction, which is what makes "no lock beyond a catalog read" an
/// observation rather than a hope - and which also lengthens every transaction it watches. So the time and the count are
/// read from a sweep through the fixture's own container, which has no observer, and the locks from a sweep through a
/// second container over the same schemas with the probe registered. Both are the first sweep of a fresh history, so
/// they run the same statements, and the test says so: the probe's count must equal the first sweep's.
/// </para>
/// <para>
/// <b>Database time is the sweep's own.</b> It is the sum of the gather times of the checks that ran SQL - each little
/// more than that check's read-only transactions, begin to rollback, round trips included - client side, so an upper bound
/// on what the server spent, as <c>StudioDatabaseTime</c>'s "Studio cost" line is (which since 0.5 times the sweep's whole
/// connection, open to close, W5-Q1). The meter itself is not read here: it is process-wide
/// and keyed by host, port and database, and every parallel test class in this assembly reads the same database through
/// the same key, so its total over a sweep is the sweep's plus whatever the rest of the suite did meanwhile.
/// </para>
/// <para>
/// <b>Statements</b> are the health statements a sweep runs - what each finding's "Show SQL" lists - counted once each
/// however many checks share one (<see cref="HealthSweepMemo" />). The session set-up each read-only transaction carries
/// (<c>BEGIN READ ONLY</c>, its timeouts, the pinned <c>search_path</c>, the rollback) is per statement and not counted
/// separately.
/// </para>
/// </remarks>
public partial class MediumDataSetLiveTests
{
    /// <summary>
    /// The health statements one regular sweep of this set runs, measured again on 2026-10-27 with 0.6's first wave merged
    /// (INT-W1, M4+M7 included): 51 from 55 of the 69 checks, at the Marten floor (9.39.0) and at the latest tested (9.54.2)
    /// alike - so one budget serves both. The test's output lists every check's count and every distinct statement with the checks that
    /// share it. See <see cref="SweepStatementBudget" /> for the margin.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 0.4 measured 27 from 32 of 42 checks (2026-10-19), and wave 5's base (<c>main</c> at 1c3e21ef) still ran exactly those
    /// 27, all of which a sweep still runs. Wave 5 added 22, each a catalog or statistics read run once per sweep, of a fixed
    /// shape or under a <c>LIMIT</c> - none per table, per row, per shard or per tenant, and none of a data table:
    /// </para>
    /// <list type="bullet">
    /// <item>W5-G1M, 1: the admitted-tables list every table check now shares, the Marten module's judging the whole database
    /// (<c>HealthTableQueries.UndeclaredTablesSql</c>: estimates, capped).</item>
    /// <item>W5-CAP, 3: the statistics window C08, C11 and T08 share - its signals, and, apart since CAP-fix2, the control
    /// functions' privilege probe and the call it allows (<c>StatisticsWindowQueries</c>).</item>
    /// <item>W5-R2, 7: R02's archiver, the replication settings R02 and R04 share, R03's recovery state and its standbys,
    /// R04's checkpoints and WAL counters (<c>ReplicationQueries</c>), and the grant read R02 and R03 share - W5-VERS's
    /// statement (<c>ServerReachQueries.Grants</c>), which nothing else in a regular sweep of this set asks for.</item>
    /// <item>W5-S2, 4: the login's posture (S04, S05, S08, S10), its settings (S05, S09, S10), the schemas PUBLIC may create
    /// in (S06) and the extensions (S07) (<c>ServerPostureQueries</c>).</item>
    /// <item>W5-V1, 2: the autovacuum workers T16 reads and T07 shares, and T16's running maintenance
    /// (<c>MaintenanceQueries</c>).</item>
    /// <item>W5-B1, 5: T15's foreign keys, the usage guard's counters-age read T01, T05 and T06 share, T26's integer keys,
    /// the partition read T19 and T20 share (<c>IndexLintQueries</c>, <c>PartitionQueries</c>), and T17's document-named
    /// tables (<c>OrphanedDocumentTableQueries</c>).</item>
    /// </list>
    /// <para>
    /// W5-Q1 adds only to statement sweeps, and W5-AUR's Aurora reads run only on Aurora, so neither moves this count.
    /// </para>
    /// <para>
    /// 0.6's X3 adds none: its one read of the lock table (<c>HealthConnectionQueries.LockTable</c>), which C04, C06, C12 and
    /// the table checks share, takes the place of C06's own and of the lock half of C04's, whose sessions read stays its own;
    /// C12 shares it. X4 adds 1: T18's tenant-skew read (<c>ColumnSkewQueries</c>), one statement over every conjoined table
    /// the store declares - the sample's conjoined type among them - summed in the statement, never per table or per tenant.
    /// M4's D10 adds 1: the progression rows nothing the store registers advances
    /// (<c>HealthDaemonQueries.OrphanCandidates</c>), one statement over <c>mt_event_progression</c>, beside the catalog read
    /// the daemon checks share. M2's D05 keeps its positions in process, and the other wave-1 packets read nothing in a
    /// sweep.
    /// </para>
    /// <para>
    /// T24, C11 and D09 add none of their own - each shares reads counted above - and K05-K08 read configuration in process.
    /// The reads wave 5 makes only on a condition this set does not meet are not counted: R02's WAL directory (archiving on,
    /// and <c>pg_monitor</c>), S07's update paths (an extension behind its default).
    /// </para>
    /// <para>
    /// 1.1-NP2's C16, C17, C18, S11, S12 and S13 add 1 between them: the connection read
    /// (<c>ConnectionObservedQueries.Observed</c>: the settings a new session starts with and this connection's TLS row), which they
    /// share through <c>ConnectionFacts</c>; S05, which reads its TLS row from the posture read, now asks that same
    /// <c>ConnectionFacts</c> for its pooler signs (in process) and so adds none. C17's session statistics
    /// (<c>ConnectionObservedQueries.Sessions</c>) are read only with pooling off, which this set's store does not have, and the
    /// pools and the settings themselves are read in process. The count stood at 53 before it, and the two reads that took it from
    /// 0.6's 51 to 53 had used up the slack: K09's read of the document names that fold differently under a Turkish or Azerbaijani
    /// culture (0.10, <c>DotlessNameQueries</c>) and the one read of the connections' holders that C13 and C14 share (0.8,
    /// <c>ServerConnectionHolders</c>). E09's compaction probe (1.1) is not among the distinct statements this set's sweep lists. It
    /// is measured at 54 now, and the constant is that count, so the two of slack are the conditional reads again.
    /// </para>
    /// </remarks>
    private const int MeasuredSweepStatements = 54;

    /// <summary>
    /// The statement budget: the measured count plus two. A check that adds a statement on a path this data set takes is
    /// a reviewed change to this number, and two is room for one conditional read - such as D02's lock-holder query, read
    /// only when a shard lags - appearing or not between runs, not for a check that reads per table.
    /// </summary>
    private const int SweepStatementBudget = MeasuredSweepStatements + 2;

    /// <summary>
    /// The database-time ceiling for one regular sweep of this set: 5 s, against 400-450 ms measured at the floor and
    /// 456 ms at 9.50.2 on 2026-10-19 (500-570 ms wall clock) - and, with wave 5's 17 more statements, 600-780 ms at the
    /// floor and 590-880 ms at 9.54.1 on 2026-10-26 (730-1,110 ms wall clock; 316 ms on CI's runner).
    /// </summary>
    /// <remarks>
    /// A ceiling, not a budget a regression must miss by a margin: ten times a measured sweep, because the assembly runs
    /// four collections beside this one against the same Postgres and a line a busy runner can cross measures the runner.
    /// What it catches is a sweep that runs into <c>statement_timeout</c> or multiplies its statements - per table, per
    /// shard, per tenant. It does <em>not</em> catch one warm sequential scan: a hundred thousand rows of
    /// <c>mt_events</c> scan in well under a second here, inside the ceiling. That a regular sweep reads no document
    /// table at all, and only Marten's bookkeeping beyond the catalog, is asserted by the lock probe instead.
    /// </remarks>
    private static readonly TimeSpan SweepDatabaseTimeBudget = TimeSpan.FromSeconds(5);

    [PostgresFact]
    public async Task One_regular_sweep_of_every_area_stays_inside_its_statement_and_time_budget_and_locks_and_creates_nothing()
    {
        string schema = fixture.Marten.Schema;
        string[] schemas = [schema, schema + "_events"];

        IReadOnlySet<string> before = await HealthSweepProbe.SnapshotAsync(fixture.Postgres, schemas);
        before.Should().Contain("schema:" + schema, "the generated set lives here");

        // The time and the count: the fixture's own container, which has no statement observer.
        HealthSweep timed = await RegularSweepAsync(fixture.Marten.Services, fixture.Marten.Scope);

        timed.Results.Select(static x => x.Check.Area).Distinct().Should().BeEquivalentTo(
            Enum.GetValues<HealthArea>(), "a regular sweep runs a check of every area");

        // Every catalog check runs to the end over this set, so its statements are all counted. A configuration check runs
        // none, and one may say it cannot judge this process - C01 cannot tell Marten's pool apart from the other test
        // classes' pools on the same connection string, which is a fact about a test assembly, not about the sweep.
        timed.Results
            .Where(static x => x.Outcome == HealthCheckOutcome.Failed
                || (x.Check.Tier == HealthCostTier.Catalog && x.Outcome is not (HealthCheckOutcome.Checked or HealthCheckOutcome.NotApplicable)))
            .Select(static x => x.Check.Code + ": " + x.Outcome + " - " + (x.Problem?.Reason ?? x.Note))
            .Should().BeEmpty("every check that reads the database runs to the end over this set");
        timed.Results.Where(static x => x.Check.Tier == HealthCostTier.InProcess).Should().OnlyContain(
            static x => x.Statements.Count == 0, "a configuration check reads no SQL");

        int statements = timed.Results
            .SelectMany(static x => x.Statements)
            .Cast<object>()
            .Distinct(ReferenceEqualityComparer.Instance)
            .Count();

        TimeSpan databaseTime = timed.Results
            .Where(static x => x.Statements.Count > 0)
            .Aggregate(TimeSpan.Zero, static (sum, x) => sum + x.Duration);

        Write(string.Format(
            CultureInfo.InvariantCulture,
            "Marten {0}: one regular sweep of {1} checks ran {2} health statements (budget {3}) in {4:N0} ms of database time "
            + "(budget {5:N0} ms), {6:N0} ms wall clock.",
            typeof(IDocumentStore).Assembly.GetName().Version,
            timed.Results.Count,
            statements,
            SweepStatementBudget,
            databaseTime.TotalMilliseconds,
            SweepDatabaseTimeBudget.TotalMilliseconds,
            timed.Duration.TotalMilliseconds));

        foreach (HealthCheckResult result in timed.Results.Where(static x => x.Statements.Count > 0).OrderByDescending(static x => x.Duration))
        {
            Write(string.Format(CultureInfo.InvariantCulture, "  {0,-4} {1,6:N0} ms  {2} statement(s)", result.Check.Code, result.Duration.TotalMilliseconds, result.Statements.Count));
        }

        // Each distinct statement once, with every check it was attributed to - what a change to the budget is reviewed
        // against: which check a new statement is, and that its text is one read rather than one per table.
        Write("The distinct statements, by the checks that share each:");

        foreach ((string codes, string sql) in DistinctStatements(timed))
        {
            Write("  " + codes + ": " + sql);
        }

        statements.Should().BePositive("so the budget is not met by a sweep that read nothing");
        statements.Should().BeLessThanOrEqualTo(SweepStatementBudget,
            "one regular sweep of every area runs a bounded set of catalog statements, whatever the data set's size");
        databaseTime.Should().BeLessThanOrEqualTo(SweepDatabaseTimeBudget,
            "a regular sweep neither runs into statement_timeout nor multiplies its statements over this set");

        // The locks: a second container over the same schemas, with the probe watching every statement's session.
        HealthSweepProbe probe = new(fixture.Postgres);
        HealthSweep probed;

        await using (ServiceProvider probing = ProbedStudio(probe, schema))
        {
            try
            {
                probed = await RegularSweepAsync(probing, new StudioScope(MartenStoreRegistry.DefaultStoreKey, string.Empty, null));
            }
            finally
            {
                await probing.GetRequiredService<IDocumentStore>().DisposeAsync();
            }
        }

        probed.Results.Should().HaveCount(timed.Results.Count);
        probe.StatementsObserved.Should().Be(statements, "the probed sweep is the first of its history too, so it runs the same statements");
        probe.Locks.Should().Contain(static x => x.IsCatalogRead, "the probe sees the catalog AccessShareLocks the reads take");

        // Beyond the catalog and the statistics views, what a regular sweep reads is Marten's own bookkeeping, with the
        // plain AccessShareLock a read takes on the table, its sequence and its indexes: the daemon checks' progression,
        // high-water and skip rows, the boundary of mt_events above the mark and the dead letters, and T11's mt_hilo -
        // each relation allowed only to the statements of the checks that read it (SweepLockAllowList), so a table check
        // that started reading mt_events, or a daemon check that read mt_hilo, fails here. Never a document table, where
        // the hundred thousand documents are; never another mode; never an advisory lock.
        string events = schema + "_events";
        SweepLockAllowList allowed = SweepLockAllowList.From(probed, schema, events);

        ILookup<string, string> codesBySql = probed.Results
            .SelectMany(static x => x.Statements.Select(statement => (statement.Sql, x.Check.Code)))
            .ToLookup(static x => x.Sql, static x => x.Code, StringComparer.Ordinal);

        Write("Locked beyond the catalog, by the checks whose statement held it: " + string.Join(", ", probe.BeyondCatalogReads
            .Where(static x => !x.IsOwnTransaction)
            .Select(x => x.Mode + " " + x.Schema + "." + x.Relation + " <- " + string.Join("/", codesBySql[x.Statement].Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)));

        probe.BeyondCatalogReads.Where(x => !allowed.Allows(x)).Should().BeEmpty(
            "a regular sweep holds nothing but AccessShareLocks on catalog and statistics relations, its own virtual "
            + "transaction id, and Marten's own bookkeeping tables - each read only by the checks that are about it - on a "
            + "hundred thousand rows as on none");
        probe.Locks.Should().NotContain(x => x.Schema == schema && x.Relation != null && x.Relation.Contains("mt_doc_", StringComparison.Ordinal),
            "no check reads the generated documents' tables");

        IReadOnlySet<string> after = await HealthSweepProbe.SnapshotAsync(fixture.Postgres, schemas);
        after.Should().BeEquivalentTo(before, "two sweeps over the set created, dropped and altered nothing");
    }

    /// <summary>
    /// Each distinct statement of <paramref name="sweep" /> (by reference, as the budget counts them), with the codes of every
    /// check it was attributed to and the head of its text on one line, ordered by code.
    /// </summary>
    private static List<(string Codes, string Sql)> DistinctStatements(HealthSweep sweep)
    {
        Dictionary<HealthStatement, SortedSet<string>> codes = new(ReferenceEqualityComparer.Instance);

        foreach (HealthCheckResult result in sweep.Results)
        {
            foreach (HealthStatement statement in result.Statements)
            {
                if (!codes.TryGetValue(statement, out SortedSet<string>? set))
                {
                    codes[statement] = set = new SortedSet<string>(StringComparer.Ordinal);
                }

                set.Add(result.Check.Code);
            }
        }

        return [.. codes
            .Select(static x => (Codes: string.Join("/", x.Value), Sql: Head(x.Key.Sql)))
            .OrderBy(static x => x.Codes, StringComparer.Ordinal)
            .ThenBy(static x => x.Sql, StringComparer.Ordinal)];

        static string Head(string sql)
        {
            string flat = string.Join(' ', sql.Split((char[]) [' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
            return flat.Length <= 140 ? flat : flat[..140] + "…";
        }
    }

    /// <summary>One regular sweep through the container's own sweeper, the scope resolved as a circuit resolves it.</summary>
    private static async Task<HealthSweep> RegularSweepAsync(IServiceProvider services, StudioScope scope)
    {
        await using AsyncServiceScope circuit = services.CreateAsyncScope();

        ResolvedScope resolved = await circuit.ServiceProvider.GetRequiredService<StudioScopeResolver>()
            .ResolveAsync(scope, null, Token);

        return await services.GetRequiredService<HealthSweeper>().SweepAsync(resolved, HealthSweepKind.Regular, Token);
    }

    /// <summary>
    /// A studio container over the generated set's schemas, as <see cref="MartenFixture" /> builds one but with
    /// <paramref name="probe" /> as its statement observer - and without touching the schemas, which hold the set.
    /// </summary>
    private ServiceProvider ProbedStudio(HealthSweepProbe probe, string schema)
    {
        ServiceCollection services = new();

        services.AddLogging(static builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddAuthorization();
        services.AddSingleton<AuthenticationStateProvider, NobodyInParticular>();

        string connectionString = fixture.Postgres.ConnectionString;

        services.AddMarten(options =>
        {
            SampleStore.Configure(options, connectionString);
            options.DatabaseSchemaName = schema;
            options.Events.DatabaseSchemaName = schema + "_events";
        });

        services.AddDataStudio().AddMarten(static options => options.ReadOnly = false);
        services.AddSingleton<IHealthStatementObserver>(probe);

        return services.BuildServiceProvider();
    }

    /// <summary>No policy is configured, so the visitor is never asked about; the container needs one to build.</summary>
    private sealed class NobodyInParticular : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
    }
}

/// <summary>
/// The locks a regular sweep may hold, per relation and per statement: a catalog read and its own transaction's lock
/// from any statement, and a plain read of one of Marten's bookkeeping tables only from a statement of a check that is
/// about that table.
/// </summary>
/// <remarks>
/// <para>
/// <b>Per statement, as the daemon and table checks' own no-lock tests judge it</b> (<c>DaemonHealthLiveTests</c>,
/// <c>TableHealthSweepLiveTests</c>): an allow-list by relation alone would let a table check start reading
/// <c>mt_events</c>, or any check read <c>mt_hilo</c>, and stay green, because some other check reads the same table. The
/// statements behind each reader are the sweep's own (<see cref="HealthCheckResult.Statements" />), matched by text to
/// the statement the probe saw the lock under (<see cref="HeldLock.Statement" />).
/// </para>
/// <para>
/// <b>The readers</b>, measured over the hundred-thousand-row set on 2026-10-19: the progression table D01, D02, D03, D05
/// and D08, and from 0.6 D10, whose subject it is (M4's orphaned rows, <c>HealthDaemonQueries.OrphanCandidates</c>, with the
/// table's primary key); the boundary of <c>mt_events</c> above the mark and its sequence the high-water read D01, D02, D03 and D09 share
/// (with D09's <c>max(seq_id)</c>, W5-G1M);
/// the high-water skips and, from 3.0, the late events D07; from 3.0, the parked identities D11; the dead letters D06 - each with the table's indexes, which the planner opens with it - and
/// <c>mt_hilo</c> T11. The event checks of a regular sweep (E05, E07) read only the catalog and the statistics views, so a
/// lock of theirs on <c>mt_events</c> fails this.
/// </para>
/// </remarks>
internal sealed class SweepLockAllowList
{
    /// <summary>The event store's bookkeeping tables a regular sweep reads, matched as their indexes and sequence are named.</summary>
    public static readonly string[] EventBookkeeping = ["mt_event_progression", "mt_events", "mt_high_water_skips", "mt_high_water_late_events", "mt_parked_identities", "mt_doc_deadletterevent"];

    /// <summary>The checks whose statements may read <see cref="EventBookkeeping" />: the daemon checks, and no other.</summary>
    public static readonly string[] EventBookkeepingReaders = ["D01", "D02", "D03", "D04", "D05", "D06", "D07", "D08", "D09", "D10", "D11"];

    /// <summary>The checks whose statements may read <c>mt_hilo</c>.</summary>
    public static readonly string[] HiloReaders = ["T11"];

    private readonly string documentSchema;
    private readonly string eventSchema;
    private readonly IReadOnlySet<string> eventReaders;
    private readonly IReadOnlySet<string> hiloReaders;

    /// <summary>An allow-list over two sets of statement texts.</summary>
    public SweepLockAllowList(string documentSchema, string eventSchema, IReadOnlySet<string> eventReaders, IReadOnlySet<string> hiloReaders)
    {
        this.documentSchema = documentSchema;
        this.eventSchema = eventSchema;
        this.eventReaders = eventReaders;
        this.hiloReaders = hiloReaders;
    }

    /// <summary>The allow-list for one sweep: the statements its readers ran.</summary>
    public static SweepLockAllowList From(HealthSweep sweep, string documentSchema, string eventSchema)
    {
        ArgumentNullException.ThrowIfNull(sweep);

        return new SweepLockAllowList(
            documentSchema,
            eventSchema,
            StatementsOf(sweep, EventBookkeepingReaders),
            StatementsOf(sweep, HiloReaders));
    }

    /// <summary>Whether a regular sweep may hold <paramref name="held" />.</summary>
    public bool Allows(HeldLock held)
    {
        ArgumentNullException.ThrowIfNull(held);

        if (held.IsCatalogRead || held.IsOwnTransaction)
        {
            return true;
        }

        if (held is not { LockType: "relation", Mode: "AccessShareLock", Relation: { } relation })
        {
            return false;
        }

        if (held.Schema == eventSchema && Array.Exists(EventBookkeeping, table => relation.Contains(table, StringComparison.Ordinal)))
        {
            return eventReaders.Contains(held.Statement);
        }

        return held.Schema == documentSchema
            && relation.Contains("mt_hilo", StringComparison.Ordinal)
            && hiloReaders.Contains(held.Statement);
    }

    private static HashSet<string> StatementsOf(HealthSweep sweep, string[] codes) =>
        [.. sweep.Results
            .Where(x => codes.Contains(x.Check.Code, StringComparer.Ordinal))
            .SelectMany(static x => x.Statements)
            .Select(static x => x.Sql)];
}

/// <summary>
/// The anti-vacuity half of the whole-sweep lock assertion: <see cref="SweepLockAllowList" /> refuses a bookkeeping
/// table read from a check that is not about it, a mode a read does not take, a lock on a document table and an
/// advisory lock - and still admits what the sweep really holds. No database.
/// </summary>
public class SweepLockAllowListTests
{
    private const string DocumentSchema = "generation_medium";
    private const string EventSchema = "generation_medium_events";
    private const string DaemonStatement = "select ... from generation_medium_events.mt_event_progression";
    private const string HiloStatement = "select ... from generation_medium.mt_hilo";
    private const string TableStatement = "select ... from pg_catalog.pg_stat_user_tables";

    private static readonly SweepLockAllowList Allowed = new(
        DocumentSchema,
        EventSchema,
        new HashSet<string>(StringComparer.Ordinal) { DaemonStatement },
        new HashSet<string>(StringComparer.Ordinal) { HiloStatement });

    [Fact]
    public void It_admits_what_a_sweep_holds_and_refuses_everything_else()
    {
        Allowed.Allows(new HeldLock("relation", "AccessShareLock", "pg_catalog", "pg_class", TableStatement)).Should().BeTrue("a catalog read");
        Allowed.Allows(new HeldLock("virtualxid", "ExclusiveLock", null, null, TableStatement)).Should().BeTrue("the transaction's own lock");
        Allowed.Allows(new HeldLock("relation", "AccessShareLock", EventSchema, "mt_events", DaemonStatement)).Should().BeTrue("a daemon check reads mt_events");
        Allowed.Allows(new HeldLock("relation", "AccessShareLock", EventSchema, "pk_mt_events_stream_and_version", DaemonStatement))
            .Should().BeTrue("the planner opens a table's indexes with it");
        Allowed.Allows(new HeldLock("relation", "AccessShareLock", DocumentSchema, "mt_hilo", HiloStatement)).Should().BeTrue("T11 reads mt_hilo");

        Allowed.Allows(new HeldLock("relation", "AccessShareLock", EventSchema, "mt_events", TableStatement))
            .Should().BeFalse("a table check that reads mt_events is not a daemon check, whoever else reads the table");
        Allowed.Allows(new HeldLock("relation", "AccessShareLock", DocumentSchema, "mt_hilo", DaemonStatement))
            .Should().BeFalse("mt_hilo is T11's to read");
        Allowed.Allows(new HeldLock("relation", "RowExclusiveLock", EventSchema, "mt_event_progression", DaemonStatement))
            .Should().BeFalse("a read takes AccessShareLock and nothing stronger");
        Allowed.Allows(new HeldLock("relation", "AccessShareLock", DocumentSchema, "mt_doc_customer", DaemonStatement))
            .Should().BeFalse("no check reads a document table");
        Allowed.Allows(new HeldLock("advisory", "ExclusiveLock", null, null, DaemonStatement)).Should().BeFalse("no check takes an advisory lock");
        Allowed.Allows(new HeldLock("relation", "AccessShareLock", "elsewhere", "mt_events", DaemonStatement))
            .Should().BeFalse("the bookkeeping is this store's, in its own event schema");
    }
}
