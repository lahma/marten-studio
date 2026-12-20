using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Marten;

using Microsoft.Extensions.Hosting;

using Wolverine.Marten;
using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// The Message stores page's "Oldest outgoing" on a real PostgreSQL, the outbox rows put there through Wolverine's own outbox: Wolverine's <c>PostgresqlMessageStore</c> fills
/// <c>PersistedCounts.OldestOutgoing</c> when <c>Durability.OutboxStaleTime</c> is set (it is by default since 7.0), including a store Marten integrates with and an <c>OutboxStaleTime</c> of ten minutes, and the module shows it
/// as an age; where Wolverine reports none the cell says "none" for an empty outbox and "not reported" for one that holds messages. The module loses nothing between Wolverine's counts and the page.
/// </summary>
public class OldestOutgoingLiveTests(WolverineFixture fixture)
{
    private static string OldestCell(string[] row) => row[5];

    [WolverineFact]
    public async Task A_Marten_integrated_store_with_an_outbox_stale_time_and_rows_in_the_outbox_shows_the_age_of_the_oldest_and_the_module_loses_nothing()
    {
        string connection = await fixture.CreateDatabaseAsync("wm_oldest_marten", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options =>
        {
            options.Durability.MessageStorageSchemaName = "wolverine";
            options.Durability.OutboxStaleTime = TimeSpan.FromMinutes(10);
            options.Services.AddMarten(marten =>
            {
                marten.Connection(connection);
                marten.DatabaseSchemaName = "wm_oldest_app";
            }).IntegrateWithWolverine();
        });

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;

            // Wolverine's own answer first: the module reports exactly it.
            global::Wolverine.Logging.PersistedCounts empty = await store.MessageStore.Admin.FetchCountsAsync();
            empty.Outgoing.Should().Be(0);
            empty.OldestOutgoing.Should().BeNull("an empty outbox has no oldest message");

            await LiveWolverine.SeedAsync(store.MessageStore, new SeededCounts(0, 0, Outgoing: 3, 0, 0));
            await WolverineFixture.ExecuteAsync(connection, "update wolverine.wolverine_outgoing_envelopes set \"timestamp\" = now() - interval '150 seconds' where id = (select id from wolverine.wolverine_outgoing_envelopes limit 1)", TestContext.Current.CancellationToken);

            global::Wolverine.Logging.PersistedCounts counts = await store.MessageStore.Admin.FetchCountsAsync();
            counts.Outgoing.Should().Be(3);
            counts.OldestOutgoing.Should().NotBeNull("Wolverine fills it when the outbox stale time is set");
            counts.OldestOutgoing!.Value.Should().BeCloseTo(DateTimeOffset.UtcNow.AddSeconds(-150), TimeSpan.FromSeconds(30));

            using WolverineShellContext context = LiveWolverine.Context(host);
            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(context);

            LiveWolverine.Row(page, 0).Should().Equal("main", "wm_oldest_marten/wolverine", "0", "0", "3", "2m ago", "0", "0");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [WolverineFact]
    public async Task With_no_outbox_stale_time_Wolverine_reports_no_oldest_and_the_cell_says_none_for_an_empty_outbox_and_not_reported_with_its_reason_for_one_with_messages()
    {
        string connection = await fixture.CreateDatabaseAsync("wm_oldest_off", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options =>
        {
            options.PersistMessagesWithPostgresql(connection, "wolverine");
            options.Durability.OutboxStaleTime = null;
        });

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            using WolverineShellContext context = LiveWolverine.Context(host);

            OldestCell(LiveWolverine.Row(LiveWolverine.RenderPage(context), 0)).Should().Be("none");

            await LiveWolverine.SeedAsync(store.MessageStore, new SeededCounts(0, 0, Outgoing: 2, 0, 0));
            (await store.MessageStore.Admin.FetchCountsAsync()).OldestOutgoing.Should().BeNull("Wolverine measures it only while OutboxStaleTime is set");

            // The studio's own reading is shared for a refresh interval: a second container reads afresh.
            using WolverineShellContext second = LiveWolverine.Context(host);
            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(second);

            OldestCell(LiveWolverine.Row(page, 0)).Should().Be("not reported");
            page.Find("table.ms-table tbody tr td:nth-child(6) .ms-hint [role=note]").TextContent.Should().Contain("Durability.OutboxStaleTime").And.Contain("could not read the time it stored");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
