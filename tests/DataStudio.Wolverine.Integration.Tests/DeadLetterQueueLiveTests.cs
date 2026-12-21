using Bunit;

using DataStudio.Services;
using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Marten;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine.Marten;
using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// The Dead letter queue and one dead letter on a real PostgreSQL (D57), the dead letters put there through Wolverine's own inbox: the list, each filter and the grouping return what was seeded, the detail draws the
/// JSON body and masks a credential header, and on a store its tenants share (host (d), Marten with conjoined tenancy) a tenant-only visitor is given the whole-store sentence in place of every row and opens a dead letter
/// of its own tenant by id and not another's.
/// </summary>
public class DeadLetterQueueLiveTests(WolverineFixture fixture)
{
    private const string WholeStore = "These dead letters are the whole store's, which its tenants share. Reading them needs access to the whole store and no tenant filter.";

    private static string[] Types(IRenderedComponent<WolverineDeadLetters> page) =>
        [.. page.FindAll("table.ms-table tbody tr").Select(static x => x.QuerySelectorAll("td")[1].GetAttribute("title")!)];

    [WolverineFact]
    public async Task The_list_each_filter_and_the_grouping_return_what_was_seeded_and_the_detail_shows_the_json_body_and_masks_the_credential()
    {
        string connection = await fixture.CreateDatabaseAsync("wm5_single", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            Guid first = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Orders.PlaceOrder", new InvalidOperationException("boom orders"), body: "{\"orderId\":42}", authorization: "Bearer top-secret-token");
            await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Orders.PlaceOrder", new ArgumentException("bad orders"));
            await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Billing.Charge", new InvalidOperationException("boom billing"));
            await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Billing.Charge", new TimeoutException("slow billing"));

            using WolverineShellContext context = LiveWolverine.Context(host);

            var all = LiveWolverine.RenderQueue(context);
            all.FindAll("table.ms-table tbody tr").Should().HaveCount(4);
            all.Find(".ms-fact-line").TextContent.Should().Contain("4 dead letters");
            all.FindAll("form label").Select(static x => x.TextContent).Should().Contain(["Exception message contains", "Archived"], "PostgreSQL's store reports every capability");

            Types(LiveWolverine.RenderQueue(context, "?type=Seeded.Orders.PlaceOrder")).Should().Equal("Seeded.Orders.PlaceOrder", "Seeded.Orders.PlaceOrder");
            LiveWolverine.RenderQueue(context, "?exception=" + Uri.EscapeDataString("System.InvalidOperationException")).FindAll("table.ms-table tbody tr").Should().HaveCount(2);

            // The short names the list shows are looked up (#258): each is replaced by the one full name it ends, in the address and the box, and the list is read with it.
            var shortType = LiveWolverine.RenderQueue(context, "?type=PlaceOrder");
            shortType.WaitForAssertion(() => shortType.FindAll("table.ms-table tbody tr").Should().HaveCount(2));
            context.CurrentUri.Should().Contain("type=Seeded.Orders.PlaceOrder");
            shortType.Find("#ms-wdl-type").GetAttribute("value").Should().Be("Seeded.Orders.PlaceOrder");

            var shortException = LiveWolverine.RenderQueue(context, "?exception=InvalidOperationException");
            shortException.WaitForAssertion(() => shortException.FindAll("table.ms-table tbody tr").Should().HaveCount(2));
            context.CurrentUri.Should().Contain("exception=System.InvalidOperationException");

            // A name that ends no key leaves the plain empty state.
            LiveWolverine.RenderQueue(context, "?type=Nothing").Find("[data-ms-main]").TextContent.Should().Contain("No dead letter matches these filters.").And.NotContain("Did you mean");
            LiveWolverine.RenderQueue(context, "?error=billing").FindAll("table.ms-table tbody tr").Should().HaveCount(2);
            LiveWolverine.RenderQueue(context, "?replayable=yes").Find("[data-ms-main]").TextContent.Should().Contain("No dead letters match");
            LiveWolverine.RenderQueue(context, "?replayable=no").FindAll("table.ms-table tbody tr").Should().HaveCount(4);
            LiveWolverine.RenderQueue(context, "?from=" + DateTimeOffset.UtcNow.AddDays(-1).ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture)).FindAll("table.ms-table tbody tr").Should().HaveCount(4);
            LiveWolverine.RenderQueue(context, "?from=" + DateTimeOffset.UtcNow.AddDays(1).ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture)).Find("[data-ms-main]").TextContent.Should().Contain("No dead letters match");

            var byType = LiveWolverine.RenderQueue(context, "?group=type");
            byType.FindAll("table.ms-table tbody tr").Select(static x => string.Join('|', x.QuerySelectorAll("td").Take(2).Select(static y => y.TextContent.Trim()))).Should().BeEquivalentTo("Charge|2", "PlaceOrder|2");
            LiveWolverine.RenderQueue(context, "?group=exception").FindAll("table.ms-table tbody tr").Should().HaveCount(3);
            LiveWolverine.RenderQueue(context, "?group=endpoint").FindAll("table.ms-table tbody tr").Should().NotBeEmpty();
            LiveWolverine.RenderQueue(context, "?group=failure").FindAll("table.ms-table tbody tr").Should().NotBeEmpty();

            var detail = LiveWolverine.RenderDeadLetter(context, first);
            detail.Find(".ms-page-head nav.ms-breadcrumb").TextContent.Should().Contain("PlaceOrder");
            detail.Markup.Should().Contain("orderId").And.NotContain("top-secret-token");
            detail.FindAll("aside table tbody tr").Select(static x => string.Join('|', x.QuerySelectorAll("td").Select(static y => y.TextContent.Trim()))).Should().Contain("Authorization|masked");
            context.Services.GetRequiredService<StudioActionLogService>().GetLatest().Should().Contain(static x => x.Action == "OpenDeadLetter" && x.Outcome == StudioActionOutcome.Succeeded);
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task On_a_store_its_tenants_share_a_tenant_only_visitor_sees_no_row_count_or_group_key_and_opens_a_dead_letter_of_its_own_tenant_by_id_and_not_another()
    {
        string main = await fixture.CreateDatabaseAsync("wm5_marten_main", TestContext.Current.CancellationToken);

        using IHost host = await LiveWolverine.StartAsync(options =>
        {
            options.Durability.MessageStorageSchemaName = "wolverine";
            options.Services.AddMarten(marten =>
            {
                marten.Connection(main);
                marten.DatabaseSchemaName = "wm5_app";
                marten.Policies.AllDocumentsAreMultiTenanted();
            }).IntegrateWithWolverine();
        });

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            store.ExclusiveTenant.Should().BeNull("a conjoined store holds every tenant's messages");
            Guid mine = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Mine", new InvalidOperationException("mine"), tenant: "t1");
            Guid theirs = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Theirs", new InvalidOperationException("theirs"), tenant: "t2");

            // The whole store sees both, each with its tenant (the column before the endpoint), and, while a tenant is chosen, the line that says the list is every tenant's: with none chosen the line changes nothing, so it is not drawn.
            using (WolverineShellContext whole = LiveWolverine.Context(host))
            {
                var page = LiveWolverine.RenderQueue(whole);
                page.FindAll("table.ms-table tbody tr").Should().HaveCount(2);
                page.FindAll(".ms-wdl-shared").Should().BeEmpty();
                page.FindAll("table.ms-table tbody tr").Select(static x => x.QuerySelectorAll("td")[3].TextContent.Trim()).Should().BeEquivalentTo("t1", "t2");
            }

            using (WolverineShellContext chosen = LiveWolverine.Context(host))
            {
                var page = LiveWolverine.RenderQueue(chosen, "?mtenant=t1");
                page.FindAll("table.ms-table tbody tr").Should().HaveCount(2);
                page.FindAll(".ms-wdl-shared").Should().ContainSingle();
            }

            using WolverineShellContext tenant = LiveWolverine.Context(host, static o => o.StoreAuthorizationPolicy = "stores");
            tenant.Authorization.Allow(resource => resource.Store == store.Store && resource.TenantId == "t1");
            string address = "&mstore=" + Uri.EscapeDataString(store.Store) + "&mtenant=t1";

            var queue = LiveWolverine.RenderQueue(tenant, "?" + address.TrimStart('&'));
            queue.Find("[data-ms-main]").TextContent.Trim().Should().Be(WholeStore);
            queue.FindAll("table, .ms-fact-line").Should().BeEmpty();
            queue.Markup.Should().NotContain("Seeded.");
            LiveWolverine.RenderQueue(tenant, "?group=type" + address).Markup.Should().NotContain("Seeded.", "no group key of a shared store");

            LiveWolverine.RenderDeadLetter(tenant, mine, address).Find(".ms-page-head nav.ms-breadcrumb").TextContent.Should().Contain("Mine");
            LiveWolverine.RenderDeadLetter(tenant, theirs, address).Markup.Should().NotContain("Theirs").And.Contain("That dead letter was not found.");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
