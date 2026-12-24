using Bunit;

using DataStudio.Components;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// A move to another page asks the script to give that page's heading the focus: the built-in <c>FocusOnNavigate</c> looks once, and a page
/// that reads first has no heading yet.
/// </summary>
public class StudioRoutesHeadingFocusTests
{
    [Fact]
    public async Task A_move_to_another_page_asks_for_its_heading_and_a_change_of_query_does_not()
    {
        ClickableNavigationManager navigation = new("http://localhost/studio/activity");

        await using StudioComponentContext context = new(services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton<INavigationInterception, QuietNavigationInterception>();
            services.AddSingleton<IScrollToLocationHash, QuietScrollToLocationHash>();
        });
        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);

        IRenderedComponent<StudioRoutes> routes = context.Render<StudioRoutes>();
        await routes.InvokeAsync(() => { });
        context.JSInterop.Invocations["martenStudio.focus.heading"].Should().BeEmpty("the first document is the browser's own, and FocusOnNavigate's");

        await routes.InvokeAsync(() => navigation.NavigateTo("no-such-page"));
        routes.WaitForAssertion(() => context.JSInterop.Invocations["martenStudio.focus.heading"].Should().ContainSingle());

        await routes.InvokeAsync(() => navigation.NavigateTo("no-such-page?q=1"));
        await routes.InvokeAsync(() => { });
        context.JSInterop.Invocations["martenStudio.focus.heading"].Should().ContainSingle("a filter or a tab is no other page, and keeps the focus where it is");
    }
}
