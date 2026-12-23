using DataStudio.Wolverine.Services;

using Microsoft.AspNetCore.Components;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>The public paths of the module's pages (#318): what a host links to is the address the page is served at, and what it carries is what the page reads.</summary>
public class WolverinePageTests
{
    private const string Store = "wolverinedb://postgresql/db.example.com/orders/wolverine";

    [Theory]
    [InlineData(WolverinePage.MessageStores, "wolverine")]
    [InlineData(WolverinePage.DeadLetters, "wolverine/dead-letters")]
    [InlineData(WolverinePage.StuckMessages, "wolverine/stuck")]
    [InlineData(WolverinePage.ScheduledMessages, "wolverine/scheduled")]
    [InlineData(WolverinePage.MessageHandlers, "wolverine/handlers")]
    public void A_page_has_its_exact_path_below_the_mount(WolverinePage page, string path) => page.GetStudioPath().Should().Be(path);

    [Fact]
    public void Every_member_names_an_address_a_page_of_the_module_is_served_at()
    {
        string[] served = [.. typeof(WolverineModuleOptions).Assembly.GetTypes().SelectMany(static x => x.GetCustomAttributes(typeof(RouteAttribute), inherit: false)).Select(static x => ((RouteAttribute) x).Template)];

        Enum.GetValues<WolverinePage>().Select(static x => "/" + x.GetStudioPath()).Should().OnlyHaveUniqueItems().And.BeSubsetOf(served);
    }

    [Fact]
    public void The_members_keep_their_numbers() => Enum.GetValues<WolverinePage>().Select(static x => ((int) x, x.ToString())).Should().Equal(
        (0, "MessageStores"), (1, "DeadLetters"), (2, "StuckMessages"), (3, "ScheduledMessages"), (4, "MessageHandlers"));

    [Fact]
    public void A_store_and_a_tenant_travel_as_the_page_reads_them()
    {
        const string tenant = "acme & sons/1";

        string path = WolverinePage.DeadLetters.GetStudioPath(Store, tenant);

        path.Should().StartWith("wolverine/dead-letters?");
        string uri = "https://app.example.com/studio/" + path;
        WolverineAddress.Get(uri, WolverineAddress.StoreParameter).Should().Be(Store);
        WolverineAddress.Get(uri, WolverineAddress.TenantParameter).Should().Be(tenant);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*DEFAULT*")]
    public void No_tenant_and_Wolverines_default_one_name_none(string? tenant) =>
        WolverinePage.StuckMessages.GetStudioPath(Store, tenant).Should().NotContain(WolverineAddress.TenantParameter);

    [Fact]
    public void A_value_that_is_no_page_is_refused()
    {
        Action act = static () => ((WolverinePage) 99).GetStudioPath();

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
