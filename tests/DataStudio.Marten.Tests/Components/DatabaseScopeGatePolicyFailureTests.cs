using Bunit;

using DataStudio.Components;
using DataStudio.Database.Services;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// Packet 960-H, decision 4: the database's scope gate never leaves the previous scope's answer standing when the question about the new scope fails.
/// A host's store policy that throws for the scope the visitor moved to is a refusal - the not-authorized frame, none of the handler's words - and the
/// next scope the handler answers for is granted again.
/// </summary>
public class DatabaseScopeGatePolicyFailureTests
{
    private const string Secret = "SENTINEL-gate-handler-secret-5b1d";

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_handler_that_throws_for_the_new_scope_replaces_a_granted_page_with_the_refusal_and_the_next_answer_grants_again()
    {
        ClickableNavigationManager navigation = new();

        await using StudioComponentContext context = new(services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton<INavigationInterception, QuietNavigationInterception>();
            services.AddSingleton<IScrollToLocationHash, QuietScrollToLocationHash>();
        });

        context.ShellOptions.RefreshInterval = TimeSpan.FromMinutes(5);
        context.StoreInfo.WithStore("default", "Default", databaseIdentity: "db-a").WithStore("other", "Other", databaseIdentity: "db-x");
        context.Catalog
            .WithStore("default", "Default", databaseIdentities: "db-a")
            .WithStore("other", "Other", databaseIdentities: "db-x");
        context.WithPolicy("default", "other");

        DatabaseScopeAccess access = context.Services.GetRequiredService<DatabaseScopeAccess>();

        // The premise: the page is on screen, admitted for the first scope.
        IRenderedComponent<StudioRoutes> routes = context.Render<StudioRoutes>();
        routes.WaitForAssertion(() => access.Value.Should().Be(ScopeAccess.Granted));
        routes.WaitForAssertion(() => routes.Find("h1").TextContent.Trim().Should().Be("Overview"));

        // The host's handler fails for the store the visitor moves to.
        context.AuthorizationService.Allow(static resource => resource.StoreName == "other"
            ? throw new InvalidOperationException(Secret)
            : true);
        await routes.InvokeAsync(() => context.State.SetScopeAsync("other", null, null, Token));

        routes.WaitForAssertion(() => access.Value.Should().Be(ScopeAccess.Denied, "the previous scope's Granted must not stand"));
        routes.WaitForAssertion(() => routes.Find(".ms-empty-title").TextContent.Should().Be("Not authorized"));
        routes.FindAll("h1").Should().BeEmpty("the page is never drawn for a scope the policy could not answer for");
        routes.Markup.Should().NotContain(Secret, "none of the handler's words reach the page");

        // A scope the handler answers for is granted again.
        await routes.InvokeAsync(() => context.State.SetScopeAsync("default", null, null, Token));

        routes.WaitForAssertion(() => access.Value.Should().Be(ScopeAccess.Granted));
        routes.WaitForAssertion(() => routes.Find("h1").TextContent.Trim().Should().Be("Overview"));
    }
}
