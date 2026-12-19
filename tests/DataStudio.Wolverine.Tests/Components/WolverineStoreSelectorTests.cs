using Bunit;

using DataStudio.Wolverine.Components.Layout;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>The header's store selector (D34, D57): a store is its kind and database and schema, a picker only from two stores, a tenant box that reads "All tenants" while empty, and an address that names the scope on screen.</summary>
public class WolverineStoreSelectorTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Billing = "wolverinedb://postgresql/localhost/billing/wolverine";

    private static FakeStoreParts Two() => new()
    {
        Main = FakeMessageStore.Make(Main),
        Ancillary = [FakeMessageStore.Make(Billing, MessageStoreRole.Ancillary, "red")],
    };

    [Fact]
    public void Two_stores_are_a_picker_of_kind_and_database_and_schema_with_the_one_in_scope_selected_and_an_empty_tenant_box()
    {
        using WolverineShellContext context = new(Two());
        context.Navigate("studio/wolverine");

        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.FindAll("select#ms-wolverine-store-select option").Should().HaveCount(2));
        selector.FindAll("select option").Select(static x => x.TextContent).Should().Equal("main: app/wolverine", "ancillary: billing/wolverine");
        selector.Find("option[selected]").GetAttribute("value").Should().Be(Main);
        selector.Find("input#ms-wolverine-tenant").GetAttribute("placeholder").Should().Be("All tenants");
        selector.Find("label[for=ms-wolverine-tenant]").TextContent.Should().Be("Tenant");
    }

    [Fact]
    public void One_store_is_a_label_and_no_picker_and_no_store_is_no_tenant_box()
    {
        using WolverineShellContext one = new(new FakeStoreParts { Main = FakeMessageStore.Make(Main) });
        one.Navigate("studio/wolverine");

        IRenderedComponent<WolverineStoreSelector> selector = one.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.Markup.Should().Contain("main: app/wolverine"));
        selector.FindAll("select").Should().BeEmpty();

        using WolverineShellContext none = new(new FakeStoreParts());
        none.Navigate("studio/wolverine");

        IRenderedComponent<WolverineStoreSelector> empty = none.Render<WolverineStoreSelector>();

        empty.FindAll("select, input").Should().BeEmpty();
    }

    [Fact]
    public void Picking_a_store_moves_the_scope_and_writes_it_to_the_address_and_a_value_the_listing_does_not_carry_changes_nothing()
    {
        using WolverineShellContext context = new(Two());
        context.Navigate("studio/wolverine");
        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();
        selector.WaitForAssertion(() => selector.FindAll("select option").Should().HaveCount(2));

        selector.Find("select").Change(Billing);

        selector.WaitForAssertion(() => context.CurrentUri.Should().Contain("mstore=" + Uri.EscapeDataString(Billing)));
        context.Services.GetRequiredService<WolverineState>().ActiveStore!.Store.Should().Be(Billing);

        selector.Find("select").Change("wolverinedb://postgresql/localhost/elsewhere/wolverine");

        context.Services.GetRequiredService<WolverineState>().ActiveStore!.Store.Should().Be(Billing, "a change event's value comes from the browser");
    }

    [Fact]
    public void Applying_a_typed_tenant_filters_the_scope_writes_it_to_the_address_and_emptying_it_removes_it()
    {
        using WolverineShellContext context = new(Two());
        context.Navigate("studio/wolverine");
        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();
        selector.WaitForAssertion(() => selector.FindAll("input#ms-wolverine-tenant").Should().ContainSingle());

        selector.Find("input#ms-wolverine-tenant").Input(" red ");
        selector.Find("button[aria-label='Apply tenant']").Click();

        selector.WaitForAssertion(() => context.CurrentUri.Should().Contain("mtenant=red"));
        context.Services.GetRequiredService<WolverineState>().Tenant.Should().Be("red");

        selector.Find("input#ms-wolverine-tenant").Input(string.Empty);
        selector.Find("input#ms-wolverine-tenant").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Enter" });

        selector.WaitForAssertion(() => context.CurrentUri.Should().NotContain("mtenant"));
        context.Services.GetRequiredService<WolverineState>().Tenant.Should().BeNull();
    }

    [Fact]
    public void The_address_a_pasted_link_names_is_taken_and_not_rewritten_to_the_first_store()
    {
        using WolverineShellContext context = new(Two());
        context.Navigate("studio/wolverine?mstore=" + Uri.EscapeDataString(Billing) + "&mtenant=red");

        IRenderedComponent<WolverineStoreSelector> selector = context.Render<WolverineStoreSelector>();

        selector.WaitForAssertion(() => selector.Find("option[selected]").GetAttribute("value").Should().Be(Billing));
        selector.Find("input#ms-wolverine-tenant").GetAttribute("value").Should().Be("red");
        context.CurrentUri.Should().Contain("mstore=" + Uri.EscapeDataString(Billing)).And.Contain("mtenant=red");
    }
}
