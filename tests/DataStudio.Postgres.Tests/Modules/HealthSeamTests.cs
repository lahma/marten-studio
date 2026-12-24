using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using Bunit;

using DataStudio.Marten.Tests.Support;

using DataStudio.Database.Components.Health;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Tests.Support;
using DataStudio.Services.Settings;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataStudio.Postgres.Tests.Modules;

/// <summary>
/// The health framework's seam (<see cref="IHealthEngine" />), held by a second module that is not Postgres: an engine of two areas
/// with letters of its own, no driver and no connection, run through the core's registry and sweeper and the kit's report.
/// </summary>
public class HealthSeamTests
{
    private const string Statement = "select secret from another.program where password = 'hunter2'";

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task Another_modules_engine_sweeps_through_the_core_alone()
    {
        FakeEngine engine = new();
        HealthSweep sweep = await Sweeper(engine).SweepAsync(Resolved(), HealthSweepKind.Regular, Token);

        sweep.Results.Select(static x => x.Check.Code).Should().Equal(["X01", "X02", "Y01", "Y02"], "by area and then code");
        sweep.Results.Select(static x => x.Outcome).Should().Equal(
            HealthCheckOutcome.Checked, HealthCheckOutcome.Unavailable, HealthCheckOutcome.Failed, HealthCheckOutcome.Checked);

        HealthCheckResult found = sweep.Results[0];
        found.Check.AreaInfo.Title.Should().Be("Pages");
        found.Check.DocsUrl.Should().Be("https://example.invalid/health/pages.md#x01-a-thing-to-find");
        found.Findings.Should().ContainSingle().Which.AreaInfo.Should().BeSameAs(found.Check.AreaInfo);

        HealthCheckResult refused = sweep.Results[1];
        refused.Problem!.Reason.Should().Be("The fake database refused the read.", "the module classifies its own database's exceptions");
        refused.Problem.ServerText.Should().Be("permission denied for schema another");

        sweep.Results[2].Problem!.ServerText.Should().BeNull("an exception the module does not know is worded by the sweeper");
        engine.Gates.Should().Contain([HealthGate.Database, HealthGate.Activity], "each evaluator is handed its own gate's evaluation");
        engine.Disposed.Should().Be(1, "the module's sweep state ends with the sweep");
    }

    [Fact]
    public async Task The_kit_counts_a_finding_below_the_visitors_gate_without_saying_what_it_is()
    {
        HealthReport report = await ReportAsync(new PostgresOptions());

        report.Findings.Select(static x => x.Finding.Code).Should().Equal("X01");
        report.WithheldCount.Should().Be(1);

        HealthCheckStatus below = report.Checks.Single(static x => x.Code == "Y02");
        below.FindingsWithheld.Should().BeTrue();
        below.BelowGate.Should().NotBeNull();
        below.Statements.Should().BeEmpty();
    }

    [Fact]
    public async Task With_no_mask_registered_the_kit_shows_neither_a_statement_nor_the_servers_words()
    {
        PostgresOptions options = new();
        options.Capabilities.ViewDatabaseActivity = true;

        HealthReport report = await ReportAsync(options);

        HealthReportFinding statement = report.Findings.Single(static x => x.Finding.Code == "Y02");
        statement.Evidence.Should().ContainSingle().Which.Value.Should().Be(HealthEvidence.StatementPending);
        statement.Evidence.Should().NotContain(static x => x.Value.Contains("hunter2", StringComparison.Ordinal));

        string problem = report.Checks.Single(static x => x.Code == "X02").Problem!;
        problem.Should().EndWith(HealthService.UnmaskedServerWords);
        problem.Should().NotContain("schema another");
    }

    [Fact]
    public async Task A_module_that_calls_AddDatabaseHealth_with_no_mask_actions_or_contributors_shows_the_page_and_badges_a_sweep()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Host.UseDefaultServiceProvider(static options =>
        {
            options.ValidateOnBuild = true;
            options.ValidateScopes = true;
        });
        builder.Services.AddDataStudio();
        builder.Services.AddAuthorization();
        builder.Services.AddScoped<AuthenticationStateProvider>(static _ => new TestAuthenticationStateProvider());

        // The module: its own settings, source, engine and visitor half, then the kit's two calls.
        IStudioSettings settings = PostgresSettings.Of(new PostgresOptions());
        builder.Services.AddSingleton(PostgresDescriptor.Instance);
        builder.Services.AddSingleton<IDatabaseSettings>(settings);
        builder.Services.AddSingleton<IHealthSettings>(settings);
        builder.Services.AddSingleton<IStudioSourceProvider>(new FakeProvider());
        builder.Services.AddSingleton<IHealthEngine>(new FakeEngine());
        builder.Services.AddSingleton<IHealthVisitorModule>(new FakeVisitorModule());
        DatabaseKitRegistration.AddDatabaseKit(builder.Services);
        DatabaseKitRegistration.AddDatabaseHealth(builder.Services, "DataStudio.Tests.Modules.MuteKeys");

        await using WebApplication app = builder.Build();
        await using AsyncServiceScope circuit = app.Services.CreateAsyncScope();
        circuit.ServiceProvider.GetRequiredService<IHealthActionService>().Should().BeOfType<NoHealthActions>();

        // The page body over that container, with bUnit for the browser.
        await using BunitContext context = new();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddFallbackServiceProvider(circuit.ServiceProvider);

        IRenderedComponent<HealthReportView> page = context.Render<HealthReportView>(parameters => parameters
            .Add(static x => x.Route, "fake/health")
            .Add(static x => x.AboutKey, "health")
            .Add(static x => x.RememberKey, "fake-checked")
            .Add(static x => x.PickInTheHeader, "a fake database")
            .Add(static x => x.About, "<p>What is always so.</p>")
            .Add(static x => x.ReportAbout, static report => "<p>What this report adds.</p>"));

        page.WaitForAssertion(() => page.Markup.Should().Contain("Something").And.Contain("A thing to find"));

        // Each part of the About is drawn once: the first is not repeated for the report on screen.
        string about = page.Find(".ms-about").TextContent;
        about.Split("What is always so.").Should().HaveCount(2);
        about.Split("What this report adds.").Should().HaveCount(2);
        about.IndexOf("What is always so.", StringComparison.Ordinal).Should().BeLessThan(about.IndexOf("Checked ", StringComparison.Ordinal));
        about.IndexOf("What this report adds.", StringComparison.Ordinal).Should().BeGreaterThan(about.IndexOf("Checked ", StringComparison.Ordinal));

        IStudioModuleRail rail = circuit.ServiceProvider.GetServices<IStudioModuleRail>().Should().ContainSingle().Which;
        IReadOnlyDictionary<string, StudioNavBadge>? badges = await rail.ReadBadgesAsync(Token);

        badges.Should().ContainKey(StudioNavBadgeKeys.Health).WhoseValue.Text.Should().Be("1");
    }

    private static HealthSweeper Sweeper(FakeEngine engine, IHealthSettings? settings = null) =>
        new(
            engine,
            new HealthHistory(),
            new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            settings ?? PostgresSettings.Of(new PostgresOptions()),
            new StudioLogThrottle(),
            NullLoggerFactory.Instance);

    private static ResolvedSource Resolved() =>
        new(new StudioScope("app", "one", null), FakeProvider.Registration, new FakeDatabase());

    private static async Task<HealthReport> ReportAsync(PostgresOptions options)
    {
        IStudioSettings settings = PostgresSettings.Of(options);
        FakeEngine engine = new();
        FakeProvider provider = new();
        StudioAuthorization authorization = new(
            settings,
            PostgresDescriptor.Instance,
            new TestSourceAuthorizationService(),
            new TestAuthenticationStateProvider(),
            NullLogger<StudioAuthorization>.Instance);

        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        HealthService health = new(
            settings,
            settings,
            new StudioSourceResolver(provider, authorization, PostgresDescriptor.Instance, settings),
            provider,
            authorization,
            new StudioCapabilityGuard(settings),
            new HealthSweepCache(Sweeper(engine, settings), settings),
            engine,
            new HealthHistory(),
            new HealthMutes(new HealthMuteKeys(null, "DataStudio.Tests.Modules.MuteKeys")),
            new FakeVisitorModule(),
            services,
            NullLoggerFactory.Instance);

        return await health.GetReportAsync(new StudioScope("app", "one", null), HealthReportRequest.Regular, Token);
    }

    // The second module: two areas of its own letters.
    private static readonly HealthAreaInfo Pages = new('X', "Pages", "pages.md", 0) { DocsRoot = "https://example.invalid/health/" };

    private static readonly HealthAreaInfo Journals = new('Y', "Journals", "journals.md", 1) { DocsRoot = "https://example.invalid/health/" };

    private static readonly HealthAreaTable Areas = new(Pages, Journals);

    private sealed class FakeRegistry() : HealthRegistry(
        Areas,
        [(typeof(FoundCheck), null), (typeof(RefusedCheck), null), (typeof(BrokenCheck), null), (typeof(ActivityCheck), null)],
        NoStudioRuntime.Instance);

    private sealed class PagesCheckAttribute(string code, string title) : HealthCheckAttributeBase(code, HealthCostTier.Catalog, title)
    {
        public override HealthAreaInfo AreaInfo => Pages;
    }

    private sealed class JournalsCheckAttribute(string code, string title) : HealthCheckAttributeBase(code, HealthCostTier.Catalog, title)
    {
        public override HealthAreaInfo AreaInfo => Journals;
    }

    private sealed record Nothing;

    private abstract class FakeCheck : HealthCheck<Nothing, FakeContext, FakeEvaluation>
    {
        public override Task<Nothing> GatherAsync(FakeContext context, CancellationToken cancellationToken) => Task.FromResult(new Nothing());

        public override HealthVerdict Evaluate(Nothing facts, FakeEvaluation evaluation) => HealthVerdict.Quiet();

        protected static HealthFinding Finding(string code, params HealthEvidence[] evidence) => new()
        {
            Code = code,
            Severity = HealthSeverity.Warning,
            Title = "Something",
            WhyItMatters = "It matters.",
            Evidence = evidence,
        };
    }

    [PagesCheck("X01", "A thing to find")]
    private sealed class FoundCheck : FakeCheck
    {
        public override HealthVerdict Evaluate(Nothing facts, FakeEvaluation evaluation) => HealthVerdict.Of(Finding("X01"));
    }

    [PagesCheck("X02", "A refused read")]
    private sealed class RefusedCheck : FakeCheck
    {
        public override Task<Nothing> GatherAsync(FakeContext context, CancellationToken cancellationToken) =>
            throw new FakeRefusedException();
    }

    [JournalsCheck("Y01", "A broken read")]
    private sealed class BrokenCheck : FakeCheck
    {
        public override Task<Nothing> GatherAsync(FakeContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("broken");
    }

    [JournalsCheck("Y02", "Somebody's statement", Gate = HealthGate.Activity)]
    private sealed class ActivityCheck : FakeCheck
    {
        public override HealthVerdict Evaluate(Nothing facts, FakeEvaluation evaluation) =>
            HealthVerdict.Of(Finding("Y02", HealthEvidence.StatementText("Statement", Statement, truncated: false)));
    }

    private sealed class FakeRefusedException : Exception;

    private sealed class FakeContext(HealthEngineRequest request) : HealthCheckContextBase(
        request.Source,
        PostgresSettings.Of(new PostgresOptions()),
        request.StudioRuntime,
        request.Services,
        NoHealthStatements.Instance,
        request.Now,
        request.Memo,
        request.SweepToken);

    private sealed record FakeEvaluation(DateTimeOffset At, HealthHistoryView Samples)
        : HealthEvaluationBase(At, NoStudioRuntime.Instance, Samples);

    private sealed class FakeEngine : IHealthEngine
    {
        public List<HealthGate> Gates { get; } = [];

        public int Disposed { get; private set; }

        public HealthRegistry Registry { get; } = new FakeRegistry();

        public string SweeperLogCategory => "DataStudio.Tests.Modules.HealthSweeper";

        public IHealthEngineSweep BeginSweep(HealthEngineRequest request) => new Sweep(this, request);

        private sealed class Sweep(FakeEngine engine, HealthEngineRequest request) : IHealthEngineSweep
        {
            public HealthCheckContextBase CreateContext() => new FakeContext(request);

            public HealthEvaluationBase CreateEvaluation(HealthGate gate, HealthHistoryView history)
            {
                engine.Gates.Add(gate);
                return new FakeEvaluation(request.Now, history);
            }

            public (HealthCheckOutcome Outcome, HealthCheckProblem Problem)? Classify(Exception exception, bool budgetExpired) =>
                exception is FakeRefusedException
                    ? (HealthCheckOutcome.Unavailable,
                        new HealthCheckProblem(
                            "The fake database refused the read.",
                            "42501",
                            "permission denied for schema another",
                            UnavailableReason: HealthUnavailableReason.HostChoice))
                    : null;

            public bool IsConnectionFailure(Exception exception) => false;

            public ValueTask DisposeAsync()
            {
                engine.Disposed++;
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class FakeVisitorModule : IHealthVisitorModule
    {
        public string LogCategory => "DataStudio.Tests.Modules.HealthService";

        public string BadgeLogCategory => "DataStudio.Tests.Modules.Badges";

        public string DatabaseGateReason => "needs the fake database's permission";
    }

    private sealed class FakeDatabase : IStudioDatabase
    {
        public string Identity => "one";

        public string Name => "one";

        public string Server => "localhost";

        public DbDataSource? DataSource => null;

        public DbConnection CreateConnection(StudioConnectionUsage usage) => throw new NotSupportedException("Never opened.");
    }

    private sealed class FakeProvider : IStudioSourceProvider, IStudioSource
    {
        public static StudioSourceRegistration Registration { get; } = new("app", "App", StudioSourceKind.HostProvider);

        private readonly FakeDatabase database = new();

        StudioSourceRegistration IStudioSource.Registration => Registration;

        public StudioDatabaseCardinality Cardinality => StudioDatabaseCardinality.Single;

        public bool ShowsTenantSelector => false;

        public long Generation => 0;

        public IReadOnlyList<StudioSourceRegistration> Registrations() => [Registration];

        public StudioSourceRegistration? Find(string? key) =>
            string.Equals(key, Registration.Key, StringComparison.OrdinalIgnoreCase) ? Registration : null;

        public StoreAvailability TryResolve(StudioSourceRegistration registration, [NotNullWhen(true)] out IStudioSource? source)
        {
            source = this;
            return StoreAvailability.Available;
        }

        public void Invalidate()
        {
        }

        public IAsyncEnumerable<StudioListedDatabase> ListUnattendedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<StudioUnattendedResolution> ResolveUnattendedAsync(string sourceKey, string databaseId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<IStudioDatabase>> DatabasesAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<IStudioDatabase>>([database]);

        public ValueTask<TenantList> DiscoverTenantsAsync(IStudioDatabase target, IReadOnlyList<IStudioDatabase> all, CancellationToken cancellationToken) =>
            ValueTask.FromResult(TenantList.Unavailable);

        public ValueTask<ResolvedSource> CompleteAsync(
            StudioScope scope,
            IStudioDatabase target,
            IReadOnlyList<IStudioDatabase> all,
            CancellationToken cancellationToken) => ValueTask.FromResult(new ResolvedSource(scope, Registration, target));
    }
}
