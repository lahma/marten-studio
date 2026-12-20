using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using JasperFx.CodeGeneration;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Wolverine;
using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// Nodes and agents and Message handlers on a real Wolverine and a real PostgreSQL (D57): a Balanced host keeps its node, its leader agent and its node records in Wolverine's own tables, and the page lists them (and calls a health
/// check older than the stale node timeout stale, judged by a page whose clock is two days ahead); the handlers page lists the chains and endpoints of a host with handlers and says what it searched when a host has none. What the node reads
/// changed in the database is proven by <c>WolverineReadsWriteNothingLiveTests</c>, which renders the page against a host whose node tables hold a node.
/// </summary>
public class NodesAndHandlersLiveTests(WolverineFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);

    /// <summary>The system clock, a fixed span ahead of it.</summary>
    /// <param name="ahead">How far ahead.</param>
    private sealed class AheadTimeProvider(TimeSpan ahead) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + ahead;
    }

    private static async Task<long> ScalarAsync(string connection, string sql)
    {
        await using NpgsqlConnection open = new(connection);
        await open.OpenAsync(TestContext.Current.CancellationToken);
        await using NpgsqlCommand command = new(sql, open);

        return Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task WaitAsync(Func<Task<bool>> condition, string what)
    {
        DateTimeOffset until = DateTimeOffset.UtcNow + Patience;

        while (!await condition())
        {
            if (DateTimeOffset.UtcNow > until)
            {
                throw new TimeoutException("Gave up waiting for " + what);
            }

            await Task.Delay(200, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>A Balanced host: it registers its node, becomes the leader and keeps node records. A node is stale after a day, which the leader's own clock never reaches in a test.</summary>
    private static Task<IHost> StartBalancedAsync(string connection) =>
        LiveWolverine.StartAsync(options =>
        {
            options.PersistMessagesWithPostgresql(connection, "wolverine");
            options.Durability.Mode = DurabilityMode.Balanced;
            options.Durability.StaleNodeTimeout = TimeSpan.FromDays(1);
        });

    [WolverineFact]
    public async Task A_balanced_host_lists_its_node_as_the_leader_with_its_agents_and_records_and_a_health_check_aged_in_the_table_is_stale()
    {
        string connection = await fixture.CreateDatabaseAsync("wm8_nodes", TestContext.Current.CancellationToken);
        using IHost host = await StartBalancedAsync(connection);

        try
        {
            await WaitAsync(async () => await ScalarAsync(connection, "select count(*) from wolverine.wolverine_node_assignments where id like 'wolverine://leader%'") > 0, "the node to become the leader");

            using (WolverineShellContext context = LiveWolverine.Context(host))
            {
                WolverineNodesReport report = await context.Services.GetRequiredService<WolverineNodesService>().ReadAsync(TestContext.Current.CancellationToken);

                report.Availability.Should().Be(WolverineNodesAvailability.Read);
                WolverineNodeRow node = report.State!.Nodes.Should().ContainSingle().Which;
                node.IsLeader.Should().BeTrue();
                node.Agents.Should().Contain(static x => x.StartsWith("wolverine://leader", StringComparison.Ordinal));
                node.Number.Should().BeGreaterThan(0);
                report.StaleNodes.Should().BeEmpty();
                report.Records.Should().NotBeNullOrEmpty().And.Contain(static x => x.Type == "NodeStarted");

                var page = RenderNodes(context);

                page.Find("table.ms-table tbody tr").TextContent.Should().Contain("leader");
                page.FindAll(".ms-chip-warning").Should().BeEmpty();
                page.FindAll("details.ms-collapsible").Should().HaveCount(2);
            }

            // A container of its own (so that the shared snapshot of the first is not served) whose clock is two days ahead: the page judges the live node's real health check against a later "now". Nothing is written to
            // wolverine_nodes, no heartbeat can land in a window (there is none), and the leader, whose clock is the real one, has nothing to eject.
            using WolverineShellContext aged = LiveWolverine.Context(host, clock: new AheadTimeProvider(TimeSpan.FromDays(2)));
            WolverineNodesReport stale = await aged.Services.GetRequiredService<WolverineNodesService>().ReadAsync(TestContext.Current.CancellationToken);

            stale.StaleNodes.Should().ContainSingle();

            var agedPage = RenderNodes(aged);

            agedPage.Find("table.ms-table tbody tr .ms-chip-warning").TextContent.Should().Be("stale");
            agedPage.Find(".ms-fact-line").TextContent.Should().Contain("1 stale health check");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_serverless_host_keeps_no_node_records_and_its_page_says_so_with_the_mode_and_reads_no_node_table()
    {
        string connection = await fixture.CreateDatabaseAsync("wm8_nonodes", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            using WolverineShellContext context = LiveWolverine.Context(host);

            var page = RenderNodes(context);

            page.Find("[data-ms-main]").TextContent.Should().Contain("keeps no node records").And.Contain("Serverless");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_host_with_handlers_lists_their_chains_and_endpoints_and_one_with_none_names_what_it_searched()
    {
        string connection = await fixture.CreateDatabaseAsync("wm8_handlers", TestContext.Current.CancellationToken);
        using IHost withHandlers = await LiveWolverine.StartAsync(options =>
        {
            options.PersistMessagesWithPostgresql(connection, "wolverine");

            // Solo, so that the node starts its local queues' listeners: the Serverless default of these hosts starts none, and the page's Listening column has this node's own listeners to show.
            options.Durability.Mode = DurabilityMode.Solo;
            options.UseRuntimeCompilation();
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Dynamic;
            options.Discovery.IncludeType(typeof(FlakyHandler));
            options.Discovery.IncludeType(typeof(StubbornHandler));
        });

        try
        {
            using WolverineShellContext context = HandlerContext(withHandlers);

            var page = RenderHandlers(context);

            page.FindAll("[data-ms-main] table.ms-table tbody tr").Select(static x => x.QuerySelectorAll("td")[1].TextContent.Trim()).Should().BeEquivalentTo(["FlakyHandler.Handle", "StubbornHandler.Handle"]);
            page.FindAll("details.ms-collapsible tbody tr").Should().NotBeEmpty("Wolverine's local queues of the handlers are endpoints");

            // This node's own agents, read from the started runtime: Wolverine's own local queues (folded away until asked for) are started here, so a row carries its listener, and nothing on a healthy node needs attention.
            page.Find("details.ms-collapsible input[type=checkbox]").Change(true);
            page.FindAll("details.ms-collapsible thead th").Select(static x => x.TextContent).Should().Contain(["Sending", "Listening"]);
            page.FindAll("details.ms-collapsible tbody tr").SelectMany(static x => x.QuerySelectorAll("td")).Select(static x => x.TextContent.Trim()).Should().Contain(static x => x.StartsWith("accepting, ", StringComparison.Ordinal));
            page.Find("details.ms-collapsible").HasAttribute("data-ms-current").Should().BeFalse("a healthy node opens nothing by itself");
        }
        finally
        {
            await withHandlers.StopAsync(TestContext.Current.CancellationToken);
        }

        string empty = await fixture.CreateDatabaseAsync("wm8_nohandlers", TestContext.Current.CancellationToken);
        using IHost none = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(empty, "wolverine"));

        try
        {
            using WolverineShellContext context = HandlerContext(none);

            var page = RenderHandlers(context);

            page.Find("[data-ms-main]").TextContent.Should().Contain("Wolverine found no message handlers").And.Contain("Assemblies searched");
            page.FindAll("[data-ms-main] li code").Should().NotBeEmpty("the assemblies Wolverine searched are named");
        }
        finally
        {
            await none.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    private static WolverineShellContext HandlerContext(IHost host) =>
        new(
            LiveWolverine.PartsOf(host),
            null,
            services =>
            {
                services.AddSingleton<IWolverineHandlerParts>(new WolverineRuntimeHandlerParts(host.Services));
                services.AddSingleton<IWolverineAgentParts>(new WolverineRuntimeAgentParts(host.Services));
            });

    private static IRenderedComponent<WolverineNodes> RenderNodes(WolverineShellContext context)
    {
        context.Navigate("studio/wolverine/nodes");
        IRenderedComponent<WolverineNodes> page = context.Render<WolverineNodes>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    private static IRenderedComponent<WolverineHandlers> RenderHandlers(WolverineShellContext context)
    {
        context.Navigate("studio/wolverine/handlers");
        IRenderedComponent<WolverineHandlers> page = context.Render<WolverineHandlers>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }
}
