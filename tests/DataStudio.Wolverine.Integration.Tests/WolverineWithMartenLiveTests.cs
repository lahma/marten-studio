using System.Net;

using Bunit;

using DataStudio.Marten.Tests.Support;
using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using JasperFx.CodeGeneration;
using JasperFx.Resources;

using Marten;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;

using Wolverine;
using Wolverine.Marten;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>An ancillary Marten store of the host, which Wolverine integrates with by its marker type.</summary>
public interface IWm4Ancillary : IDocumentStore;

/// <summary>
/// Host (d): Marten with <c>IntegrateWithWolverine()</c>, conjoined tenancy, and an ancillary Marten store integrated with Wolverine. The catalog lists the main store and the ancillary one, the ancillary entry's
/// <c>IMessageStore</c> is the very instance Wolverine routes to, and a host with <c>AddDataStudio().AddMarten().AddWolverine()</c> composes and serves the Message stores page with both modules on the rail.
/// </summary>
public class WolverineWithMartenLiveTests(WolverineFixture fixture)
{
    private static void Configure(WolverineOptions options, string main, string ancillary, string schema)
    {
        options.Durability.MessageStorageSchemaName = "wolverine";

        options.Services.AddMarten(marten =>
        {
            marten.Connection(main);
            marten.DatabaseSchemaName = schema;
            marten.Policies.AllDocumentsAreMultiTenanted();
        }).IntegrateWithWolverine();

        options.Services.AddMartenStore<IWm4Ancillary>(marten => marten.Connection(ancillary)).IntegrateWithWolverine();
    }

    [WolverineFact]
    public async Task The_catalog_lists_the_main_store_and_the_ancillary_one_and_the_ancillary_entry_is_the_instance_Wolverine_routes_to()
    {
        string main = await fixture.CreateDatabaseAsync("wm4_marten_main", TestContext.Current.CancellationToken);
        string ancillary = await fixture.CreateDatabaseAsync("wm4_marten_ancillary", TestContext.Current.CancellationToken);

        using IHost host = await LiveWolverine.StartAsync(options => Configure(options, main, ancillary, "wm4_app"));

        try
        {
            WolverineStoreList list = LiveWolverine.Stores(host);

            list.Stores.Select(static x => (WolverineDisplay.StoreName(x.Store), x.Kind)).Should().Equal(
                ("wm4_marten_main/wolverine", WolverineStoreKind.Main),
                ("wm4_marten_ancillary/wolverine", WolverineStoreKind.Ancillary));

            global::Wolverine.Persistence.Durability.IMessageStore routed = LiveWolverine.Runtime(host).FindAncillaryStoreForMarkerType(typeof(IWm4Ancillary));
            WolverineStoreEntry ancillaryEntry = list.Stores[1];

            ancillaryEntry.MessageStore.Should().BeSameAs(routed, "the module lists the store Wolverine itself routes the marker type to, never a copy of it");

            await LiveWolverine.SeedAsync(ancillaryEntry.MessageStore, new SeededCounts(Incoming: 1, Scheduled: 0, Outgoing: 0, Handled: 0, DeadLetters: 2));

            using WolverineShellContext context = LiveWolverine.Context(host);
            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(context);

            LiveWolverine.Row(page, 1).Should().Equal("ancillary", "wm4_marten_ancillary/wolverine", "1", "0", "0", "none", "2", "0");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task A_host_with_the_Marten_module_and_the_Wolverine_module_serves_the_page_with_both_on_the_rail()
    {
        string main = await fixture.CreateDatabaseAsync("wm4_compose_main", TestContext.Current.CancellationToken);
        string ancillary = await fixture.CreateDatabaseAsync("wm4_compose_ancillary", TestContext.Current.CancellationToken);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Environment.WebRootFileProvider = new TestFileProvider(new Dictionary<string, byte[]>
        {
            ["_framework/blazor.web.js"] = "// blazor.web.js"u8.ToArray(),
            ["_content/DataStudio/css/studio.css"] = ":root { }"u8.ToArray(),
        });

        builder.Host.UseWolverine(options =>
        {
            options.ServiceName = "wm-4";
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
            options.Durability.Mode = DurabilityMode.Serverless;
            options.Discovery.DisableConventionalDiscovery();
            options.Services.AddResourceSetupOnStartup();
            Configure(options, main, ancillary, "wm4_compose");
        });

        builder.Services.AddDataStudio().AddMarten().AddWolverine();

        await using WebApplication app = builder.Build();
        app.MapDataStudio().AllowAnonymous();

        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            using HttpClient client = app.GetTestClient();
            using HttpResponseMessage response = await client.GetAsync("/studio/wolverine", TestContext.Current.CancellationToken);
            string html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            html.Should().Contain("Message stores", "the Wolverine page is served");

            // Both modules on the rail: the Marten module's entries and the Wolverine module's own section, whose entry links to the page (a link in the rail is relative to the studio's base).
            html.Should().Contain("href=\"marten?").And.Contain("href=\"marten/documents?");
            html.Should().Contain("<span class=\"ms-sidebar-section\">Wolverine</span>").And.Contain("href=\"wolverine\"");
            LiveWolverine.Stores(app).Stores.Should().HaveCount(2);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
