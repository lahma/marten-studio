using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The circuit's scope (D9, D57): the store and tenant read from <c>mstore</c> and <c>mtenant</c>, the stores a visitor may see, and the rules that a store the catalog does not hold is not found whatever the policy says,
/// that a refusal reads as a missing store, and that a visitor allowed one tenant of a store is let in by an address that names it.
/// </summary>
public class WolverineStateTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Billing = "wolverinedb://postgresql/localhost/billing/wolverine";
    private const string Conjoined = "wolverinedb://postgresql/localhost/shared/wolverine";
    private const string Shared = "wolverinedb://postgresql/localhost/two/wolverine";

    private static FakeStoreParts Parts() => new()
    {
        Main = FakeMessageStore.Make(Main),
        Ancillary = [FakeMessageStore.Make(Billing, MessageStoreRole.Tenant, "t1")],
        Registered = [FakeMessageStore.Make(Conjoined, MessageStoreRole.Ancillary)],
    };

    private static WolverineState StateOf(WolverineShellContext context) => context.Services.GetRequiredService<WolverineState>();

    [Fact]
    public async Task With_no_address_and_no_policy_every_store_is_listed_and_the_first_is_in_scope()
    {
        using WolverineShellContext context = new(Parts());
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.Status.Should().Be(WolverineScopeStatus.Ready);
        state.AvailableStores.Select(static x => x.Store).Should().Equal(Main, Billing, Conjoined);
        state.ActiveStore!.Store.Should().Be(Main);
        state.Tenant.Should().BeNull();
        state.AddressRead.Should().BeTrue();
        context.Authorization.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task An_address_naming_a_listed_store_and_a_tenant_takes_them()
    {
        using WolverineShellContext context = new(Parts());
        context.Navigate("wolverine?mstore=" + Uri.EscapeDataString(Billing) + "&mtenant=%20t1%20");
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.Status.Should().Be(WolverineScopeStatus.Ready);
        state.ActiveStore!.Store.Should().Be(Billing);
        state.Tenant.Should().Be("t1", "a tenant is trimmed");
    }

    [Fact]
    public async Task A_store_the_catalog_does_not_hold_is_not_found_whatever_the_policy_says()
    {
        using WolverineShellContext context = new(Parts());
        context.Navigate("wolverine?mstore=" + Uri.EscapeDataString("wolverinedb://postgresql/localhost/nowhere/wolverine"));
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.Status.Should().Be(WolverineScopeStatus.NotFound);
        state.ActiveStore.Should().BeNull();
    }

    [Fact]
    public async Task A_store_the_policy_refuses_reads_as_a_missing_one_and_is_not_listed()
    {
        using WolverineShellContext context = new(Parts(), static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource.Store == Main);
        context.Navigate("wolverine?mstore=" + Uri.EscapeDataString(Billing));
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.AvailableStores.Select(static x => x.Store).Should().Equal(Main);
        state.Status.Should().Be(WolverineScopeStatus.NotFound);
        state.ActiveStore.Should().BeNull();
    }

    [Fact]
    public async Task A_policy_that_allows_one_tenant_lists_the_store_that_is_exclusively_that_tenants_and_lets_the_address_in()
    {
        using WolverineShellContext context = new(Parts(), static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource is { Store: Billing, TenantId: "t1" });
        context.Navigate("wolverine?mstore=" + Uri.EscapeDataString(Billing) + "&mtenant=t1");
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.AvailableStores.Select(static x => x.Store).Should().Equal([Billing], "the store is exclusively t1's");
        state.Status.Should().Be(WolverineScopeStatus.Ready);
        state.ActiveStore!.Store.Should().Be(Billing);
        state.Tenant.Should().Be("t1");
        context.Authorization.Calls.Should().OnlyContain(static x => x.Policy == "stores" && x.Resource.Capability == null);
    }

    [Fact]
    public async Task A_store_two_tenants_share_is_not_listed_for_a_visitor_allowed_one_of_them_and_the_address_that_names_it_lets_either_tenant_in()
    {
        // Wolverine keeps no tenant filter inside one database: a store t1 and t2 share is the whole store's to list.
        FakeStoreParts parts = Parts();
        parts.Registered = [.. parts.Registered, FakeMessageStore.Make(Shared, MessageStoreRole.Ancillary, "t2", "t1")];

        foreach (string tenant in new[] { "t1", "t2" })
        {
            using WolverineShellContext context = new(parts, static o => o.StoreAuthorizationPolicy = "stores");
            context.Authorization.Allow(resource => resource.Store == Shared && resource.TenantId == tenant);
            context.Navigate("studio/wolverine?mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=" + tenant);
            WolverineState state = StateOf(context);

            await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

            state.AvailableStores.Should().BeEmpty(tenant + " alone does not list a store the other tenant shares");
            state.Status.Should().Be(WolverineScopeStatus.Ready, "the address names a tenant the store holds and the policy allows");
            state.ActiveStore!.Store.Should().Be(Shared);
            state.Tenant.Should().Be(tenant);
        }

        // A tenant the store does not hold is not found, whatever the policy says.
        using WolverineShellContext other = new(parts, static o => o.StoreAuthorizationPolicy = "stores");
        other.Authorization.Allow(static resource => resource.TenantId == "t3");
        other.Navigate("studio/wolverine?mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t3");
        WolverineState missing = StateOf(other);

        await missing.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        missing.Status.Should().Be(WolverineScopeStatus.NotFound);
    }

    [Fact]
    public async Task With_a_tenant_and_no_store_named_the_first_listed_store_that_may_hold_the_tenant_is_taken()
    {
        using WolverineShellContext context = new(Parts());
        context.Navigate("studio/wolverine?mtenant=t1");
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.Status.Should().Be(WolverineScopeStatus.Ready);
        state.ActiveStore!.Store.Should().Be(Main, "a store that holds no tenant id may hold any, and it is listed first");

        using WolverineShellContext none = new(new FakeStoreParts { Ancillary = [FakeMessageStore.Make(Billing, MessageStoreRole.Tenant, "t1")] });
        none.Navigate("studio/wolverine?mtenant=t9");

        WolverineState nowhere = StateOf(none);
        await nowhere.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        nowhere.Status.Should().Be(WolverineScopeStatus.NotFound, "no listed store holds t9");
    }

    [Fact]
    public async Task A_tenant_the_policy_refuses_reads_as_a_missing_store_even_on_a_store_that_is_listed()
    {
        using WolverineShellContext context = new(Parts(), static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource is { Store: Billing, TenantId: "t1" });
        context.Navigate("wolverine?mstore=" + Uri.EscapeDataString(Billing) + "&mtenant=t2");
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.Status.Should().Be(WolverineScopeStatus.NotFound);
        state.ActiveStore.Should().BeNull();
        state.Tenant.Should().BeNull();
    }

    [Fact]
    public async Task A_visitor_allowed_one_tenant_of_a_store_whose_tenants_Wolverine_does_not_list_is_let_in_by_an_address_that_names_it()
    {
        using WolverineShellContext context = new(Parts(), static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource is { Store: Conjoined, TenantId: "t9" });
        context.Navigate("wolverine?mstore=" + Uri.EscapeDataString(Conjoined) + "&mtenant=t9");
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.AvailableStores.Should().BeEmpty("no tenant id is known for the store, and the whole store is refused: it is not listed");
        state.Status.Should().Be(WolverineScopeStatus.Ready);
        state.ActiveStore!.Store.Should().Be(Conjoined);
        state.Tenant.Should().Be("t9");

        // Without the tenant, the same address is not found.
        using WolverineShellContext without = new(Parts(), static o => o.StoreAuthorizationPolicy = "stores");
        without.Authorization.Allow(static resource => resource is { Store: Conjoined, TenantId: "t9" });
        without.Navigate("wolverine?mstore=" + Uri.EscapeDataString(Conjoined));
        WolverineState bare = StateOf(without);

        await bare.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        bare.Status.Should().Be(WolverineScopeStatus.NotFound);
    }

    [Fact]
    public async Task A_visitor_who_may_see_no_store_is_told_so_and_a_host_with_none_the_same()
    {
        using WolverineShellContext refused = new(Parts(), static o => o.StoreAuthorizationPolicy = "stores");
        refused.Authorization.Allow(static _ => false);
        WolverineState state = StateOf(refused);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.Status.Should().Be(WolverineScopeStatus.NoStoreYouMaySee);

        using WolverineShellContext empty = new(new FakeStoreParts());
        WolverineState none = StateOf(empty);

        await none.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        none.Status.Should().Be(WolverineScopeStatus.NoStoreYouMaySee);
    }

    [Theory]
    [InlineData("NoWolverine", "NoWolverine")]
    [InlineData("NotStarted", "NotStarted")]
    public async Task A_host_without_a_Wolverine_or_one_that_has_not_started_lists_no_store_and_says_why(string host, string expected)
    {
        using WolverineShellContext context = new(new FakeStoreParts { State = Enum.Parse<WolverineHostState>(host) });
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.Status.Should().Be(Enum.Parse<WolverineScopeStatus>(expected));
        state.AvailableStores.Should().BeEmpty();
    }

    [Fact]
    public async Task A_host_that_had_not_started_is_asked_again_and_a_started_one_is_listed_once()
    {
        FakeStoreParts parts = Parts();
        parts.State = WolverineHostState.NotStarted;
        using WolverineShellContext context = new(parts);
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);
        state.Status.Should().Be(WolverineScopeStatus.NotStarted);

        parts.State = WolverineHostState.Started;
        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);
        state.Status.Should().Be(WolverineScopeStatus.Ready);

        parts.Main = null;
        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);
        state.AvailableStores.Select(static x => x.Store).Should().Contain(Main, "a started host is listed once per circuit, until a reload");
    }

    [Fact]
    public async Task A_picked_store_is_taken_only_if_the_listing_carries_it_and_the_change_is_announced_once()
    {
        using WolverineShellContext context = new(Parts(), static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource.Store != Conjoined);
        WolverineState state = StateOf(context);
        int announced = 0;
        state.ScopeChanged += () =>
        {
            announced++;
            return Task.CompletedTask;
        };

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);
        await state.SetStoreAsync(Conjoined);
        state.ActiveStore!.Store.Should().Be(Main, "a store the visitor may not see is ignored");
        await state.SetStoreAsync(null);
        await state.SetStoreAsync("not a store");
        await state.SetStoreAsync(Main);
        announced.Should().Be(0);

        await state.SetStoreAsync(Billing);

        state.ActiveStore!.Store.Should().Be(Billing);
        announced.Should().Be(1);
    }

    [Fact]
    public async Task A_typed_tenant_is_trimmed_empty_means_all_and_one_past_the_bound_is_none()
    {
        using WolverineShellContext context = new(Parts());
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        await state.SetTenantAsync("  red ");
        state.Tenant.Should().Be("red");
        await state.SetTenantAsync("   ");
        state.Tenant.Should().BeNull();
        await state.SetTenantAsync(new string('x', 257));
        state.Tenant.Should().BeNull();
        await state.SetTenantAsync(new string('x', 256));
        state.Tenant.Should().HaveLength(256);
    }

    [Theory]
    [InlineData("*DEFAULT*")]
    [InlineData("  *DEFAULT*  ")]
    public async Task A_typed_default_tenant_is_no_tenant_in_the_box_and_the_address_alike_so_no_policy_is_asked_about_it(string typed)
    {
        using WolverineShellContext context = new(Parts());
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);
        await state.SetTenantAsync("red");
        await state.SetTenantAsync(typed);

        state.Tenant.Should().BeNull("Wolverine's default tenant is no tenant wherever a tenant is read");
        WolverineAddress.NormalizeTenant(typed).Should().BeNull();
        WolverineAddress.NormalizeTenant("*default*").Should().Be("*default*", "only Wolverine's exact spelling is the default tenant");
    }

    [Fact]
    public async Task A_reload_announces_only_what_moved_a_tenant_database_Wolverine_found_since()
    {
        FakeStoreParts parts = Parts();
        using WolverineShellContext context = new(parts);
        WolverineState state = StateOf(context);
        int announced = 0;
        state.ScopeChanged += () =>
        {
            announced++;
            return Task.CompletedTask;
        };

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);
        await state.ReloadAsync(cancellationToken: TestContext.Current.CancellationToken);
        announced.Should().Be(0);

        parts.Registered = [.. parts.Registered, FakeMessageStore.Make("wolverinedb://postgresql/localhost/zzz/wolverine", MessageStoreRole.Ancillary)];
        await state.ReloadAsync(cancellationToken: TestContext.Current.CancellationToken);

        announced.Should().Be(1);
        state.AvailableStores.Should().HaveCount(4);
    }

    [Fact]
    public async Task A_navigation_to_an_address_names_its_store_when_the_page_takes_the_address_again()
    {
        using WolverineShellContext context = new(Parts());
        WolverineState state = StateOf(context);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);
        context.Navigate("wolverine?mstore=" + Uri.EscapeDataString(Billing) + "&mtenant=t1");
        await state.ApplyAddressAsync();

        state.ActiveStore!.Store.Should().Be(Billing);
        state.Tenant.Should().Be("t1");

        context.Navigate("wolverine");
        await state.ApplyAddressAsync();
        state.ActiveStore!.Store.Should().Be(Billing, "an address that names nothing changes nothing");
    }
    [Fact]
    public async Task The_tenant_list_asks_the_policy_once_a_tenant_for_one_visitor_when_the_store_in_scope_changes_or_a_page_reloads_and_never_on_a_navigation()
    {
        using WolverineShellContext context = new(
            new FakeStoreParts
            {
                Main = FakeMessageStore.Make(Main, MessageStoreRole.Main, "red", "blue", "green"),
                Ancillary = [FakeMessageStore.Make(Billing, MessageStoreRole.Ancillary, "x", "y")],
            },
            static o => o.StoreAuthorizationPolicy = "stores");
        WolverineState state = StateOf(context);

        int Asked(string store) => context.Authorization.Calls.Count(x => x.Resource.Store == store && x.Resource.TenantId is not null);

        await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        state.AvailableTenants.Should().Equal("blue", "green", "red");
        Asked(Main).Should().Be(3, "the policy is asked about each listed tenant once");

        // Navigations that move neither the store nor the page's reads: every page asks for the scope on its first render, and the selector and the frame both do.
        context.Authorization.ClearCalls();
        context.Navigate("wolverine/dead-letters?mstore=" + Uri.EscapeDataString(Main));
        await state.ApplyAddressAsync();
        await state.ApplyAddressAsync();
        context.Navigate("wolverine/stuck?mstore=" + Uri.EscapeDataString(Main));
        await state.ApplyAddressAsync();
        state.AvailableTenants.Should().Equal("blue", "green", "red");
        Asked(Main).Should().Be(0, "a navigation on one store asks about no tenant");

        // The store in scope changes: its tenants are asked about, once.
        await state.SetStoreAsync(Billing);
        state.AvailableTenants.Should().Equal("x", "y");
        Asked(Billing).Should().Be(2);

        context.Authorization.ClearCalls();
        await state.SetStoreAsync(Main);
        Asked(Main).Should().Be(3, "going back to a store is a change of the store in scope");

        // A timer's reload (the Stores and Nodes pages) keeps the list: it asks again only when the store's tenant ids changed.
        context.Authorization.ClearCalls();
        await state.ReloadAsync(relistTenants: false, TestContext.Current.CancellationToken);
        Asked(Main).Should().Be(0);

        // A reload that says so asks again.
        await state.ReloadAsync(cancellationToken: TestContext.Current.CancellationToken);
        Asked(Main).Should().Be(3);
    }

    [Fact]
    public async Task The_tenant_list_holds_only_the_tenants_the_policy_allows_and_with_no_policy_every_one()
    {
        FakeStoreParts parts = new() { Main = FakeMessageStore.Make(Main, MessageStoreRole.Main, "red", "blue", "green") };

        using (WolverineShellContext open = new(parts))
        {
            WolverineState state = StateOf(open);
            await state.EnsureInitializedAsync(TestContext.Current.CancellationToken);

            state.AvailableTenants.Should().Equal("blue", "green", "red");
            open.Authorization.Calls.Should().BeEmpty("with no policy nothing is asked");
        }

        using WolverineShellContext restricted = new(parts, static o => o.StoreAuthorizationPolicy = "stores");
        restricted.Authorization.Allow(static resource => resource.TenantId is null or "red");
        WolverineState filtered = StateOf(restricted);
        await filtered.EnsureInitializedAsync(TestContext.Current.CancellationToken);

        filtered.AvailableTenants.Should().Equal("red");
    }
}
