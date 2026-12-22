using Bunit;

using DataStudio.Wolverine.Components.Layout;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>The header's store selector (D34, D57): one row of a label beside each control; a store is its database and schema (and its kind when it is not the main one), a picker only from two stores; the tenant a list of the tenants Wolverine knows with "All tenants" first and "Other…" last, applied on choosing, with no Apply button; and an address that names the scope on screen.</summary>
public class WolverineStoreSelectorTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Billing = "wolverinedb://postgresql/localhost/billing/wolverine";

    private static FakeStoreParts Two() => new()
    {
        Main = FakeMessageStore.Make(Main),
        Ancillary = [FakeMessageStore.Make(Billing, MessageStoreRole.Tenant, "red")],
    };

    private static FakeStoreParts Tenanted() => new()
    {
        Main = FakeMessageStore.Make(Main, MessageStoreRole.Main, "red", "blue"),
        Ancillary = [FakeMessageStore.Make(Billing, MessageStoreRole.Ancillary)],
    };

    [Fact]
    public void Two_stores_are_a_picker_of_database_and_schema_and_the_kind_of_one_that_is_not_the_main_one_with_the_whole_address_in_its_title()
    {
        using WolverineShellContext context = new(Two());
        context.Navigate("studio/wolverine");

        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-store-select option").Should().HaveCount(2));
        selector.FindAll("select#ms-wolverine-store-select option").Select(static x => x.TextContent).Should().Equal("app/wolverine", "billing/wolverine · ancillary");
        selector.FindAll("select#ms-wolverine-store-select option").Select(static x => x.GetAttribute("title")).Should().Equal(Main, Billing);
        selector.Find("select#ms-wolverine-store-select option[selected]").GetAttribute("value").Should().Be(Main);
        selector.Find("label[for=ms-wolverine-store-select]").TextContent.Should().Be("Store");
        selector.Find("label[for=ms-wolverine-tenant]").TextContent.Should().Be("Tenant");
    }

    [Fact]
    public void The_header_is_one_row_of_a_label_beside_each_control_and_there_is_no_apply_button()
    {
        using WolverineShellContext context = new(Tenanted());
        context.Navigate("studio/wolverine");

        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-tenant").Should().ContainSingle());
        selector.FindAll(".ms-scope-selector > .ms-header-control").Should().HaveCount(2);
        selector.FindAll(".ms-header-control").Select(static x => x.QuerySelector(".ms-header-control-label")!.TextContent).Should().Equal("Store", "Tenant");
        selector.FindAll("select, input").Should().OnlyContain(static x => x.ClassList.Contains("ms-header-select"));
        selector.FindAll("button").Should().BeEmpty("choosing applies: there is no Apply button");
        selector.FindAll("[style]").Should().BeEmpty();
    }

    [Fact]
    public void The_tenant_is_a_list_of_all_tenants_then_the_tenants_wolverine_knows_then_other()
    {
        using WolverineShellContext context = new(Tenanted());
        context.Navigate("studio/wolverine");

        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-tenant option").Should().HaveCount(4));
        selector.FindAll("select#ms-wolverine-tenant option").Select(static x => x.TextContent).Should().Equal("All tenants", "blue", "red", "Other…");
        selector.Find("select#ms-wolverine-tenant option[selected]").TextContent.Should().Be("All tenants");
        selector.FindAll("input").Should().BeEmpty("the box for a tenant the list does not hold opens with Other…");
    }

    [Fact]
    public async Task Choosing_a_tenant_applies_at_once_and_all_tenants_removes_it()
    {
        using WolverineShellContext context = new(Tenanted());
        context.Navigate("studio/wolverine");
        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();
        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-tenant option").Should().HaveCount(4));

        await selector.Find("select#ms-wolverine-tenant").ChangeAsync("red");

        selector.WaitForAssertion(() => context.CurrentUri.Should().Contain("mtenant=red"));
        context.Services.GetRequiredService<WolverineState>().Tenant.Should().Be("red");

        await selector.Find("select#ms-wolverine-tenant").ChangeAsync(string.Empty);

        selector.WaitForAssertion(() => context.CurrentUri.Should().NotContain("mtenant"));
        context.Services.GetRequiredService<WolverineState>().Tenant.Should().BeNull();
    }

    [Fact]
    public async Task Other_opens_a_box_that_applies_the_typed_tenant_on_enter_and_changes_nothing_by_itself()
    {
        using WolverineShellContext context = new(Tenanted());
        context.Navigate("studio/wolverine");
        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();
        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-tenant option").Should().HaveCount(4));

        await selector.Find("select#ms-wolverine-tenant").ChangeAsync(" (other)");

        selector.FindAll("input#ms-wolverine-tenant-other").Should().ContainSingle();
        selector.Find("input#ms-wolverine-tenant-other").GetAttribute("aria-label").Should().Be("Other tenant");
        context.Services.GetRequiredService<WolverineState>().Tenant.Should().BeNull("opening the box applies nothing");

        await selector.Find("input#ms-wolverine-tenant-other").ChangeAsync(" blue ");

        selector.WaitForAssertion(() => context.CurrentUri.Should().Contain("mtenant=blue"));
        context.Services.GetRequiredService<WolverineState>().Tenant.Should().Be("blue", "what is typed is trimmed and applied");
    }

    [Fact]
    public void A_tenant_the_list_does_not_hold_that_an_address_names_shows_other_and_its_box_with_the_tenant()
    {
        using WolverineShellContext context = new(new FakeStoreParts { Main = FakeMessageStore.Make(Main) });
        context.Navigate("studio/wolverine?mtenant=green");

        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.FindAll("input#ms-wolverine-tenant-other").Should().ContainSingle());
        selector.Find("input#ms-wolverine-tenant-other").GetAttribute("value").Should().Be("green");
        selector.Find("select#ms-wolverine-tenant option[selected]").TextContent.Should().Be("Other…");
    }

    [Fact]
    public void One_store_is_a_label_and_no_picker_and_no_store_is_the_selectors_own_state_and_no_tenant_control()
    {
        using WolverineShellContext one = new(new FakeStoreParts { Main = FakeMessageStore.Make(Main) });
        one.Navigate("studio/wolverine");

        IRenderedComponent<WolverineStoreSelector> selector = one.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.Markup.Should().Contain("app/wolverine"));
        selector.FindAll("select#ms-wolverine-store-select").Should().BeEmpty();

        using WolverineShellContext none = new(new FakeStoreParts());
        none.Navigate("studio/wolverine");

        IRenderedComponent<WolverineStoreSelector> empty = none.Render<WolverineStoreSelector>();

        empty.WaitForAssertion(() => empty.Find(".ms-scope-unavailable").TextContent.Should().Be("No message store"));
        empty.Find(".ms-scope-unavailable").GetAttribute("role").Should().Be("status");
        empty.FindAll("select, input").Should().BeEmpty();
    }

    [Fact]
    public void A_tenant_only_visitor_who_reached_a_store_by_its_address_sees_the_store_and_the_tenant_control_and_not_no_message_store()
    {
        using WolverineShellContext context = new(Tenanted(), static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource.TenantId == "red");
        context.Navigate("studio/wolverine/dead-letters?mstore=" + Uri.EscapeDataString(Main) + "&mtenant=red");

        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-tenant").Should().ContainSingle());
        context.Services.GetRequiredService<WolverineState>().AvailableStores.Should().BeEmpty("the visitor is allowed no whole store and no store that is one tenant's alone: none is listed");
        selector.FindAll(".ms-scope-unavailable").Should().BeEmpty("a store is in scope");
        selector.Markup.Should().NotContain("No message store");
        selector.Find(".ms-header-control span[title]").TextContent.Should().Be("app/wolverine", "a store in scope that is not listed is drawn as the one-store branch draws a store");
        selector.Find(".ms-header-control span[title]").GetAttribute("title").Should().Be(Main, "the whole address is the title");
        selector.FindAll("select#ms-wolverine-tenant option").Select(static x => x.TextContent).Should().Equal("red", "Other…");
        selector.Find("select#ms-wolverine-tenant option[selected]").TextContent.Should().Be("red");
    }

    [Fact]
    public async Task A_tenant_only_visitors_list_has_no_all_tenants_and_typing_another_tenant_they_may_read_keeps_the_store_while_a_visitor_whose_store_is_listed_still_has_all_tenants()
    {
        using WolverineShellContext tenantOnly = new(Tenanted(), static o => o.StoreAuthorizationPolicy = "stores");
        tenantOnly.Authorization.Allow(static resource => resource.TenantId is "red" or "blue");
        tenantOnly.Navigate("studio/wolverine/dead-letters?mstore=" + Uri.EscapeDataString(Main) + "&mtenant=red");
        IRenderedComponent<WolverineStoreSelector> selector = tenantOnly.Render<WolverineStoreSelector>();
        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-tenant").Should().ContainSingle());
        WolverineState state = tenantOnly.Services.GetRequiredService<WolverineState>();

        // "All tenants" is a whole-store read, which this visitor is refused: choosing it would put the store out of scope under them, so it is not offered.
        selector.FindAll("select#ms-wolverine-tenant option").Select(static x => x.TextContent).Should().NotContain("All tenants");
        state.AvailableStores.Should().BeEmpty();

        await selector.Find("select#ms-wolverine-tenant").ChangeAsync(" (other)");
        await selector.Find("input#ms-wolverine-tenant-other").ChangeAsync("blue");

        selector.WaitForAssertion(() => tenantOnly.CurrentUri.Should().Contain("mtenant=blue"));
        state.Status.Should().Be(WolverineScopeStatus.Ready);
        state.ActiveStore!.Store.Should().Be(Main, "the store stays in scope");
        selector.FindAll(".ms-scope-unavailable").Should().BeEmpty();
        selector.FindAll("select#ms-wolverine-tenant").Should().ContainSingle("the tenant control stays");

        using WolverineShellContext listed = new(Tenanted());
        listed.Navigate("studio/wolverine");
        IRenderedComponent<WolverineStoreSelector> whole = listed.Render<WolverineStoreSelector>();
        whole.WaitForAssertion(() => whole.FindAll("select#ms-wolverine-tenant option").Select(static x => x.TextContent).Should().Equal("All tenants", "blue", "red", "Other…"));
    }

    [Fact]
    public void A_visitor_a_policy_allows_one_tenant_is_offered_that_tenant_and_not_the_others()
    {
        using WolverineShellContext context = new(Tenanted(), static o => o.StoreAuthorizationPolicy = "stores");
        context.Authorization.Allow(static resource => resource.TenantId is null or "red");
        context.Navigate("studio/wolverine");

        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-tenant option").Select(static x => x.TextContent).Should().Equal("All tenants", "red", "Other…"));
    }

    [Fact]
    public async Task Picking_a_store_moves_the_scope_and_writes_it_to_the_address_and_a_value_the_listing_does_not_carry_changes_nothing()
    {
        using WolverineShellContext context = new(Two());
        context.Navigate("studio/wolverine");
        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();
        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-store-select option").Should().HaveCount(2));

        await selector.Find("select#ms-wolverine-store-select").ChangeAsync(Billing);

        selector.WaitForAssertion(() => context.CurrentUri.Should().Contain("mstore=" + Uri.EscapeDataString(Billing)));
        context.Services.GetRequiredService<WolverineState>().ActiveStore!.Store.Should().Be(Billing);

        await selector.Find("select#ms-wolverine-store-select").ChangeAsync("wolverinedb://postgresql/localhost/elsewhere/wolverine");

        context.Services.GetRequiredService<WolverineState>().ActiveStore!.Store.Should().Be(Billing, "a change event's value comes from the browser");
    }

    [Fact]
    public void The_address_a_pasted_link_names_is_taken_and_not_rewritten_to_the_first_store()
    {
        using WolverineShellContext context = new(Two());
        context.Navigate("studio/wolverine?mstore=" + Uri.EscapeDataString(Billing) + "&mtenant=red");

        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.Find("option[selected]").GetAttribute("value").Should().Be(Billing));
        selector.Find("select#ms-wolverine-tenant").GetAttribute("value").Should().Be("red");
        context.CurrentUri.Should().Contain("mstore=" + Uri.EscapeDataString(Billing)).And.Contain("mtenant=red");
    }
}
