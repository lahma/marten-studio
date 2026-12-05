using Bunit;

using DataStudio.StoreKit.Components.Pages;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// P301-G-D: the kit's Overview, Stores and Configuration pages host what only a store module can say (its health, its accepted checks, its link to the connection page) through
/// <see cref="StoreSlots" />, and a module with none gets pages that say nothing in those places - never an empty column, a button that does nothing or a broken page.
/// </summary>
public class StoreKitPagesWithoutSlotsTests
{
    [Fact]
    public async Task The_overview_without_health_slots_draws_no_health_tile_and_no_health_region()
    {
        await using StudioComponentContext context = new(static services => services.AddSingleton(StoreSlots.None));
        context.StoreInfo.WithStore();
        await context.ReadyAsync();

        IRenderedComponent<Overview> page = context.Render<Overview>();

        page.WaitForAssertion(() => page.FindAll(".ms-overview-store").Should().ContainSingle());
        page.FindAll(".ms-overview-health-tile").Should().BeEmpty();
        page.FindAll("section.ms-overview-health").Should().BeEmpty();
        context.Health.Requests.Should().BeEmpty("a page with no health slot asks for no report");
    }

    [Fact]
    public async Task The_stores_page_without_a_health_cell_has_no_health_column_no_health_link_and_no_Check_all()
    {
        await using StudioComponentContext context = new(static services => services.AddSingleton(StoreSlots.None));
        context.StoreInfo.WithDatabases("default", "Default", "db-a");

        IRenderedComponent<Stores> page = context.Render<Stores>();

        page.WaitForAssertion(() => page.FindAll("tr.ms-table-row").Should().ContainSingle());
        page.FindAll("th").Select(static x => x.TextContent.Trim()).Should().Equal("Database", "Server", "Name", "Links");
        page.FindAll(".ms-stores-check-all, .ms-stores-check, .ms-stores-health").Should().BeEmpty();
        page.FindAll("tr.ms-table-row a").Select(static x => x.TextContent.Trim()).Should().NotContain("Health");
        context.Health.Glanced.Should().BeEmpty();
    }

    /// <summary>The Health cell's state is the page's: a row is made once and kept, and a Check all failure reaches the page through it.</summary>
    [Fact]
    public async Task The_shared_health_state_keeps_one_row_a_database_and_tells_everyone_when_it_changes()
    {
        StoresHealthChecks checks = new();
        int told = 0;
        checks.Changed += () =>
        {
            told++;

            return Task.CompletedTask;
        };

        checks.Row("default", "db-a").Should().BeSameAs(checks.Row("default", "db-a"));
        checks.Row("default", "db-a").Should().NotBeSameAs(checks.Row("other", "db-a"), "two stores naming one database identity keep a row each");

        await checks.ChangedAsync();

        told.Should().Be(1);
    }

    [Fact]
    public void The_health_cells_contract_grew_by_the_shared_state_and_the_kits_parameters_name_it()
    {
        StoresHealthCellSlot.Contract.Should().ContainKey(StoresHealthCellSlot.Checks).WhoseValue.Should().Be<object>();

        StoresHealthChecks checks = new();

        StoresHealthCellSlot.Parameters(new DataStudio.Database.Services.StudioScope("default", "db-a", null), "db-a", 3, checks)
            .Should().Contain(StoresHealthCellSlot.Checks, checks).And.Contain(StoresHealthCellSlot.Refresh, 3L);
    }
}
