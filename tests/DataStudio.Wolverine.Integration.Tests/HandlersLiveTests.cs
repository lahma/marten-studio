using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using JasperFx.CodeGeneration;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine;
using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>Message handlers on a real Wolverine and a real PostgreSQL (D57): the page lists the chains and endpoints of a host with handlers, and says what Wolverine searched when a host has none.</summary>
public class HandlersLiveTests(WolverineFixture fixture)
{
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
            await page.Find("details.ms-collapsible input[type=checkbox]").ChangeAsync(true);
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

    private static IRenderedComponent<WolverineHandlers> RenderHandlers(WolverineShellContext context)
    {
        context.Navigate("studio/wolverine/handlers");
        IRenderedComponent<WolverineHandlers> page = context.Render<WolverineHandlers>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }
}
