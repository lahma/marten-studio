using AngleSharp.Dom;

using Bunit;

using DataStudio.Components.Layout;
using DataStudio.Marten.Services;

using Microsoft.Extensions.DependencyInjection;
using DataStudio.Database.Services;

namespace DataStudio.Marten.Tests.Components;

/// <summary>
/// The chip in the header: what the studio is allowed to do to this process's Marten stores, said out
/// loud rather than discovered by clicking something that does nothing.
/// </summary>
public class CapabilityBannerTests
{
    [Fact]
    public void A_fresh_studio_reads_as_none_of_eight()
    {
        using var context = new StudioComponentContext();

        var banner = context.Render<CapabilityBanner>();

        banner.Find(".ms-chip").TextContent.Trim().Should().Be("0 of 8 capabilities");
    }

    [Fact]
    public void All_reads_as_eight_of_eight()
    {
        using var context = new StudioComponentContext().WithAllCapabilities();

        var banner = context.Render<CapabilityBanner>();

        banner.Find(".ms-chip").TextContent.Trim().Should().Be("8 of 8 capabilities");
    }

    /// <summary>
    /// The chip counts what is switched on in the host, not what this visitor may do, so its name says so - and begins with the visible text
    /// (axe: label-content-name-mismatch), which is what a voice command is matched against.
    /// </summary>
    [Fact]
    public void The_chips_name_begins_with_its_visible_text_and_says_what_it_counts()
    {
        using var context = new StudioComponentContext().WithAllCapabilities();

        var chip = context.Render<CapabilityBanner>().Find("button.ms-chip");

        chip.GetAttribute("aria-label").Should().Be("8 of 8 capabilities on in this host").And.StartWith(chip.TextContent.Trim());
        chip.GetAttribute("title").Should().Be(chip.GetAttribute("aria-label"));
    }

    /// <summary>
    /// The master switch is its own chip rather than "0 of 8": a read-only studio is a deliberate state,
    /// not eight switches that happen to be off.
    /// </summary>
    [Fact]
    public void ReadOnly_is_an_amber_chip_of_its_own_and_there_is_no_popover()
    {
        using var context = new StudioComponentContext().WithAllCapabilities();
        context.ShellOptions.ReadOnly = true;

        var banner = context.Render<CapabilityBanner>();

        var chip = banner.Find(".ms-chip");
        chip.TextContent.Trim().Should().Be("Read-only");
        chip.ClassList.Should().Contain("ms-chip-warning");
        chip.GetAttribute("title").Should().Contain("DataStudioOptions.ReadOnly");

        banner.FindAll("#ms-capability-popover").Should().BeEmpty();
    }

    /// <summary>
    /// A module's own switch turns only that module's capabilities off: the chip is not the shell's "Read-only", it counts the module's
    /// capabilities as effectively off, and the guard names the module's option (the shell's chip names the shell's).
    /// </summary>
    [Fact]
    public void A_modules_own_ReadOnly_turns_its_capabilities_off_and_is_not_the_shells_chip()
    {
        using var context = new StudioComponentContext().WithAllCapabilities();
        context.Options.ReadOnly = true;

        var banner = context.Render<CapabilityBanner>();

        banner.Find(".ms-chip").TextContent.Trim().Should().StartWith("0 of 8");
        banner.FindAll(".ms-capability-on").Should().BeEmpty("every one of the module's rows is off while its own switch is on");
        context.Services.GetRequiredService<DataStudio.Postgres.Services.Settings.IStudioSettings>().ReadOnlyOptionName.Should().Be("MartenOptions.ReadOnly");
    }

    /// <summary>
    /// The chip's one template names the switch that is on, a module's own included: under the module's first group a line says so, and while the
    /// module's switch is off the line is not drawn. The module's own "<c>All()</c> turns every capability of this module on" line is drawn only
    /// while no read-only switch is on, since while one is the line is false.
    /// </summary>
    [Fact]
    public void A_modules_own_ReadOnly_is_named_under_its_first_group_and_only_while_it_is_on()
    {
        using var on = new StudioComponentContext().WithAllCapabilities();
        on.Options.ReadOnly = true;

        var banner = on.Render<CapabilityBanner>();

        banner.TextOfAll(".ms-popover-title").Should().Equal("Marten: reads authorized like writes", "Marten: mutating operations");
        banner.TextOfAll(".ms-popover-footnote").Should().Contain(static x => x.Contains("MartenOptions.ReadOnly is true, so every capability of this module is off.", StringComparison.Ordinal));
        banner.TextOfAll(".ms-popover-footnote").Should().NotContain(static x => x.Contains("turns every capability of this module on", StringComparison.Ordinal));

        using var off = new StudioComponentContext().WithAllCapabilities();

        var footnotes = off.Render<CapabilityBanner>().TextOfAll(".ms-popover-footnote");
        footnotes.Should().NotContain(static x => x.Contains("is true, so every capability of this module is off", StringComparison.Ordinal));
        footnotes.Should().ContainSingle(static x => x.Contains("MartenCapabilities.All() turns every capability of this module on", StringComparison.Ordinal));
    }

    /// <summary>
    /// The module's "<c>All()</c> turns every capability of this module on" line, in each of the four states of the two read-only switches: drawn
    /// only with neither on. The shell's switch draws no popover at all, and the module's own draws the switch line instead of this one.
    /// </summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void The_all_line_is_drawn_only_while_no_read_only_switch_is_on(bool moduleReadOnly, bool shellReadOnly, bool drawn)
    {
        using var context = new StudioComponentContext().WithAllCapabilities();
        context.Options.ReadOnly = moduleReadOnly;
        context.ShellOptions.ReadOnly = shellReadOnly;

        var banner = context.Render<CapabilityBanner>();

        var lines = banner.FindAll(".ms-popover-footnote").Select(static x => x.TextContent)
            .Where(static x => x.Contains("turns every capability of this module on", StringComparison.Ordinal)).ToList();

        lines.Should().HaveCount(drawn ? 1 : 0);
    }

    /// <summary>
    /// Every row names the exact property a host would have to set (D4). "Not permitted" with nothing to
    /// act on is the failure mode of every feature-flagged admin UI.
    /// </summary>
    /// <summary>
    /// UX-6, U9: a viewer the write policy refuses everything saw "10 / 10 capabilities" (13 since 0.4) and read it as
    /// their own. The chip describes the studio's configuration, and the popover says so before it lists it -
    /// without trying to compute what this visitor may do, which the policies answer per call and scope.
    /// </summary>
    [Fact]
    public void The_popover_says_it_describes_the_studio_and_not_the_visitor()
    {
        using var context = new StudioComponentContext();
        context.Options.Capabilities = MartenCapabilities.All();

        var banner = context.Render<CapabilityBanner>();

        IElement lead = banner.Find("#ms-capability-popover > p");
        lead.ClassList.Should().Contain("ms-popover-lead", "it comes first, before either list");
        lead.TextContent.Trim().Should().Be("What this studio allows. Your account's policies decide what you may do.");
        banner.Find(".ms-chip").TextContent.Trim().Should().Be("8 of 8 capabilities", "the count itself is unchanged");
    }

    [Fact]
    public void The_popover_lists_every_capability_with_its_state_and_its_option_name()
    {
        using var context = new StudioComponentContext();
        context.Options.Capabilities.EditDocuments = true;

        var banner = context.Render<CapabilityBanner>();

        banner.FindAll(".ms-capability").Should().HaveCount(8);
        banner.TextOfAll(".ms-capability-option").Should().Equal(
            StudioCapabilityGuard.ReadsBeyondTheStore.Concat(StudioCapabilityGuard.Mutating)
                .Select(x => "MartenOptions.Capabilities." + x));

        var edit = banner.FindAll(".ms-capability").Single(x =>
            x.QuerySelector(".ms-capability-name")!.TextContent.Trim() == nameof(StudioCapability.EditDocuments));

        edit.ClassList.Should().Contain("ms-capability-on");
        edit.QuerySelector(".ms-capability-state")!.TextContent.Trim().Should().Be("on");

        banner.FindAll(".ms-capability-off").Should().HaveCount(7);
    }

    /// <summary>
    /// Two groups, because two kinds of switch: the console and the database browser change nothing, and
    /// a list headed "Marten: mutating operations" that held them would describe a narrower switch than the host set.
    /// </summary>
    [Fact]
    public void The_popover_groups_the_reads_beyond_the_store_apart_from_the_mutating_operations()
    {
        using var context = new StudioComponentContext();

        var banner = context.Render<CapabilityBanner>();

        banner.TextOfAll(".ms-popover-title").Should().Equal("Marten: reads authorized like writes", "Marten: mutating operations");

        var groups = banner.FindAll(".ms-capability-list");
        groups.Should().HaveCount(2);

        groups[0].QuerySelectorAll(".ms-capability-name").Select(static x => x.TextContent.Trim())
            .Should().Equal(
                nameof(StudioCapability.RunSql),
                nameof(StudioCapability.BrowseDatabase),
                nameof(StudioCapability.ViewDefinitions),
                nameof(StudioCapability.ViewDatabaseActivity),
                nameof(StudioCapability.RunLinqQueries));

        groups[1].QuerySelectorAll(".ms-capability-name").Select(static x => x.TextContent.Trim())
            .Should().HaveCount(3).And.Contain(nameof(StudioCapability.ManageDeadLetters))
            .And.NotContain(nameof(StudioCapability.RunSql))
            .And.NotContain(nameof(StudioCapability.BrowseDatabase))
            .And.NotContain(nameof(StudioCapability.ViewDefinitions));
    }

    /// <summary>The popover is the platform's, not a menu library's (AGENTS.md hard rule 3).</summary>
    [Fact]
    public void The_popover_is_the_native_one()
    {
        using var context = new StudioComponentContext();

        var banner = context.Render<CapabilityBanner>();

        banner.Find(".ms-chip").GetAttribute("popovertarget").Should().Be("ms-capability-popover");
        banner.Find("#ms-capability-popover").GetAttribute("popover").Should().Be("auto");
    }

    /// <summary>
    /// UX-7: an option's name may wrap after each of its dots - and only there, before the stylesheet's last
    /// resort - so a popover narrower than the name shows it whole on two lines rather than cutting it off.
    /// The break is a <c>&lt;wbr&gt;</c>, which adds no character: the name reads and copies as written.
    /// </summary>
    [Fact]
    public void An_option_name_may_wrap_after_its_dots_and_still_reads_whole()
    {
        using var context = new StudioComponentContext();

        var banner = context.Render<CapabilityBanner>();

        banner.Find("#ms-capability-popover").ClassList.Should().Contain("ms-capability-popover");

        IElement option = banner.FindAll(".ms-capability-option").Single(static x =>
            x.TextContent.EndsWith(nameof(StudioCapability.ManageDeadLetters), StringComparison.Ordinal));

        option.TextContent.Should().Be("MartenOptions.Capabilities.ManageDeadLetters");
        option.InnerHtml.Should().Be("MartenOptions.<wbr>Capabilities.<wbr>ManageDeadLetters");
    }
}
