using FirebirdSql.Data.FirebirdClient;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Firebird.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Firebird.Tests;

/// <summary>The gates of the monitoring page's reads: the capability, the source policy and the write policy, with every refusal of the lists audited.</summary>
public class FirebirdActivityServiceTests
{
    private const string Host = "Data Source=db1;Database=/data/orders.fdb;User=app;Password=apppw";

    private static readonly StudioScope Scope = new("orders", "orders", null);

    private sealed class Studio : IDisposable
    {
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;

        public Studio(Action<FirebirdOptions> configure)
        {
            provider = FirebirdHost.Build(
                options =>
                {
                    options.AddDataSource("orders", static _ => new CountingFirebirdDataSource(Host));
                    configure(options);
                },
                services =>
                {
                    services.AddAuthorizationBuilder().AddPolicy("nobody", static policy => policy.RequireAssertion(static _ => false));
                    services.AddSingleton<IFirebirdActivitySnapshots>(Snapshots);
                });
            scope = provider.CreateScope();
        }

        public Answers Snapshots { get; } = new();

        public IFirebirdActivityService Service => scope.ServiceProvider.GetRequiredService<IFirebirdActivityService>();

        public IReadOnlyList<StudioActionLogEntry> Audit => scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest();

        public void Dispose()
        {
            scope.Dispose();
            provider.Dispose();
        }
    }

    private static Studio Open(Action<FirebirdOptions>? configure = null) => new(options =>
    {
        options.Capabilities.ViewDatabaseActivity = true;
        configure?.Invoke(options);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_the_capability_nothing_is_read_and_the_lists_are_refused_and_audited(bool readOnly)
    {
        DatabaseRefusal refusal = readOnly ? DatabaseRefusal.ReadOnly : DatabaseRefusal.CapabilityOff;
        using Studio studio = new(options =>
        {
            options.Capabilities.ViewDatabaseActivity = readOnly;
            options.ReadOnly = readOnly;
        });

        FirebirdActivitySummary summary = await studio.Service.GetSummaryAsync(Scope, TestContext.Current.CancellationToken);

        summary.Refusal.Should().Be(refusal);
        summary.Off.Should().BeTrue();
        summary.Gap.Should().BeNull();
        studio.Audit.Should().BeEmpty("a page that asks is not an attempt");

        (await studio.Service.GetDetailsAsync(Scope, TestContext.Current.CancellationToken)).Refusal.Should().Be(refusal);
        (await studio.Service.GetPlanAsync(Scope, 1, TestContext.Current.CancellationToken)).Refusal.Should().Be(refusal);

        studio.Snapshots.Reads.Should().Be(0);
        studio.Audit.Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused && x.Capability == "ViewDatabaseActivity");
    }

    [Fact]
    public async Task The_source_policy_refuses_the_numbers_and_the_lists_alike()
    {
        using Studio studio = Open(static options => options.SourceAuthorizationPolicy = "nobody");

        FirebirdActivitySummary summary = await studio.Service.GetSummaryAsync(Scope, TestContext.Current.CancellationToken);
        FirebirdActivityDetails details = await studio.Service.GetDetailsAsync(Scope, TestContext.Current.CancellationToken);

        summary.Refusal.Should().Be(DatabaseRefusal.StorePolicy);
        summary.Gap.Should().BeNull();
        details.Refusal.Should().Be(DatabaseRefusal.StorePolicy);
        details.Snapshot.Should().BeNull();
        studio.Snapshots.Reads.Should().Be(0);
        studio.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task The_write_policy_leaves_the_numbers_and_refuses_the_lists()
    {
        using Studio studio = Open(static options => options.WriteAuthorizationPolicy = "nobody");

        FirebirdActivitySummary summary = await studio.Service.GetSummaryAsync(Scope, TestContext.Current.CancellationToken);

        summary.Refusal.Should().Be(DatabaseRefusal.None);
        summary.Gap.Should().Be(ActivitySamples.Busy().Gap);
        summary.Access!.IsOpen.Should().BeFalse();
        summary.Access.Refusal.Should().Be(DatabaseRefusal.WritePolicy);
        studio.Audit.Should().BeEmpty();

        FirebirdActivityDetails details = await studio.Service.GetDetailsAsync(Scope, TestContext.Current.CancellationToken);
        FirebirdStatementPlan plan = await studio.Service.GetPlanAsync(Scope, 77, TestContext.Current.CancellationToken);

        details.Refusal.Should().Be(DatabaseRefusal.WritePolicy);
        details.Snapshot.Should().BeNull();
        plan.Refusal.Should().Be(DatabaseRefusal.WritePolicy);
        plan.Plan.Should().BeNull();
        studio.Snapshots.Plans.Should().Be(0);
        studio.Audit.Should().HaveCount(2).And.OnlyContain(static x => x.Outcome == StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task An_admitted_visitor_is_given_the_lists_and_the_circuit_records_one_read_of_the_database()
    {
        using Studio studio = Open();

        FirebirdActivityDetails first = await studio.Service.GetDetailsAsync(Scope, TestContext.Current.CancellationToken);
        await studio.Service.GetDetailsAsync(Scope, TestContext.Current.CancellationToken);

        first.Snapshot!.Connections.Should().NotBeEmpty();

        StudioActionLogEntry entry = studio.Audit.Should().ContainSingle().Which;
        entry.Action.Should().Be("Read database activity");
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Capability.Should().Be("ViewDatabaseActivity");
    }

    [Fact]
    public async Task Each_plan_that_is_opened_is_recorded_once_by_its_statement_and_connection_and_never_by_its_text()
    {
        using Studio studio = Open();

        await studio.Service.GetDetailsAsync(Scope, TestContext.Current.CancellationToken);
        FirebirdStatementPlan plan = await studio.Service.GetPlanAsync(Scope, 77, TestContext.Current.CancellationToken);
        await studio.Service.GetPlanAsync(Scope, 77, TestContext.Current.CancellationToken);
        studio.Snapshots.Plan = new FirebirdRunningPlan(413, "Select Expression");
        await studio.Service.GetPlanAsync(Scope, 1234567, TestContext.Current.CancellationToken);

        plan.Plan.Should().Be("Select Expression");
        studio.Audit.Select(static x => x.Target).Should().BeEquivalentTo(
            "connections, transactions and running statements",
            "the plan of statement 77 of connection 412",
            "the plan of statement 1234567 of connection 413");
        studio.Audit.Should().OnlyContain(static x => x.Outcome == StudioActionOutcome.Succeeded && !x.Message!.Contains("Select", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, "This statement is no longer running.")]
    [InlineData(false, "The statement is no longer running, or this login may not see it.")]
    public async Task A_statement_that_has_ended_has_no_plan_and_says_so(bool seesEveryConnection, string said)
    {
        using Studio studio = Open();
        studio.Snapshots.Plan = null;
        studio.Snapshots.SeesEveryConnection = seesEveryConnection;

        FirebirdStatementPlan plan = await studio.Service.GetPlanAsync(Scope, 77, TestContext.Current.CancellationToken);

        plan.Plan.Should().BeNull();
        plan.Reason.Should().Be(said);
        studio.Audit.Should().ContainSingle().Which.Message.Should().Be(FirebirdWords.ActivityPlanMissing);
    }

    [Fact]
    public async Task A_read_that_fails_says_why_without_the_servers_words()
    {
        using Studio studio = Open();
        studio.Snapshots.Failure = new FirebirdModuleException("The studio's own sentence.");

        FirebirdActivitySummary summary = await studio.Service.GetSummaryAsync(Scope, TestContext.Current.CancellationToken);

        summary.Refusal.Should().Be(DatabaseRefusal.Unavailable);
        summary.Reason.Should().Be("The database's activity could not be read: The studio's own sentence.");

        // Whoever else threw it, its words are not the studio's to show.
        studio.Snapshots.Failure = new InvalidOperationException("Password=hunter2");
        (await studio.Service.GetSummaryAsync(Scope, TestContext.Current.CancellationToken))
            .Reason.Should().Be("The database's activity could not be read: InvalidOperationException was thrown");
    }

    [Fact]
    public async Task A_server_that_is_away_is_not_said_to_have_refused_the_read()
    {
        using Studio studio = Open();
        await using FbConnection away = new("Data Source=127.0.0.1;Port=1;Database=/data/orders.fdb;User=app;Password=apppw");
        studio.Snapshots.Failure =
            (await FluentActions.Awaiting(() => away.OpenAsync(TestContext.Current.CancellationToken)).Should().ThrowAsync<FbException>()).Which;

        FirebirdActivitySummary summary = await studio.Service.GetSummaryAsync(Scope, TestContext.Current.CancellationToken);

        summary.Reason.Should().Be(FirebirdWords.ActivityUnreadable(FirebirdWords.ReadConnectionLost));
    }

    [Fact]
    public async Task A_read_that_fails_is_recorded_as_failed_once_until_the_outcome_changes()
    {
        using Studio studio = Open();
        studio.Snapshots.Failure = new FirebirdModuleException("The studio's own sentence.");

        await studio.Service.GetDetailsAsync(Scope, TestContext.Current.CancellationToken);
        await studio.Service.GetDetailsAsync(Scope, TestContext.Current.CancellationToken);
        FirebirdStatementPlan plan = await studio.Service.GetPlanAsync(Scope, 77, TestContext.Current.CancellationToken);

        plan.Refusal.Should().Be(DatabaseRefusal.Unavailable);
        studio.Audit.Should().OnlyContain(static x => x.Outcome == StudioActionOutcome.Failed
            && x.Message == "The database's activity could not be read: The studio's own sentence.");
        studio.Audit.Select(static x => x.Target).Should().BeEquivalentTo("connections, transactions and running statements", "the plan of statement 77");

        studio.Snapshots.Failure = null;
        await studio.Service.GetDetailsAsync(Scope, TestContext.Current.CancellationToken);

        studio.Audit.Should().HaveCount(3).And.ContainSingle(static x => x.Outcome == StudioActionOutcome.Succeeded);
    }

    private sealed class Answers : IFirebirdActivitySnapshots
    {
        public int Reads { get; private set; }

        public int Plans { get; private set; }

        public FirebirdRunningPlan? Plan { get; set; } = new(412, "Select Expression");

        public Exception? Failure { get; set; }

        public bool SeesEveryConnection { get; set; } = true;

        public Task<FirebirdActivitySnapshot> GetAsync(string sourceKey, FirebirdDatabase database, CancellationToken cancellationToken)
        {
            Reads++;
            return Failure is null
                ? Task.FromResult(ActivitySamples.Busy() with { SeesEveryConnection = SeesEveryConnection })
                : Task.FromException<FirebirdActivitySnapshot>(Failure);
        }

        public Task<FirebirdRunningPlan?> PlanAsync(FirebirdDatabase database, long statementId, CancellationToken cancellationToken)
        {
            Plans++;
            return Failure is null ? Task.FromResult(Plan) : Task.FromException<FirebirdRunningPlan?>(Failure);
        }
    }
}
