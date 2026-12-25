using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Firebird.Tests.Support;
using DataStudio.Services;

namespace DataStudio.Firebird.Tests;

/// <summary>The measure of table sizes over statistics that answer without a server: its gate, what it refuses, its one run a database, its patience and what the audit keeps.</summary>
public class FirebirdMeasureServiceTests
{
    private const string Host = "Data Source=db1;Database=/data/orders.fdb;User=app;Password=apppw";

    private static readonly StudioScope Scope = new("orders", "orders", null);

    private sealed class Statistics : IFirebirdStatisticsRunner
    {
        public long Bytes { get; set; } = 1024;

        public TaskCompletionSource<IReadOnlyList<string>> Lines { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Runs { get; private set; }

        public Task<FirebirdDatabaseSize> SizeAsync(FirebirdDatabase database) => Task.FromResult(new FirebirdDatabaseSize("/data/orders.fdb", Bytes));

        public Task<IReadOnlyList<string>> RunAsync(FirebirdConnectionSettings settings)
        {
            Runs++;
            return Lines.Task;
        }
    }

    /// <summary>A clock whose timers fire at once: the studio's patience ends as soon as it starts.</summary>
    private sealed class Impatient : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = System.CreateTimer(callback, state, TimeSpan.Zero, period);
            return timer;
        }
    }

    private sealed class Studio : IDisposable
    {
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;

        public Studio(Action<FirebirdOptions>? configure = null, TimeProvider? time = null)
        {
            provider = FirebirdHost.Build(
                options =>
                {
                    options.AddDataSource("orders", static _ => new CountingFirebirdDataSource(Host));
                    options.Capabilities.BrowseDatabase = true;
                    configure?.Invoke(options);
                },
                services =>
                {
                    services.AddAuthorizationBuilder()
                        .AddPolicy("nobody", static policy => policy.RequireAssertion(static _ => false))
                        .AddPolicy("not-orders", static policy => policy.RequireAssertion(static context => context.Resource is FirebirdResource { Database: not "orders" }));
                    services.AddSingleton<IFirebirdStatisticsRunner>(Statistics);

                    if (time is not null)
                    {
                        services.AddSingleton(time);
                    }
                });
            scope = provider.CreateScope();
        }

        public Statistics Statistics { get; } = new();

        public IFirebirdMeasureService Service => scope.ServiceProvider.GetRequiredService<IFirebirdMeasureService>();

        public IReadOnlyList<StudioActionLogEntry> Audit => scope.ServiceProvider.GetRequiredService<StudioActionLog>().GetLatest();

        public void Dispose()
        {
            scope.Dispose();
            provider.Dispose();
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_measure_parses_what_the_service_wrote_and_is_audited_with_the_databases_name_alone()
    {
        using Studio studio = new();
        studio.Statistics.Lines.SetResult(GstatOutput.Firebird5);

        FirebirdMeasureResult result = await studio.Service.MeasureAsync(Scope, Token);

        result.Message.Should().BeNull();
        result.Tables!.Select(static x => x.Table).Should().Equal("BIG_A", "BIG_B", "TRG_LOG", "MEDIA");

        StudioActionLogEntry entry = studio.Audit.Should().ContainSingle().Subject;
        entry.Action.Should().Be("Measure table sizes");
        entry.Target.Should().Be("orders");
        entry.Outcome.Should().Be(StudioActionOutcome.Succeeded);
        entry.Capability.Should().Be("BrowseDatabase");
        entry.ToString().Should().NotContain("/data/orders.fdb").And.NotContain("apppw");
    }

    [Fact]
    public async Task It_needs_BrowseDatabase_and_is_off_under_ReadOnly()
    {
        using Studio off = new(static options => options.Capabilities.BrowseDatabase = false);
        using Studio readOnly = new(static options => options.ReadOnly = true);

        foreach (Studio studio in new[] { off, readOnly })
        {
            FirebirdMeasureResult result = await studio.Service.MeasureAsync(Scope, Token);

            result.Tables.Should().BeNull();
            result.Message.Should().Contain("BrowseDatabase");
            studio.Statistics.Runs.Should().Be(0);
            studio.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
        }
    }

    [Fact]
    public async Task The_write_policy_refuses_it_before_anything_is_read_and_the_refusal_is_audited()
    {
        using Studio studio = new(static options => options.WriteAuthorizationPolicy = "nobody");

        FirebirdMeasureResult result = await studio.Service.MeasureAsync(Scope, Token);

        result.Tables.Should().BeNull();
        result.Message.Should().Contain("The write policy (FirebirdOptions.WriteAuthorizationPolicy");
        studio.Statistics.Runs.Should().Be(0);
        studio.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    [Fact]
    public async Task The_source_policy_refuses_it_before_anything_is_read_and_the_refusal_is_audited()
    {
        using Studio studio = new(static options => options.SourceAuthorizationPolicy = "nobody");

        FirebirdMeasureResult result = await studio.Service.MeasureAsync(Scope, Token);

        result.Tables.Should().BeNull();
        result.Message.Should().Contain("The source policy (FirebirdOptions.SourceAuthorizationPolicy)");
        studio.Statistics.Runs.Should().Be(0);
        studio.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);
    }

    /// <summary>Task 5f37: a link may spell the source in another case. The entry and its target name the registered one, once the scope resolved and where the policy refused only that name.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task It_is_audited_under_the_registered_name_whatever_the_link_spelled(bool refused)
    {
        using Studio studio = new(options => options.SourceAuthorizationPolicy = refused ? "not-orders" : null);
        studio.Statistics.Lines.SetResult(GstatOutput.Firebird5);

        (await studio.Service.MeasureAsync(new StudioScope("ORDERS", "ORDERS", null), Token)).Tables.Should().Match(x => (x == null) == refused);

        StudioActionLogEntry entry = studio.Audit.Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(refused ? StudioActionOutcome.Refused : StudioActionOutcome.Succeeded);
        entry.Scope.Value.Should().Be(new DatabaseAuditScope("orders", "orders", null));
        entry.Target.Should().Be("orders");
    }

    [Fact]
    public async Task A_database_above_four_gibibytes_is_refused_with_the_command_and_the_audit_names_no_path()
    {
        using Studio studio = new();
        studio.Statistics.Bytes = (4L << 30) + 1;

        FirebirdMeasureResult result = await studio.Service.MeasureAsync(Scope, Token);

        result.Message.Should().Contain("gstat -d -i -r \"/data/orders.fdb\"").And.Contain("4.0 GiB");
        studio.Statistics.Runs.Should().Be(0);

        StudioActionLogEntry entry = studio.Audit.Should().ContainSingle().Subject;
        entry.Outcome.Should().Be(StudioActionOutcome.Refused);
        entry.ToString().Should().NotContain("/data/orders.fdb");
    }

    [Fact]
    public async Task Four_gibibytes_exactly_is_measured()
    {
        using Studio studio = new();
        studio.Statistics.Bytes = 4L << 30;
        studio.Statistics.Lines.SetResult([]);

        (await studio.Service.MeasureAsync(Scope, Token)).Message.Should().BeNull();
        studio.Statistics.Runs.Should().Be(1);
    }

    [Fact]
    public async Task A_second_measure_of_a_database_is_refused_while_one_runs_and_allowed_after_it()
    {
        using Studio studio = new();
        Task<FirebirdMeasureResult> first = studio.Service.MeasureAsync(Scope, Token);

        FirebirdMeasureResult second = await studio.Service.MeasureAsync(Scope, Token);

        second.Message.Should().Be(FirebirdWords.MeasureRunning);
        studio.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Refused);

        studio.Statistics.Lines.SetResult([]);
        (await first).Message.Should().BeNull();
        (await studio.Service.MeasureAsync(Scope, Token)).Message.Should().BeNull();
    }

    [Fact]
    public async Task The_studio_stops_waiting_and_holds_the_database_until_the_server_is_done()
    {
        using Studio studio = new(time: new Impatient());

        FirebirdMeasureResult result = await studio.Service.MeasureAsync(Scope, Token);

        result.Message.Should().Be(FirebirdWords.MeasureNotWaitedFor(TimeSpan.FromSeconds(60)));
        studio.Audit.Should().ContainSingle().Which.Outcome.Should().Be(StudioActionOutcome.Failed);
        (await studio.Service.MeasureAsync(Scope, Token)).Message.Should().Be(FirebirdWords.MeasureRunning, "the server still reads");

        studio.Statistics.Lines.SetResult([]);
    }

    [Fact]
    public async Task A_visitor_who_leaves_is_audited_and_the_database_is_held_until_the_server_is_done()
    {
        using Studio studio = new();
        using CancellationTokenSource visitor = new();
        Task<FirebirdMeasureResult> measure = studio.Service.MeasureAsync(Scope, visitor.Token);
        await visitor.CancelAsync();

        await measure.Invoking(static x => x).Should().ThrowAsync<OperationCanceledException>();
        studio.Audit.Should().ContainSingle().Which.Message.Should().Be("cancelled");
        (await studio.Service.MeasureAsync(Scope, Token)).Message.Should().Be(FirebirdWords.MeasureRunning, "the server still reads");

        studio.Statistics.Lines.SetResult([]);
    }

    [Fact]
    public async Task A_failure_says_the_same_on_the_page_and_in_the_audit()
    {
        using Studio studio = new();
        studio.Statistics.Lines.SetException(new InvalidDataException("secret words of the server"));

        FirebirdMeasureResult result = await studio.Service.MeasureAsync(Scope, Token);

        result.Message.Should().Be("The measure failed: InvalidDataException was thrown");
        studio.Audit.Should().ContainSingle().Which.Message.Should().Be(result.Message);
    }
}
