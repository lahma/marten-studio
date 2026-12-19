using Bunit;
using TestContext = Xunit.TestContext;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Integration.Tests.Support;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.Hosting;

using Wolverine.Postgresql;

namespace DataStudio.Wolverine.Integration.Tests;

/// <summary>Host (a): Wolverine with <c>PersistMessagesWithPostgresql</c> alone, one database. The catalog lists one main store, and the page's counts are what the test put there through Wolverine's own inbox and outbox.</summary>
public class SingleDatabaseLiveTests(WolverineFixture fixture)
{
    private const string Database = "wm4_single";

    [WolverineFact]
    public async Task The_catalog_lists_one_main_store_and_the_page_shows_the_counts_the_test_put_there()
    {
        string connection = await fixture.CreateDatabaseAsync(Database, TestContext.Current.CancellationToken);
        using IHost host = await LiveWolverine.StartAsync(options => options.PersistMessagesWithPostgresql(connection, "wolverine"));

        try
        {
            WolverineStoreList list = LiveWolverine.Stores(host);

            list.State.Should().Be(WolverineHostState.Started);
            WolverineStoreEntry main = list.Stores.Should().ContainSingle().Which;
            main.Kind.Should().Be(WolverineStoreKind.Main);
            main.Store.Should().StartWith("wolverinedb://postgresql/").And.EndWith($"/{Database}/wolverine");
            WolverineDisplay.StoreName(main.Store).Should().Be($"{Database}/wolverine");

            await LiveWolverine.SeedAsync(main.MessageStore, new SeededCounts(Incoming: 3, Scheduled: 2, Outgoing: 1, Handled: 4, DeadLetters: 5));

            using WolverineShellContext context = LiveWolverine.Context(host);
            IRenderedComponent<WolverineHome> page = LiveWolverine.RenderPage(context);

            string[] row = LiveWolverine.Row(page, 0);

            row[5].Should().MatchRegex(@"^\d+[smhd] ago$", "Wolverine reports when the oldest outgoing message was persisted");
            row.Where(static (_, index) => index != 5).Should().Equal("main", $"{Database}/wolverine", "3", "2", "1", "5", "4");
            page.Find(".ms-fact-line").TextContent.Should().Contain("1 store").And.Contain("5 dead letters");
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
