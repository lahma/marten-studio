using Bunit;

using DataStudio.Database.Components.Layout;
using DataStudio.Database.Services;
using DataStudio.Marten.Services;
using DataStudio.Marten.Tests.Components;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// Task x8k4: under a store policy the tenant box's "Other…" behaves the same whatever the store holds. Every list the catalog hands the
/// state is marked as possibly incomplete - one that found no tenant, one that could not be read, one the policy's own handler broke - so a
/// typed id reaches resolution, where the source and the policy refuse it like any other, instead of being dropped without a word.
/// </summary>
/// <remarks>
/// The real catalog over a fake source: what each case does is what the catalog does with whatever list a source hands over, and the
/// real Marten provider's own half (the refusal at resolution) is <c>OtherUnderPolicyLiveTests</c>.
/// </remarks>
public class StudioScopeCatalogOtherUnderPolicyTests
{
    private const string StorePolicy = "store-policy";

    private const string Store = "default";

    private const string Database = "db_a";

    private static CancellationToken Token => Xunit.TestContext.Current.CancellationToken;

    /// <summary>The four lists a store can hand the catalog besides a listing that has tenants in it.</summary>
    public static TheoryData<string> Cases { get; } = ["found none", "never answered", "discovery threw", "handler threw"];

    private static FakeStudioSourceProvider SourceFor(string scenario)
    {
        FakeStudioSourceProvider sources = new FakeStudioSourceProvider().WithSource(Store, Database);

        switch (scenario)
        {
            case "found none":
                sources.WithTenants(Store, Database);
                break;
            case "discovery threw":
                sources.FailingDiscovery.Add(Store);
                break;
            case "handler threw":
                sources.WithTenants(Store, Database, "acme", "globex");
                break;
        }

        return sources;
    }

    private static (StudioScopeCatalog Catalog, StudioAuthorization Authorization, TestStoreAuthorizationService Policies) Build(
        FakeStudioSourceProvider sources,
        bool underPolicy,
        string scenario,
        CapturingLoggerProvider? logs = null)
    {
        var policies = new TestStoreAuthorizationService();
        if (scenario == "handler threw")
        {
            policies.Allow(static resource => resource.TenantId is null
                ? true
                : throw new InvalidOperationException("The host's tenant handler could not reach its directory."));
        }

        var users = new TestAuthenticationStateProvider();
        users.SignIn("tester");

        StudioAuthorization authorization = MartenSpine.Authorization(
            Options.Create(new MartenOptions { StoreAuthorizationPolicy = underPolicy ? StorePolicy : null }),
            policies,
            users);

        return (new StudioScopeCatalog(sources, authorization, logs?.CreateFactory().CreateLogger<StudioScopeCatalog>() ?? NullLogger<StudioScopeCatalog>.Instance), authorization, policies);
    }

    /// <summary>Where the list a visitor under a policy is handed came from: the source's own for a list that found none, nothing for the rest.</summary>
    private static TenantListSource SourceOf(string scenario) => scenario == "found none"
        ? TenantListSource.Descriptor
        : TenantListSource.Unavailable;

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Under_a_policy_every_list_that_has_no_tenant_to_show_is_marked_possibly_incomplete(string scenario)
    {
        (StudioScopeCatalog catalog, _, TestStoreAuthorizationService policies) = Build(SourceFor(scenario), underPolicy: true, scenario);

        StoreScopeFacts facts = await catalog.DescribeAsync(Store, Database, Token);

        facts.ShowTenantSelector.Should().BeTrue();
        if (scenario != "handler threw")
        {
            // A guard rather than a proof (it holds on the code before this change too): a list with no tenant has no id to ask the handler about.
            policies.Calls.Should().BeEmpty("there is no id to ask about");
        }

        facts.Tenants.Ids.Should().BeEmpty("the visitor is shown no tenant, as before");
        facts.Tenants.IsTruncated.Should().BeTrue("a list under a policy is never claimed to be the whole truth, whatever the store holds");
        facts.Tenants.Source.Should().Be(SourceOf(scenario), "the mark moves neither the ids nor where the list came from");
    }

    /// <summary>A database that disappeared between the listing and its description: the header is still shown, so its list is marked like any other.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_list_of_a_database_that_is_gone_is_marked_under_a_policy_only(bool underPolicy)
    {
        (StudioScopeCatalog catalog, _, _) = Build(SourceFor("found none"), underPolicy, "found none");

        StoreScopeFacts facts = await catalog.DescribeAsync(Store, "vanished", Token);

        facts.ShowTenantSelector.Should().BeTrue();
        facts.Tenants.Ids.Should().BeEmpty();
        facts.Tenants.Source.Should().Be(TenantListSource.Unavailable);
        facts.Tenants.IsTruncated.Should().Be(underPolicy);
    }

    /// <summary>
    /// A handler that throws for one listed tenant and admits another: the whole list is lost to the handler-failed path (event 9221, once), and
    /// the state takes the admitted tenant typed into "Other…".
    /// </summary>
    [Fact]
    public async Task A_handler_that_throws_for_one_listed_tenant_lists_nothing_once_and_the_admitted_one_can_be_typed()
    {
        var logs = new CapturingLoggerProvider();
        FakeStudioSourceProvider sources = SourceFor("handler threw");
        (StudioScopeCatalog catalog, _, TestStoreAuthorizationService policies) = Build(sources, underPolicy: true, "found none", logs);
        policies.Allow(static resource => resource.TenantId == "globex"
            ? throw new InvalidOperationException("The host's tenant handler could not reach its directory.")
            : true);

        StoreScopeFacts facts = await catalog.DescribeAsync(Store, Database, Token);

        facts.Tenants.Ids.Should().BeEmpty();
        facts.Tenants.IsTruncated.Should().BeTrue();
        logs.Entries.Where(static x => x.EventId.Id == 9221).Should().ContainSingle();

        var state = new StudioState(catalog, NullLogger<StudioState>.Instance);
        await state.EnsureInitializedAsync(Token);
        await state.SetScopeAsync(Store, Database, "acme", Token);
        state.ActiveScope!.TenantId.Should().Be("acme", "the policy admits it, and the state takes what is typed");
    }

    [Fact]
    public async Task A_list_with_tenants_in_it_is_still_filtered_and_marked()
    {
        FakeStudioSourceProvider sources = SourceFor("handler threw");
        (StudioScopeCatalog catalog, _, TestStoreAuthorizationService policies) = Build(sources, underPolicy: true, "found none");
        policies.Allow(static resource => resource.TenantId is null or "acme");

        StoreScopeFacts facts = await catalog.DescribeAsync(Store, Database, Token);

        facts.Tenants.Ids.Should().Equal("acme");
        facts.Tenants.IsTruncated.Should().BeTrue();
        policies.Calls.Select(static x => x.Resource.TenantId).Should().BeEquivalentTo(["acme", "globex"]);
    }

    /// <summary>Without a policy nothing changes at all: each list is exactly what the source handed over.</summary>
    [Theory]
    [InlineData("found none", "Descriptor", 0)]
    [InlineData("never answered", "Unavailable", 0)]
    [InlineData("discovery threw", "Unavailable", 0)]
    [InlineData("handler threw", "Descriptor", 2)]
    public async Task Without_a_policy_each_list_is_what_the_source_handed_over(string scenario, string source, int tenants)
    {
        (StudioScopeCatalog catalog, _, TestStoreAuthorizationService policies) = Build(SourceFor(scenario), underPolicy: false, scenario);

        StoreScopeFacts facts = await catalog.DescribeAsync(Store, Database, Token);

        facts.Tenants.IsTruncated.Should().BeFalse();
        facts.Tenants.Source.ToString().Should().Be(source);
        facts.Tenants.Ids.Should().HaveCount(tenants);
        policies.Calls.Should().BeEmpty("nothing is asked of a policy that is not configured");
    }

    /// <summary>
    /// The state takes what is typed, whatever the store listed: it was dropped without a word for a store that listed none, or whose list
    /// could not be read, and taken for any other. Without a policy it is dropped as before.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Under_a_policy_a_typed_tenant_reaches_the_scope_whatever_the_store_listed(string scenario)
    {
        (StudioScopeCatalog catalog, _, _) = Build(SourceFor(scenario), underPolicy: true, scenario);
        var state = new StudioState(catalog, NullLogger<StudioState>.Instance);
        await state.EnsureInitializedAsync(Token);

        await state.SetScopeAsync(Store, Database, "typed-tenant", Token);

        state.ActiveScope!.TenantId.Should().Be("typed-tenant", "what is typed into Other… is resolved and refused there, never dropped here");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Without_a_policy_a_typed_tenant_a_list_does_not_accept_is_still_dropped(string scenario)
    {
        (StudioScopeCatalog catalog, _, _) = Build(SourceFor(scenario), underPolicy: false, scenario);
        var state = new StudioState(catalog, NullLogger<StudioState>.Instance);
        await state.EnsureInitializedAsync(Token);

        await state.SetScopeAsync(Store, Database, "typed-tenant", Token);

        state.ActiveScope!.TenantId.Should().BeNull();
    }

    /// <summary>
    /// The header: under a policy "Other…" is drawn beside an empty list exactly as beside any other, and what is typed into it changes
    /// the scope's tenant - which it did not for a list that came back empty.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_selector_draws_Other_for_a_list_with_no_tenant_and_a_typed_id_changes_the_scope(string scenario)
    {
        FakeStudioSourceProvider sources = SourceFor(scenario);
        await using var context = new StudioComponentContext(services => services.AddSingleton<IStudioScopeCatalog>(provider =>
                new StudioScopeCatalog(sources, provider.GetRequiredService<StudioAuthorization>(), NullLogger<StudioScopeCatalog>.Instance)))
            .WithPolicy("default");
        context.AuthenticationState.SignIn("tester");
        if (scenario == "handler threw")
        {
            context.AuthorizationService.Allow(static resource => resource.TenantId is null
                ? true
                : throw new InvalidOperationException("The host's tenant handler could not reach its directory."));
        }

        IRenderedComponent<ScopeSelector> selector = context.Render<ScopeSelector>();

        var control = selector.WaitForElement("#ms-tenant-select");
        control.TagName.Should().Be("SELECT");
        control.QuerySelectorAll("option").Select(static x => x.TextContent.Trim()).Should().Equal("All tenants", "Other…");

        await control.ChangeAsync(" (other)");
        await selector.WaitForElement("#ms-tenant-other").ChangeAsync("typed-tenant");

        selector.WaitForAssertion(() => context.State.ActiveScope!.TenantId.Should().Be("typed-tenant"));
        selector.Find("#ms-tenant-select option:checked").TextContent.Trim().Should().Be("Other…");
    }
}
