using System.Globalization;

using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Shared;

using Microsoft.AspNetCore.Components.Web;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// The shared menu: a native popover with <c>role="menu"</c>, one tab stop with a roving tabindex inside it,
/// Escape handing focus back to the button, and an offer that fails putting the failure on screen rather
/// than ending the circuit.
/// </summary>
public class MenuButtonTests
{
    private static IRenderedComponent<MenuButton> Render(
        StudioComponentContext context,
        IReadOnlyList<(string Label, string? Detail, Func<Task> OnSelect)> items,
        string elementId = "test-menu") =>
        context.Render<MenuButton>(parameters => parameters
            .Add(x => x.ElementId, elementId)
            .Add(x => x.Label, "Copy from quartz.qrtz_triggers")
            .Add(x => x.Text, "Copy")
            .Add(x => x.ButtonClass, "ms-btn ms-btn-sm test-button")
            .Add(x => x.PopoverClass, "test-popover")
            .Add(x => x.Items, items));

    private static (string Label, string? Detail, Func<Task> OnSelect)[] ThreeItems(List<string> chosen) =>
    [
        ("First", "the first thing", () => { chosen.Add("first"); return Task.CompletedTask; }),
        ("Second", null, () => { chosen.Add("second"); return Task.CompletedTask; }),
        ("Third", "the third thing", () => { chosen.Add("third"); return Task.CompletedTask; }),
    ];

    [Fact]
    public void It_is_a_native_popover_menu_named_for_what_it_is_about()
    {
        using var context = new StudioComponentContext();

        var menu = Render(context, ThreeItems([]));

        IElement button = menu.Find("button.test-button");
        IElement popover = menu.Find(".test-popover");

        popover.GetAttribute("popover").Should().Be("auto", "light dismiss and Escape are the platform's");
        popover.GetAttribute("role").Should().Be("menu");
        popover.GetAttribute("aria-label").Should().Be("Copy from quartz.qrtz_triggers");
        popover.Id.Should().Be("test-menu");

        button.GetAttribute("popovertarget").Should().Be("test-menu");
        button.GetAttribute("aria-haspopup").Should().Be("menu");
        button.TextContent.Trim().Should().Be("Copy");

        menu.FindAll(".ms-menu-item").Should().OnlyContain(x => x.GetAttribute("role") == "menuitem" && x.GetAttribute("popovertargetaction") == "hide");
        menu.TextOfAll(".ms-menu-item-label").Should().Equal("First", "Second", "Third");
        menu.TextOfAll(".ms-menu-item-detail").Should().Equal(["the first thing", "the third thing"], "an item with no detail draws no empty line");
    }

    /// <summary>
    /// What the stylesheet's placement rests on: the button is the anchor of its own popover, by a name that is this
    /// instance's own, and the popover is inside the same wrapper as the button. A popover with no anchor is placed by the
    /// browser in the middle of the viewport (the Snapshot menu did that), and two menus on a page must never share a name.
    /// </summary>
    [Fact]
    public void The_button_is_the_anchor_of_its_own_popover_inside_one_wrapper()
    {
        using var context = new StudioComponentContext();

        var first = Render(context, ThreeItems([]), elementId: "first-menu");
        var second = Render(context, ThreeItems([]), elementId: "second.menu");

        IElement button = first.Find("button.test-button");
        IElement popover = first.Find(".test-popover");

        button.GetAttribute("style").Should().Be("anchor-name: --first-menu-button");
        popover.GetAttribute("style").Should().Be("position-anchor: --first-menu-button", "the popover is placed against that button");
        popover.ParentElement.Should().BeSameAs(button.ParentElement, "the button and its menu share one wrapper");
        popover.ParentElement!.ClassName.Should().Be("ms-menu-button");

        second.Find("button.test-button").GetAttribute("style").Should().Be(
            "anchor-name: --second-menu-button",
            "a name is a dashed identifier: what it cannot hold becomes a hyphen");
        second.Find(".test-popover").GetAttribute("style").Should().Be("position-anchor: --second-menu-button");
    }

    /// <summary>
    /// #99. A tabindex is markup, not text: in a culture whose minus sign is not the hyphen-minus (fi-FI writes U+2212) the items said
    /// <c>tabindex="−1"</c>, which a browser drops, so every item became a tab stop of its own.
    /// </summary>
    [Fact]
    public void A_tabindex_is_written_the_same_in_every_culture()
    {
        CultureInfo before = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fi-FI");
            CultureInfo.CurrentCulture.NumberFormat.NegativeSign.Should().NotBe("-", "the culture is the premise of the case");

            using var context = new StudioComponentContext();

            var menu = Render(context, ThreeItems([]));

            Tabindexes(menu).Should().Equal("0", "-1", "-1");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public async Task The_arrow_keys_home_and_end_move_the_roving_tabindex_and_the_focus()
    {
        using var context = new StudioComponentContext();

        var menu = Render(context, ThreeItems([]));

        Tabindexes(menu).Should().Equal("0", "-1", "-1");

        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown" });
        Tabindexes(menu).Should().Equal("-1", "0", "-1");

        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" });
        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" });
        Tabindexes(menu).Should().Equal(["-1", "-1", "0"], "the top wraps round to the bottom");

        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "Home" });
        Tabindexes(menu).Should().Equal("0", "-1", "-1");

        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "End" });
        Tabindexes(menu).Should().Equal("-1", "-1", "0");

        FocusedIds(context).Should().Equal("test-menu-item-1", "test-menu-item-0", "test-menu-item-2", "test-menu-item-0", "test-menu-item-2");
    }

    [Fact]
    public async Task Escape_hands_focus_back_to_the_button_and_the_next_opening_starts_at_the_top()
    {
        using var context = new StudioComponentContext();

        var menu = Render(context, ThreeItems([]));

        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "End" });
        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });

        FocusedIds(context)[^1].Should().Be(menu.Find("button.test-button").Id, "a keyboard user is left where they started");
        Tabindexes(menu).Should().Equal("0", "-1", "-1");
    }

    [Fact]
    public async Task A_modified_key_and_tab_are_left_alone()
    {
        using var context = new StudioComponentContext();

        var menu = Render(context, ThreeItems([]));

        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown", CtrlKey = true });
        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "Tab" });

        Tabindexes(menu).Should().Equal("0", "-1", "-1");
        FocusedIds(context).Should().BeEmpty();
    }

    [Fact]
    public async Task The_button_reports_whether_the_menu_is_open_and_opening_focuses_the_first_item()
    {
        using var context = new StudioComponentContext();

        var menu = Render(context, ThreeItems([]));

        menu.Find("button.test-button").GetAttribute("aria-expanded").Should().Be("false");

        await menu.Find(".test-popover").TriggerEventAsync("ontoggle", EventArgs.Empty);
        menu.Find("button.test-button").GetAttribute("aria-expanded").Should().Be("true");
        FocusedIds(context).Should().Equal("test-menu-item-0");

        await menu.Find(".test-popover").TriggerEventAsync("ontoggle", EventArgs.Empty);
        menu.Find("button.test-button").GetAttribute("aria-expanded").Should().Be("false");
    }

    [Fact]
    public async Task Choosing_an_item_runs_that_item()
    {
        using var context = new StudioComponentContext();
        List<string> chosen = [];

        var menu = Render(context, ThreeItems(chosen));

        await menu.FindAll(".ms-menu-item")[1].ClickAsync(new MouseEventArgs());

        chosen.Should().Equal("second");
    }

    // ------------------------------------------------------------------------------------------------
    // UX3-DETAIL-STORE: an item that cannot be used is drawn, says why, and does nothing
    // ------------------------------------------------------------------------------------------------

    private static IRenderedComponent<MenuButton> RenderRefusing(StudioComponentContext context, List<string> chosen, params int[] disabled) =>
        context.Render<MenuButton>(parameters => parameters
            .Add(x => x.ElementId, "test-menu")
            .Add(x => x.Label, "More")
            .Add(x => x.Text, "More")
            .Add(x => x.PopoverClass, "test-popover")
            .Add(x => x.Items, ThreeItems(chosen))
            .Add(x => x.DisabledItems, disabled.ToHashSet()));

    [Fact]
    public void A_refused_item_is_aria_disabled_muted_and_names_no_popover_to_close()
    {
        using var context = new StudioComponentContext();

        var menu = RenderRefusing(context, [], 0);

        IElement refused = menu.FindAll(".ms-menu-item")[0];
        refused.GetAttribute("aria-disabled").Should().Be("true");
        refused.ClassList.Should().Contain("ms-menu-item-disabled");
        refused.HasAttribute("disabled").Should().BeFalse("a disabled button leaves the keyboard order; this one is reached and read");
        refused.HasAttribute("popovertarget").Should().BeFalse("a click, Enter or Space on it must not close the menu");
        refused.HasAttribute("popovertargetaction").Should().BeFalse();
        refused.QuerySelector(".ms-menu-item-detail")!.TextContent.Should().Be("the first thing", "the reason is its second line");

        IElement usable = menu.FindAll(".ms-menu-item")[2];
        usable.HasAttribute("aria-disabled").Should().BeFalse();
        usable.ClassList.Should().NotContain("ms-menu-item-disabled");
        usable.GetAttribute("popovertarget").Should().Be("test-menu");
    }

    [Fact]
    public async Task Selecting_a_refused_item_runs_nothing()
    {
        using var context = new StudioComponentContext();
        List<string> chosen = [];

        var menu = RenderRefusing(context, chosen, 0, 2);

        await menu.FindAll(".ms-menu-item")[0].ClickAsync(new MouseEventArgs());
        await menu.FindAll(".ms-menu-item")[2].ClickAsync(new MouseEventArgs());
        chosen.Should().BeEmpty();

        await menu.FindAll(".ms-menu-item")[1].ClickAsync(new MouseEventArgs());
        chosen.Should().Equal(["second"], "an item that is not refused still runs");
    }

    /// <summary>The refused item is a native button that stays in the arrow-key order: Enter and Space on it are the platform's click, which does nothing.</summary>
    [Fact]
    public async Task A_refused_item_stays_in_the_arrow_key_order_so_a_keyboard_user_hears_why()
    {
        using var context = new StudioComponentContext();

        var menu = RenderRefusing(context, [], 1);

        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown" });
        Tabindexes(menu).Should().Equal("-1", "0", "-1");
        menu.FindAll(".ms-menu-item")[1].TagName.Should().Be("BUTTON");
        menu.FindAll(".ms-menu-item")[1].GetAttribute("type").Should().Be("button");
        FocusedIds(context).Should().Equal("test-menu-item-1");
    }

    [Fact]
    public async Task An_item_that_fails_puts_the_failure_on_screen_instead_of_ending_the_circuit()
    {
        using var context = new StudioComponentContext();

        var menu = Render(context, [("Explode", null, static () => Task.FromException(new InvalidOperationException("the clipboard is on fire")))]);

        await menu.Find(".ms-menu-item").ClickAsync(new MouseEventArgs());

        context.Toasts.Messages.Should().ContainSingle(x => x.Message == "That did not work: InvalidOperationException was thrown. The server log says why.");
    }

    [Fact]
    public void Two_menus_that_name_no_id_never_share_one()
    {
        using var context = new StudioComponentContext();

        var first = context.Render<MenuButton>(parameters => parameters.Add(x => x.Items, ThreeItems([])));
        var second = context.Render<MenuButton>(parameters => parameters.Add(x => x.Items, ThreeItems([])));

        string firstId = first.Find("[popover]").Id!;
        string secondId = second.Find("[popover]").Id!;

        firstId.Should().NotBe(secondId);
        first.Find("button").GetAttribute("popovertarget").Should().Be(firstId);
        first.Find("[popover]").ClassList.Should().Contain("ms-menu-popover", "a menu whose caller names no classes still gets the shared look");
    }

    [Fact]
    public async Task Focus_is_a_courtesy_a_closed_circuit_does_not_turn_into_an_error()
    {
        using var context = new StudioComponentContext();
        context.JSInterop.SetupVoid("martenStudio.json.focusElement", _ => true)
            .SetException(new Microsoft.JSInterop.JSDisconnectedException("gone"));

        var menu = Render(context, ThreeItems([]));

        await menu.Find(".test-popover").KeyDownAsync(new KeyboardEventArgs { Key = "ArrowDown" });

        Tabindexes(menu).Should().Equal("-1", "0", "-1");
    }

    // ------------------------------------------------------------------------------------------------
    // UX3-SWEEP: an item runs as a handler of the menu's owner, so the owner is drawn after it
    // ------------------------------------------------------------------------------------------------

    /// <summary>A page that owns a menu: its one item changes the page's own state and asks for no render of its own.</summary>
    private sealed class OwnerPage : Microsoft.AspNetCore.Components.ComponentBase
    {
        private int chosen;

        [Microsoft.AspNetCore.Components.Parameter]
        public bool AsOwner { get; set; } = true;

        [Microsoft.AspNetCore.Components.Parameter]
        public Func<Task>? Offer { get; set; }

        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "output");
            builder.AddContent(1, "chosen:" + chosen);
            builder.CloseElement();

            builder.OpenComponent<MenuButton>(2);
            builder.AddAttribute(3, nameof(MenuButton.ElementId), "owner-menu");
            builder.AddAttribute(4, nameof(MenuButton.Items), (IReadOnlyList<(string Label, string? Detail, Func<Task> OnSelect)>)
            [
                ("Choose", null, async () =>
                {
                    chosen++;

                    if (Offer is { } offer)
                    {
                        await offer();
                        chosen += 10;
                    }
                }),
            ]);

            if (AsOwner)
            {
                builder.AddAttribute(5, nameof(MenuButton.Owner), this);
            }

            builder.CloseComponent();
        }
    }

    [Fact]
    public async Task An_item_of_a_menu_with_an_owner_draws_the_owner_right_after_the_click_with_no_wait()
    {
        using var context = new StudioComponentContext();

        var page = context.Render<OwnerPage>();
        page.Find("output").TextContent.Should().Be("chosen:0");

        await page.Find(".ms-menu-item").ClickAsync(new MouseEventArgs());

        page.Find("output").TextContent.Should().Be("chosen:1", "the owner was drawn for the click, as for a handler of its own");
    }

    [Fact]
    public async Task An_item_that_changes_state_after_an_await_draws_the_owner_again_when_it_completes()
    {
        using var context = new StudioComponentContext();
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var page = context.Render<OwnerPage>(parameters => parameters.Add(x => x.Offer, () => gate.Task));

        Task click = page.Find(".ms-menu-item").ClickAsync(new MouseEventArgs());

        page.Find("output").TextContent.Should().Be("chosen:1", "the part before the await is drawn at once");

        gate.SetResult();
        await click;

        page.Find("output").TextContent.Should().Be("chosen:11", "what the item changed after its await is drawn when it completes");
    }

    [Fact]
    public async Task A_menu_without_an_owner_draws_only_itself_and_the_item_still_runs()
    {
        using var context = new StudioComponentContext();

        var page = context.Render<OwnerPage>(parameters => parameters.Add(x => x.AsOwner, false));

        await page.Find(".ms-menu-item").ClickAsync(new MouseEventArgs());

        page.Find("output").TextContent.Should().Be("chosen:0", "this is the fault the owner removes: the item ran, the page was not drawn");

        page.Render();

        page.Find("output").TextContent.Should().Be("chosen:1", "the item did run: only the page's draw was missing");
    }

    [Fact]
    public async Task An_item_of_a_menu_with_an_owner_that_fails_still_puts_the_failure_on_screen()
    {
        using var context = new StudioComponentContext();

        var page = context.Render<OwnerPage>(parameters => parameters.Add(x => x.Offer, () => Task.FromException(new InvalidOperationException("the owner's item broke"))));

        await page.Find(".ms-menu-item").ClickAsync(new MouseEventArgs());

        context.Toasts.Messages.Should().ContainSingle(x => x.Message == "That did not work: InvalidOperationException was thrown. The server log says why.");
    }

    [Fact]
    public async Task A_refused_item_of_a_menu_with_an_owner_runs_nothing_and_draws_nothing()
    {
        using var context = new StudioComponentContext();
        List<string> chosen = [];
        OwnerProbe owner = new();

        var menu = context.Render<MenuButton>(parameters => parameters
            .Add(x => x.ElementId, "test-menu")
            .Add(x => x.Items, ThreeItems(chosen))
            .Add(x => x.DisabledItems, new HashSet<int> { 0 })
            .Add(x => x.Owner, owner));

        await menu.FindAll(".ms-menu-item")[0].ClickAsync(new MouseEventArgs());
        chosen.Should().BeEmpty();
        owner.Handled.Should().Be(0, "a refused item is never dispatched");

        await menu.FindAll(".ms-menu-item")[1].ClickAsync(new MouseEventArgs());
        chosen.Should().Equal("second");
        owner.Handled.Should().Be(1, "a usable item is dispatched through the owner, once");
    }

    /// <summary>An owner that counts what is dispatched through it.</summary>
    private sealed class OwnerProbe : Microsoft.AspNetCore.Components.IHandleEvent
    {
        public int Handled { get; private set; }

        public Task HandleEventAsync(Microsoft.AspNetCore.Components.EventCallbackWorkItem item, object? arg)
        {
            Handled++;
            return item.InvokeAsync(arg);
        }
    }

    private static List<string> Tabindexes(IRenderedComponent<MenuButton> menu) =>
        [.. menu.FindAll(".ms-menu-item").Select(x => x.GetAttribute("tabindex") ?? string.Empty)];

    private static List<string> FocusedIds(StudioComponentContext context) =>
        [.. context.JSInterop.Invocations["martenStudio.json.focusElement"].Select(x => (string)x.Arguments[0]!)];
}
