using DataStudio.Services;
using Marten;

using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// The audit log: the in-memory ring the Activity page reads, and the copy on the way to the
/// application's own logger with a pinned event id.
/// </summary>
public class StudioActionLogTest
{
    private const string DummyConnectionString =
        "Host=marten-studio-audit-test.invalid;Database=none;Username=none;Password=none";

    private sealed record Harness(
        StudioActionLog Log,
        StudioActionLogService Ring,
        CapturingLoggerProvider Captured,
        TestAuthenticationStateProvider Users,
        StudioState State,
        ServiceProvider Provider) : IDisposable
    {
        public void Dispose() => Provider.Dispose();
    }

    private static Harness CreateHarness(string? storePolicy = "store-policy", string? writePolicy = "write-policy")
    {
        var options = Options.Create(new MartenOptions { StoreAuthorizationPolicy = storePolicy, WriteAuthorizationPolicy = writePolicy });
        var services = new ServiceCollection();
        services.AddMarten(x => x.Connection(DummyConnectionString));
        var provider = services.BuildServiceProvider();

        var users = new TestAuthenticationStateProvider();
        var authorization = MartenSpine.Authorization(options, new TestStoreAuthorizationService(), users);
        var (_, catalog, _) = MartenSpine.Scope(
            options,
            new MartenStoreRegistry(services),
            authorization,
            new TenantDiscovery(options, NullLogger<TenantDiscovery>.Instance),
            provider);
        var state = new StudioState(catalog, NullLogger<StudioState>.Instance);

        var ring = new StudioActionLogService();
        var captured = new CapturingLoggerProvider();
        var log = new StudioActionLog(new StudioActivity(ring, users, []), captured.CreateFactory().CreateLogger<StudioActionLog>(), users, state, MartenDescriptor.Instance, MartenSettings.Of(options));

        return new Harness(log, ring, captured, users, state, provider);
    }

    [Fact]
    public void A_successful_action_lands_in_the_ring_and_in_the_log_as_9200()
    {
        using var harness = CreateHarness();
        harness.Users.SignIn("ops");

        harness.Log.Record("DeleteDocument", "customer/42", StudioActionOutcome.Succeeded, "deleted", StudioCapability.DeleteDocuments);

        var entry = harness.Ring.GetLatest().Should().ContainSingle().Which;
        entry.User.Should().Be("ops");
        entry.Action.Should().Be("DeleteDocument");
        entry.Target.Should().Be("customer/42");
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Message.Should().Be("deleted");
        entry.Capability.Should().Be(nameof(StudioCapability.DeleteDocuments));

        var logged = harness.Captured.Entries.Should().ContainSingle().Which;
        logged.EventId.Id.Should().Be(9200);
        logged.Level.Should().Be(LogLevel.Information);
        logged.Message.Should().Contain("ops").And.Contain("DeleteDocument").And.Contain("customer/42");
    }

    /// <summary>
    /// Written on failure as well as on success. An audit that only records what worked cannot answer the
    /// question people actually ask after an incident, which is what someone tried.
    /// </summary>
    [Fact]
    public void A_failed_action_is_recorded_too_as_9201()
    {
        using var harness = CreateHarness();
        harness.Users.SignIn("viewer");

        harness.Log.Record("ArchiveStream", "order-1", StudioActionOutcome.Failed, "the stream was already archived");

        harness.Ring.GetLatest().Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
        harness.Captured.Entries.Should().ContainSingle().Which.EventId.Id.Should().Be(9201);
        harness.Captured.Entries.Should().NotContain(static x => x.EventId.Id == 9232, "an operation that ran and failed is not a refusal");
    }

    /// <summary>
    /// The Activity page shows the ring to every visitor who may see the entry, so an exception nobody expected is its type there, with the database's code, and names event 9201; the words are in
    /// that event, which only the application's log has.
    /// </summary>
    [Fact]
    public void An_action_an_exception_ended_says_its_type_in_the_ring_and_its_words_in_9201()
    {
        using var harness = CreateHarness();
        InvalidOperationException thrown = new(
            "Saving with Host=db;Password=pg-secret failed",
            new Npgsql.PostgresException("duplicate key", "ERROR", "ERROR", "23505"));

        harness.Log.RecordFailure("BulkDelete", "customer (3 ids)", thrown, StudioCapability.DeleteDocuments, before: "1 deleted.");

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Which;
        entry.Outcome.Should().Be(StudioActionOutcome.Failed);
        entry.Capability.Should().Be(nameof(StudioCapability.DeleteDocuments));
        entry.Message.Should().Be("1 deleted. InvalidOperationException (23505) was thrown; event 9201 in the server log says why");

        CapturedLogEntry logged = harness.Captured.Entries.Should().ContainSingle().Which;
        logged.EventId.Id.Should().Be(9201);
        logged.Message.Should().EndWith("1 deleted. InvalidOperationException: Saving with Host=db;Password=pg-secret failed");
    }

    [Fact]
    public void An_action_ended_by_a_sentence_of_the_studios_says_it_in_both_and_a_refusal_is_one()
    {
        using var harness = CreateHarness();

        harness.Log.RecordFailure("EditDocument", "customer/42", StudioSentence.NotFound("No store is registered under 'x'."), StudioCapability.EditDocuments);
        harness.Log.RecordFailure("EditDocument", "customer/42", new StudioRefusedException("The studio's rule says no."), StudioCapability.EditDocuments);

        harness.Ring.GetLatest().Select(static x => (x.Outcome, x.Message)).Should().BeEquivalentTo(
            [(StudioActionOutcome.Failed, "No store is registered under 'x'."), (StudioActionOutcome.Refused, "The studio's rule says no.")]);
        harness.Captured.Entries.Select(static x => x.EventId.Id).Should().Equal(9201, 9232);
        harness.Captured.Entries[0].Message.Should().EndWith(": No store is registered under 'x'.");
    }

    /// <summary>
    /// #288: a refusal by the studio's own guard is its own outcome and its own event, 9232, at the level 9201 has, with one template that names the capability
    /// - not an operation the database ran and rejected.
    /// </summary>
    [Fact]
    public void A_refused_action_is_recorded_as_refused_with_its_capability_and_logged_as_9232()
    {
        using var harness = CreateHarness();
        harness.Users.SignIn("viewer");

        harness.Log.Record("MartenQuery", "exists (select 1)", StudioActionOutcome.Refused, "'select' makes this clause read outside the collection", StudioCapability.RunSql);

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Which;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.Capability.Should().Be("RunSql");

        CapturedLogEntry logged = harness.Captured.Entries.Should().ContainSingle().Which;
        logged.EventId.Id.Should().Be(9232);
        logged.Level.Should().Be(LogLevel.Information, "the level 9201 has");
        logged.Message.Should().Be(
            "Data Studio user viewer attempted MartenQuery on exists (select 1) in source (unknown), database (unknown), tenant (all) and was refused by the studio's own guard (capability RunSql): 'select' makes this clause read outside the collection");
    }

    /// <summary>
    /// A refusal can name a capability it is not filed under: the entry's Capability (which each module's gate reads) stays empty, RefusedBy carries the name for the column, and 9232
    /// names it.
    /// </summary>
    [Fact]
    public void A_refusal_that_names_a_capability_without_being_filed_under_it_keeps_it_in_RefusedBy_and_names_it_in_9232()
    {
        using var harness = CreateHarness();
        harness.Users.SignIn("viewer");

        harness.Log.Record("MartenQuery", "exists (select 1)", StudioActionOutcome.Refused, "no", capability: null, refusedBy: StudioCapability.RunSql);

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Which;
        entry.Capability.Should().BeNull("a gate judges an entry by its Capability alone");
        entry.RefusedBy.Should().Be(nameof(StudioCapability.RunSql));
        harness.Captured.Entries.Should().ContainSingle().Which.Message.Should().Contain("(capability RunSql)");
    }

    [Fact]
    public void A_refusal_that_names_no_capability_says_so_in_the_one_template()
    {
        using var harness = CreateHarness();
        harness.Users.SignIn("viewer");

        harness.Log.Record("MartenQuery", "alias", StudioActionOutcome.Refused, "no such collection");

        harness.Ring.GetLatest().Should().ContainSingle().Which.Capability.Should().BeNull();
        harness.Captured.Entries.Should().ContainSingle().Which.Message.Should().Contain("(capability (none))");
    }

    /// <summary>The visitor's text reaches 9232 only escaped and bounded, as it reaches 9201.</summary>
    [Fact]
    public void A_refusal_logs_the_visitors_text_escaped_and_bounded()
    {
        using var harness = CreateHarness();
        harness.Users.SignIn("viewer");

        harness.Log.Record("MartenQuery", "a\nforged line", StudioActionOutcome.Refused, new string('x', 10_000), StudioCapability.RunSql);

        string message = harness.Captured.Entries.Should().ContainSingle().Which.Message;
        message.Should().NotContain("\n");
        message.Length.Should().BeLessThan(5_000);
    }

    [Fact]
    public void An_unauthenticated_circuit_is_recorded_as_anonymous()
    {
        using var harness = CreateHarness();

        harness.Log.Record("RunSql", "select 1", StudioActionOutcome.Succeeded);

        harness.Ring.GetLatest().Should().ContainSingle().Which.User.Should().Be("anonymous");
    }

    [Fact]
    public void A_capability_refusal_is_recorded_and_logged_as_9202()
    {
        using var harness = CreateHarness();
        harness.Users.SignIn("viewer");

        var denial = MartenSpine.Denied(StudioCapability.EditDocuments, CapabilityDenialReason.Disabled);
        harness.Log.RecordCapabilityDenied(denial, "EditDocument", "customer/42");

        StudioActionLogEntry entry = harness.Ring.GetLatest().Should().ContainSingle().Which;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused, "the capability guard is the studio's own");
        entry.Capability.Should().Be(nameof(StudioCapability.EditDocuments), "the refusal carries its capability as data");
        harness.Captured.Entries.Should().ContainSingle(x => x.EventId.Id == 9232).Which.Message.Should().Contain("capability EditDocuments");
        harness.Captured.Entries.Should().NotContain(x => x.EventId.Id == 9201);

        var warning = harness.Captured.Entries.Should().ContainSingle(x => x.EventId.Id == 9202).Which;
        warning.Level.Should().Be(LogLevel.Warning);
        warning.Message.Should().Contain("MartenOptions.Capabilities.EditDocuments");
    }

    /// <summary>
    /// A capability the module does not offer has no option a host could set, so it is recorded in the ring and not as 9202, which
    /// would name an empty option (P402-K).
    /// </summary>
    [Fact]
    public void A_capability_the_module_does_not_offer_is_recorded_without_9202()
    {
        using var harness = CreateHarness();
        harness.Users.SignIn("viewer");

        var denial = MartenSpine.Denied(StudioCapability.EditDocuments, CapabilityDenialReason.NotOffered);
        harness.Log.RecordCapabilityDenied(denial, "EditDocument", "customer/42");

        harness.Ring.GetLatest().Should().ContainSingle().Which.Message.Should().Contain("does not offer it");
        harness.Captured.Entries.Should().NotContain(static x => x.EventId.Id == 9202);
    }

    /// <summary>
    /// The refused scope is named in the log and never to the visitor: whoever administers the process
    /// has to be able to reconstruct the refusal, and the person refused must not learn which stores,
    /// databases and tenants exist.
    /// </summary>
    [Fact]
    public void A_scope_refusal_is_logged_as_9203_and_names_the_scope()
    {
        using var harness = CreateHarness();
        harness.Users.SignIn("viewer");

        harness.Log.RecordScopeDenied(new StudioScope("invoicing", "srv/db", "acme"), StudioPolicyKind.Scope, "OpenStore", "invoicing");

        var warning = harness.Captured.Entries.Should().ContainSingle(x => x.EventId.Id == 9203).Which;
        warning.Level.Should().Be(LogLevel.Warning);
        warning.Message.Should().Contain("invoicing").And.Contain("srv/db").And.Contain("acme").And.Contain("store-policy");

        harness.Ring.GetLatest().Should().ContainSingle().Which.DatabaseScope()!.StoreKey.Should().Be("invoicing");
        harness.Ring.GetLatest()[0].Outcome.Should().Be(StudioActionOutcome.Refused, "a policy refusal is the studio's own guard saying no");
        harness.Captured.Entries.Should().Contain(x => x.EventId.Id == 9232);
        harness.Captured.Entries.Should().NotContain(x => x.EventId.Id == 9201);
    }

    /// <summary>
    /// The one place a refusal's policy is named, for every service of every module. A write is judged by the store policy where the
    /// host configured no write policy of its own, so that is the setting the entry has to name.
    /// </summary>
    [Theory]
    [InlineData("Scope", "write-policy", "store-policy")]
    [InlineData("Write", "write-policy", "write-policy")]
    [InlineData("Write", null, "store-policy")]
    [InlineData("Write", " ", "store-policy")]
    [InlineData(null, "write-policy", "(none)")]
    public void Event_9203_names_the_policy_as_the_host_configured_it(string? refusedBy, string? writePolicy, string expected)
    {
        using var harness = CreateHarness(writePolicy: writePolicy);

        harness.Log.RecordScopeDenied(
            new StudioScope("invoicing", "srv/db", "acme"),
            refusedBy is null ? null : Enum.Parse<StudioPolicyKind>(refusedBy),
            "DeleteDocument",
            "customer/42",
            StudioCapability.DeleteDocuments);

        harness.Captured.Entries.Should().ContainSingle(x => x.EventId.Id == 9203).Which
            .Message.Should().EndWith("by policy " + expected);
    }

    [Fact]
    public void The_ring_is_newest_first_and_bounded()
    {
        var ring = new StudioActionLogService();

        for (var i = 0; i < StudioActionLogService.MaxEntries + 25; i++)
        {
            ring.Record(new StudioActionLogEntry(
                DateTimeOffset.UnixEpoch.AddSeconds(i), "ops", new DatabaseAuditScope("default", "db", null).ToAuditScope(MartenDescriptor.Key, hasTenants: true),
                "Action" + i, "target", StudioActionOutcome.Succeeded, null, null));
        }

        var latest = ring.GetLatest();

        latest.Should().HaveCount(StudioActionLogService.MaxEntries);
        latest[0].Action.Should().Be("Action" + (StudioActionLogService.MaxEntries + 24), "newest first");
        latest.Should().NotContain(x => x.Action == "Action0", "the oldest fall out");
    }

    [Fact]
    public void GetLatest_clamps_what_it_is_asked_for()
    {
        var ring = new StudioActionLogService();
        for (var i = 0; i < 10; i++)
        {
            ring.Record(new StudioActionLogEntry(
                DateTimeOffset.UnixEpoch, "ops", new DatabaseAuditScope("default", "db", null).ToAuditScope(MartenDescriptor.Key, hasTenants: true), "Action" + i, "target", StudioActionOutcome.Succeeded, null, null));
        }

        ring.GetLatest(0).Should().HaveCount(1);
        ring.GetLatest(3).Should().HaveCount(3);
        ring.GetLatest(int.MaxValue).Should().HaveCount(10);
    }

    /// <summary>
    /// The ring stamps every entry with its own count, so two identical actions are two entries.
    /// </summary>
    /// <remarks>
    /// <see cref="StudioActionLogEntry" /> is a record and has value equality: the same user deleting the
    /// same document twice produces two entries that are equal to each other, and the Activity page keyed
    /// its rows on the entry. A duplicate Blazor <c>@key</c> makes the renderer reuse the wrong row.
    /// </remarks>
    [Fact]
    public void Two_identical_actions_get_distinct_sequence_numbers()
    {
        var ring = new StudioActionLogService();
        var entry = new StudioActionLogEntry(
            DateTimeOffset.UnixEpoch, "ops", new DatabaseAuditScope("default", "db", null).ToAuditScope(MartenDescriptor.Key, hasTenants: true), "DeleteDocument", "customer/42", StudioActionOutcome.Succeeded, "deleted", null);

        ring.Record(entry);
        ring.Record(entry);

        var recorded = ring.GetLatest();
        recorded.Should().HaveCount(2);
        recorded.Select(x => x.Sequence).Should().OnlyHaveUniqueItems();
        recorded[0].Sequence.Should().BeGreaterThan(recorded[1].Sequence, "newest first, and the count only goes up");

        // Without the sequence the two are the same object as far as any key is concerned.
        (recorded[0] with { Sequence = 0 }).Should().Be(recorded[1] with { Sequence = 0 });
    }

    /// <summary>
    /// All twelve audit ids are declared from the first packet that logs any of them, so the numbers are
    /// reserved rather than assigned in the order features happen to land. 9212-9220 are the operational
    /// anomalies DB-0 added, each logged at the level <c>StudioLogThrottle</c> chose.
    /// </summary>
    /// <remarks>
    /// One id space, four declaring classes: the engine's <c>StudioLog</c>, the core's <c>DatabaseLog</c>, the Marten module's <c>MartenLog</c> and the shell's
    /// <c>ShellLiveLog</c> (9220, the one event the shell logs). The ids are checked across all three, so an event moved from one
    /// to another keeps its number and a number is never declared twice. The audit templates are private, so the scan reads
    /// non-public methods too.
    /// </remarks>
    [Fact]
    public void Every_reserved_event_id_exists_exactly_once()
    {
        var declared = new[] { typeof(StudioLog), typeof(DatabaseLog), typeof(MartenLog), typeof(DataStudio.Services.ShellLiveLog) }
            .SelectMany(static type => type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static))
            .Select(x => x.GetCustomAttributes(typeof(LoggerMessageAttribute), inherit: false).FirstOrDefault())
            .OfType<LoggerMessageAttribute>()
            .Select(x => x.EventId)
            .Order()
            .ToArray();

        // 9212-9220 are DB-0's throttled anomalies and 9221 DB-0-fix-2's (a store policy that threw while the
        // tenant listing was filtered); 9231 is 960-H's (the source or write policy threw while one scope was asked about); 9232 is #288's (an action the studio's own guard refused);
        // 9230 is the database browser's startup warning (DB-1, 9230-9234);
        // 9235-9237 are its row reads (DB-3): the filter and key values the ring never holds, and
        // the throttled read failure. 9238 is a page that caught what it says only the type of, throttled. 9239 is a service that did. 9222 is the health advisor's throttled check failure (H1). 9245 and 9246
        // are Database > Sessions' (H3, 9245-9249): the first details read, and the throttled read failure.
        // 9206 was the schema apply's, retired in 3.3.0; 9207, 9208, 9225 and 9226 were the projection daemon's controls', retired in 3.2.0
        // (Retired_event_ids_are_never_declared_again).
        // 9227 is 1.2-SHAPE's: a documents shape check that finished, at Debug; 9228 is the events check's, in the same words.
        // 9229 is TENANT-DB's: the search for the database that holds a link's tenant stopped at its bound of databases, at Debug.
        // 9265 is the Tenants overview's (1.2: the first read of its activity-gated columns). 9260-9264 are LINQ mode's (F7): a run, a refusal, a Postgres failure, an unexpected exception, and the
        // advice it could not give. 9270 is the opt-in health export's throttled failure (H8, 9270-9274). 9280 is
        // the statement checks' (H7, 9280-9284): a statement T02 could not plan, and a plan's prepared statement it
        // could not take back, both at Debug. 9290 is the server checks' platform detector (H10, 9290-9294), at Debug.
        // 9320 is DEPS' (9320-9329): a dead-letter rewind Marten refused as an unknown subscription, kept with Marten's
        // own words, which the page and the audit are not given. 9410 is W5-CAP's (9410-9419): the Storage page's throttled
        // read failure. 9420 and 9421 are W5-V1's (9420-9429): a bloat measure the visitor pressed that failed, and one
        // refused for an expected reason, at Debug. 9430 and 9431 are W5-R2's (9430-9439): the Replication page's throttled
        // facts read failure and a tablespace size the visitor asked for that failed. 9440 is W5-S2's (9440-9449): the
        // Server page's throttled facts read failure. 9500 and 9501 are W5-AUR's (9500-9509): the host's capacity source
        // that threw, and Aurora's own reads that failed, both throttled.
        // 9450-9452 are W5-Q1's (9450-9459): the Statements page refused by its gate at Debug, its throttled read
        // failure, and its first read in a circuit, the audit line.
        // 9250 and 9251 are W5-API's (9250-9254): one call of the diagnostics API, at Debug, and a section of a snapshot that
        // could not be read, throttled.
        // 9223 and 9224 are 1.2-H-C's: a finding's on-demand action the visitor pressed that failed (Warning, one line per press),
        // and one refused for an expected reason (Debug).
        // 9460-9462 are 1.0-C43's (9460-9469), the opt-in connection history's sampler: a round that failed and a server that
        // could not be sampled, both throttled, and a source it could not list, at Debug. 9463 and 9464 are #46's: a backlog of samples the
        // store refused, written (Information, once per drain) or outgrown (throttled). 9490 is 1.1's: an AcceptedChecks entry for a
        // retired check, accepted and ignored, once per code at Information.
        declared.Should().Equal(
            9200, 9201, 9202, 9203, 9204, 9205, 9209, 9210, 9211,
            9212, 9213, 9214, 9215, 9216, 9217, 9218, 9219, 9220, 9221, 9222, 9223, 9224, 9227, 9228, 9229, 9230, 9231, 9232, 9235, 9236, 9237, 9238, 9239, 9245,
            9246, 9250, 9251, 9260, 9261, 9262, 9263, 9264, 9265, 9270, 9280, 9281, 9290, 9320, 9410, 9420, 9421, 9430, 9431, 9440,
            9450, 9451, 9452, 9460, 9461, 9462, 9463, 9464, 9490, 9500, 9501);
    }

    /// <summary>
    /// The split itself: the core's class declares the events the database kit logs, the engine's the ones only the engine logs, and the Marten module's the ones only it
    /// logs - so no later packet needs to add a method to the shared class to log a Marten fact, or the reverse.
    /// </summary>
    [Fact]
    public void The_shared_and_the_Marten_events_are_split_by_who_logs_them()
    {
        static int[] Ids(Type type) =>
        [
            .. type
                .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .Select(static x => x.GetCustomAttributes(typeof(LoggerMessageAttribute), inherit: false).FirstOrDefault())
                .OfType<LoggerMessageAttribute>()
                .Select(static x => x.EventId)
                .Order(),
        ];

        Ids(typeof(StudioLog)).Should().Equal(
            9214, 9223, 9224, 9230,
            9245, 9246, 9250, 9251, 9270, 9280, 9281, 9290, 9410, 9420, 9421, 9430, 9431, 9440, 9450, 9451, 9452, 9460, 9461, 9462, 9463, 9464,
            9490, 9500, 9501);

        Ids(typeof(DatabaseLog)).Should().Equal(9200, 9201, 9202, 9203, 9204, 9205, 9210, 9213, 9219, 9221, 9222, 9229, 9231, 9232, 9235, 9236, 9237, 9238, 9239);

        Ids(typeof(MartenLog)).Should().Equal(
            9209, 9211, 9212, 9215, 9216, 9217, 9218, 9227, 9228, 9260, 9261, 9262, 9263, 9264, 9265, 9320);
    }

    /// <summary>
    /// An event id keeps its meaning (<c>docs/stability.md</c>): the ids of the projection daemon's controls, retired in 3.2.0 - a rebuild's
    /// start and end and an orphaned progression row's removal and its refusal - and the schema apply's, retired in 3.3.0, are declared by no studio assembly again.
    /// </summary>
    [Fact]
    public void Retired_event_ids_are_never_declared_again()
    {
        int[] retired = [9206, 9207, 9208, 9225, 9226];

        System.Reflection.Assembly[] studio =
        [
            typeof(StudioLog).Assembly, typeof(DatabaseLog).Assembly, typeof(MartenLog).Assembly, typeof(DataStudio.Services.ShellLiveLog).Assembly,
            typeof(DataStudio.StoreKit.Services.Projections.IProjectionDataService).Assembly, typeof(DataStudio.Database.Services.StudioCapabilityGuard).Assembly,
            typeof(DataStudio.Postgres.Services.Health.HealthActionService).Assembly,
        ];

        studio.Should().OnlyHaveUniqueItems("each anchor stands for an assembly of its own: two in one leave another assembly unread");
        studio
            .SelectMany(static assembly => assembly.GetTypes())
            .SelectMany(static type => type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            .SelectMany(static method => method.GetCustomAttributes(typeof(LoggerMessageAttribute), inherit: false).OfType<LoggerMessageAttribute>())
            .Select(static x => x.EventId)
            .Should().NotIntersectWith(retired);
    }
}
