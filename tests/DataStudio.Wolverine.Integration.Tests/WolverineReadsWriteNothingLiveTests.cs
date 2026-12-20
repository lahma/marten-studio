
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using DataStudio.Wolverine.Components.Pages;

using Bunit;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Wolverine.Postgresql;

using TestContext = Xunit.TestContext;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>
/// Hard rule 18's live half (D57): on a real PostgreSQL, no read of the module writes a row of the message schema or creates an object. The rows of every <c>wolverine_*</c> table (each hashed, ordered) and every
/// object of every schema are snapshotted before and after the page renders and every read the module makes (the catalog, the scope, the counts with and without a tenant filter); the two are equal. The
/// allow-list (<c>WolverineCallAllowListTests</c>) is what the IL says; this is what the database says, and it sees a read the list misses.
/// </summary>
public class WolverineReadsWriteNothingLiveTests(WolverineFixture fixture)
{
    private const string Database = "wm4_nothing";

    [WolverineFact]
    public async Task The_page_and_every_read_of_the_module_leave_every_row_and_every_object_as_they_were()
    {
        string connection = await fixture.CreateDatabaseAsync(Database, TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;

            // Owned by a node, so that a read that released ownership would change a row; and every status the counts cover.
            await LiveWolverine.SeedAsync(store.MessageStore, new SeededCounts(Incoming: 3, Scheduled: 2, Outgoing: 2, Handled: 1, DeadLetters: 2), ownerId: 123);
            Guid deadLetter = await LiveWolverine.SeedDeadLetterAsync(store.MessageStore, "Seeded.Read", new InvalidOperationException("read"), tenant: "red", authorization: "Bearer x");

            string before = await LiveWolverine.SnapshotAsync(connection, "wolverine");

            before.Should().Contain("wolverine_incoming_envelopes").And.Contain("wolverine_dead_letters");

            using WolverineShellContext context = LiveWolverine.Context(host);

            // The page, with and without a tenant filter and with the store named, then what it reads, one by one.
            LiveWolverine.RenderPage(context).Dispose();
            LiveWolverine.RenderPage(context, "studio/wolverine?mtenant=red").Dispose();
            LiveWolverine.RenderPage(context, "studio/wolverine?mstore=" + Uri.EscapeDataString(store.Store)).Dispose();

            // The Dead letter queue and one dead letter (WM-5): the list, every filter, every grouping, the pages and the detail, and the dead letter that is refused or missing.
            LiveWolverine.RenderQueue(context).Dispose();
            LiveWolverine.RenderQueue(context, "?type=Seeded.Read&exception=System.InvalidOperationException&error=read&endpoint=local%3A%2F%2Fx&replayable=no&archived=any&page=2").Dispose();
            LiveWolverine.RenderQueue(context, "?from=2020-01-01T00%3A00&to=2099-01-01T00%3A00&failure=nope").Dispose();

            foreach (string group in new[] { "type", "exception", "endpoint", "failure" })
            {
                LiveWolverine.RenderQueue(context, "?group=" + group).Dispose();
            }

            LiveWolverine.RenderDeadLetter(context, deadLetter).Dispose();
            LiveWolverine.RenderDeadLetter(context, Guid.NewGuid()).Dispose();

            // Stuck messages and Scheduled messages (WM-7): every finding, the lists with their filters, the grouping and the due count. Rows owned by a node, so that a read that claimed, restarted, reassigned or released one
            // would change a row, and the stuck and scheduled ones among them.
            LiveWolverine.RenderStuck(context).Dispose();
            LiveWolverine.RenderScheduled(context).Dispose();
            LiveWolverine.RenderScheduled(context, "?from=2020-01-01T00%3A00Z&to=2099-01-01T00%3A00Z&page=2").Dispose();
            LiveWolverine.RenderScheduled(context, "?group=type").Dispose();

            // Nodes and agents and Message handlers (WM-8): the host keeps no node (Serverless), so a node, its leader assignment, a restriction and a record are put in the node tables by hand, and the page is read as a
            // Balanced application's is. Each of the two reads of the node persistence and the handler configuration changes nothing: a node that was claimed, locked, marked or ejected would be a different row.
            (await LiveWolverine.SnapshotAsync(connection, "wolverine")).Should().Be(before, "every read so far changed nothing");

            await SeedNodeTablesAsync(connection);
            string seeded = await LiveWolverine.SnapshotAsync(connection, "wolverine");

            using WolverineShellContext balanced = new(
                LiveWolverine.PartsOf(host),
                null,
                services => services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(new WolverineDurabilitySettings(null, null, true, null, TimeSpan.FromMinutes(1), "Balanced")))));
            balanced.Navigate("studio/wolverine/nodes");
            var nodesPage = balanced.Render<WolverineNodes>();
            nodesPage.WaitForAssertion(() => nodesPage.FindAll("[data-ms-main] table.ms-table tbody tr").Should().ContainSingle("the seeded node is read"));
            nodesPage.Find("[data-ms-main] tbody tr").TextContent.Should().Contain("seeded").And.Contain("leader");
            nodesPage.FindAll("details.ms-collapsible tbody tr").Should().HaveCount(2, "the seeded restriction and the seeded record");

            balanced.Services.GetRequiredService<WolverineHandlersService>().Read(new WolverineHandlersFilter()).Should().NotBeNull();

            // This node's sending agents and listeners (3.1.2, issue #267), read from the started runtime: plain getters of agents the node already holds, which start, pause and latch nothing and touch no store.
            WolverineAgentsSnapshot agents = new WolverineRuntimeAgentParts(host.Services).Read();
            agents.ListenersNotAccepting.Should().Be(0);

            (await LiveWolverine.SnapshotAsync(connection, "wolverine")).Should().Be(seeded, "reading the nodes, their agents, the restrictions and the records changes no row");

            WolverineState state = context.Services.GetRequiredService<WolverineState>();
            await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);
            await state.ReloadAsync(TestContext.Current.CancellationToken);
            await state.SetTenantAsync("red");
            await state.SetTenantAsync(null);

            WolverineStoresService stores = context.Services.GetRequiredService<WolverineStoresService>();
            (await stores.ReadAsync(state.AvailableStores, null, TestContext.Current.CancellationToken)).Should().ContainSingle().Which.Counts.Should().NotBeNull();
            await stores.ReadAsync(state.AvailableStores, "red", TestContext.Current.CancellationToken);

            LiveWolverine.Stores(host).Stores.Should().ContainSingle();

            string after = await LiveWolverine.SnapshotAsync(connection, "wolverine");

            after.Should().Be(seeded, "a read of the module changes no row of the message schema and creates no object");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    private static Task SeedNodeTablesAsync(string connection) => WolverineFixture.ExecuteAsync(
        connection,
        """
        insert into wolverine.wolverine_nodes (id, uri, description, started, health_check, version, capabilities)
            values ('11111111-2222-3333-4444-555555555555', 'tcp://localhost:5000', 'seeded', now(), now(), '1.0.0.0', array['wolverine://leader']);
        insert into wolverine.wolverine_node_assignments (id, node_id, started)
            values ('wolverine://leader', '11111111-2222-3333-4444-555555555555', now());
        insert into wolverine.wolverine_agent_restrictions (id, uri, type, node)
            values ('66666666-2222-3333-4444-555555555555', 'event-subscriptions://marten/main/orders', 'Paused', 0);
        insert into wolverine.wolverine_node_records (node_number, event_name, timestamp, description)
            values (1, 'NodeStarted', now(), 'seeded');
        """,
        TestContext.Current.CancellationToken);

    [WolverineFact]
    public async Task The_snapshot_sees_a_write_and_an_object_that_is_created_so_the_proof_above_is_not_vacuous()
    {
        string connection = await fixture.CreateDatabaseAsync(Database + "_control", TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreEntry store = LiveWolverine.Stores(host).Stores.Should().ContainSingle().Which;
            string before = await LiveWolverine.SnapshotAsync(connection, "wolverine");

            await LiveWolverine.SeedAsync(store.MessageStore, new SeededCounts(1, 0, 0, 0, 0));
            string afterRow = await LiveWolverine.SnapshotAsync(connection, "wolverine");

            await WolverineFixture.ExecuteAsync(connection, "create table wolverine.created_by_a_read (id int)", TestContext.Current.CancellationToken);
            string afterObject = await LiveWolverine.SnapshotAsync(connection, "wolverine");

            // pg_class does not list a function: only the snapshot's pg_proc part sees this one.
            await WolverineFixture.ExecuteAsync(connection, "create function wolverine.created_by_a_read() returns int language sql as 'select 1'", TestContext.Current.CancellationToken);
            string afterFunction = await LiveWolverine.SnapshotAsync(connection, "wolverine");

            await WolverineFixture.ExecuteAsync(connection, "create or replace function wolverine.created_by_a_read() returns int language sql as 'select 2'", TestContext.Current.CancellationToken);
            string afterReplaced = await LiveWolverine.SnapshotAsync(connection, "wolverine");

            afterRow.Should().NotBe(before, "a row written is a different snapshot");
            afterObject.Should().NotBe(afterRow, "an object created is a different snapshot");
            afterFunction.Should().NotBe(afterObject, "a function created is a different snapshot");
            afterReplaced.Should().NotBe(afterFunction, "a function whose body was replaced is a different snapshot");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
