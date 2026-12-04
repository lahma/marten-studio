using DataStudio.Components;
using Microsoft.AspNetCore.Components;

namespace DataStudio.Tests.Modules;

/// <summary>
/// A page assembly is compiled once, at a root of its own, and served at the segment of the module that brings it (the database kit's pages, at
/// <c>/database</c>, are the Postgres module's at <c>postgres</c> and another module's at its own): a page's address is its template with the compile-time
/// root replaced by the served segment, and it is not at the compiled one.
/// </summary>
public class StudioRouteTableServedSegmentTests
{
    [Route("/kit")]
    private sealed class KitHomePage : ComponentBase
    {
    }

    [Route("/kit/objects")]
    private sealed class KitObjectsPage : ComponentBase
    {
    }

    [Route("/kit/objects/{Alias}")]
    private sealed class KitObjectPage : ComponentBase
    {
    }

    [Route("/own")]
    private sealed class OwnHomePage : ComponentBase
    {
    }

    [Route("/own/objects")]
    private sealed class OwnObjectsPage : ComponentBase
    {
    }

    [Route("/own/other")]
    private sealed class OwnOtherPage : ComponentBase
    {
    }

    [Route("/elsewhere/list")]
    private sealed class OutsidePage : ComponentBase
    {
    }

    [Route("/")]
    private sealed class FrontPage : ComponentBase
    {
    }

    private static readonly (Type, string, string) Home = (typeof(KitHomePage), "/kit", "served");

    [Fact]
    public void A_page_is_matched_at_the_served_address_and_not_at_the_compiled_one()
    {
        StudioRouteTable table = new([Home, (typeof(KitObjectsPage), "/kit", "served")]);

        table.Match("served")!.PageType.Should().Be<KitHomePage>();
        table.Match("served/objects")!.PageType.Should().Be<KitObjectsPage>();
        table.Match("kit").Should().BeNull("the compile-time root is not an address once the assembly is served elsewhere");
        table.Match("kit/objects").Should().BeNull();
        table.Match("objects").Should().BeNull();
    }

    [Fact]
    public void Route_values_still_bind_at_the_served_address()
    {
        StudioRouteTable table = new([(typeof(KitObjectsPage), "/kit", "served"), (typeof(KitObjectPage), "/kit", "served")]);

        RouteData route = table.Match("served/objects/orders")!;

        route.PageType.Should().Be<KitObjectPage>();
        route.RouteValues["Alias"].Should().Be("orders");
        table.Match("served/objects")!.PageType.Should().Be<KitObjectsPage>("a literal segment beats a parameter");
    }

    [Fact]
    public void A_served_segment_equal_to_the_root_is_the_address_as_before()
    {
        StudioRouteTable twoElements = new([(typeof(KitObjectsPage), "/kit")]);
        StudioRouteTable threeElements = new([(typeof(KitObjectsPage), "/kit", "kit")]);

        twoElements.Match("kit/objects")!.PageType.Should().Be<KitObjectsPage>();
        threeElements.Match("kit/objects")!.PageType.Should().Be<KitObjectsPage>();
    }

    [Fact]
    public void Two_assemblies_of_one_segment_are_both_routed()
    {
        StudioRouteTable table = new([Home, (typeof(KitObjectsPage), "/kit", "served"), (typeof(OwnOtherPage), "/own", "served")]);

        table.Match("served")!.PageType.Should().Be<KitHomePage>();
        table.Match("served/objects")!.PageType.Should().Be<KitObjectsPage>();
        table.Match("served/other")!.PageType.Should().Be<OwnOtherPage>();
        table.Match("own/other").Should().BeNull();
    }

    [Fact]
    public void A_route_two_assemblies_of_one_segment_claim_is_refused_on_the_served_address()
    {
        // /kit/objects and /own/objects are different templates, and one address once both are served at "served".
        Action build = () => _ = new StudioRouteTable([(typeof(KitObjectsPage), "/kit", "served"), (typeof(OwnObjectsPage), "/own", "served")]);

        build.Should().Throw<InvalidOperationException>().WithMessage("*both claim the route '/served/objects'*");
    }

    [Fact]
    public void Two_templates_that_differ_at_the_root_do_not_collide_when_served_apart()
    {
        StudioRouteTable table = new([(typeof(KitObjectsPage), "/kit", "one"), (typeof(OwnObjectsPage), "/own", "two")]);

        table.Match("one/objects")!.PageType.Should().Be<KitObjectsPage>();
        table.Match("two/objects")!.PageType.Should().Be<OwnObjectsPage>();
    }

    [Fact]
    public void A_template_outside_its_compile_time_root_is_refused_whatever_it_is_served_at()
    {
        Action build = () => _ = new StudioRouteTable([(typeof(OutsidePage), "/kit", "served")]);

        build.Should().Throw<InvalidOperationException>().WithMessage("*not rooted at '/kit'*");
    }

    [Fact]
    public void The_shells_own_root_stays_the_mount()
    {
        StudioRouteTable table = new([(typeof(FrontPage), "/", string.Empty), Home]);

        table.Match(string.Empty)!.PageType.Should().Be<FrontPage>();
        table.Match("served")!.PageType.Should().Be<KitHomePage>();
    }
}
