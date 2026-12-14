using Bunit;

using DataStudio.Database.Components.Shared;
using DataStudio.Database.Services;
using DataStudio.Postgres.Services.Postgres;
using DataStudio.Services;

namespace DataStudio.Postgres.Tests.Components;

/// <summary>
/// A capability the module does not offer at all (P402-K, REVIEW-4F F4): the guard refuses it as <c>NotOffered</c> whatever the master
/// switch says, and the component says only that it is not available here, with no property a host could set (D4).
/// </summary>
public class CapabilityNotOfferedTests
{
    /// <summary>One capability the Postgres module has no option for, and one it offers, so the test sees both sides of the line.</summary>
    private static readonly StudioCapability[] NotOffered =
    [
        StudioCapability.EditDocuments,
        StudioCapability.ManageDeadLetters,
        StudioCapability.RunLinqQueries,
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_capability_the_module_does_not_offer_is_refused_as_not_offered_with_read_only_on_and_off(bool readOnly)
    {
        PostgresOptions options = new() { Capabilities = PostgresCapabilities.All(), ReadOnly = readOnly };
        StudioCapabilityGuard guard = new(PostgresSettings.Of(options));

        foreach (StudioCapability capability in NotOffered)
        {
            PostgresSettings.Offered.Should().NotContain(capability);

            StudioCapabilityDeniedException denial = FluentActions.Invoking(() => guard.Require(capability))
                .Should().Throw<StudioCapabilityDeniedException>().Which;

            denial.Reason.Should().Be(CapabilityDenialReason.NotOffered, "turning ReadOnly off would not help, so it is refused before the master switch");
            denial.Capability.Should().Be(capability);
            denial.Message.Should().Be($"Data Studio refused '{capability}' because this module does not offer it.");
            denial.Message.Should().NotContain("Capabilities.", "there is no property to set").And.NotContain("ReadOnly");
            denial.CapabilityOption.Should().BeEmpty("the module has no such option, so 9202 names none");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_capability_the_module_does_not_offer_is_never_enabled_and_the_settings_are_not_asked(bool readOnly)
    {
        PostgresOptions options = new() { Capabilities = PostgresCapabilities.All(), ReadOnly = readOnly };
        StudioCapabilityGuard guard = new(PostgresSettings.Of(options));

        foreach (StudioCapability capability in NotOffered)
        {
            guard.IsEnabled(capability).Should().BeFalse(capability + " is not offered: IsEnabled answers false and does not ask the settings, whose IsConfigured throws for it");
        }

        guard.IsEnabled(StudioCapability.RunSql).Should().Be(!readOnly, "an offered capability still follows ReadOnly");
    }

    [Fact]
    public void An_offered_capability_keeps_its_two_reasons()
    {
        StudioCapabilityGuard off = new(PostgresSettings.Of(new PostgresOptions()));
        FluentActions.Invoking(() => off.Require(StudioCapability.RunSql)).Should().Throw<StudioCapabilityDeniedException>()
            .Which.Reason.Should().Be(CapabilityDenialReason.Disabled);

        StudioCapabilityGuard readOnly = new(PostgresSettings.Of(new PostgresOptions { Capabilities = PostgresCapabilities.All(), ReadOnly = true }));
        FluentActions.Invoking(() => readOnly.Require(StudioCapability.RunSql)).Should().Throw<StudioCapabilityDeniedException>()
            .Which.Reason.Should().Be(CapabilityDenialReason.ReadOnly);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_component_says_not_available_here_and_names_no_property_for_a_capability_the_module_does_not_offer(bool readOnly)
    {
        using PostgresComponentContext context = new();
        context.ShellOptions.ReadOnly = readOnly;

        IRenderedComponent<CapabilityDisabled> note = context.Render<CapabilityDisabled>(parameters => parameters
            .Add(x => x.Capability, nameof(StudioCapability.EditDocuments))
            .Add(x => x.Action, "Editing documents"));

        string text = note.Find(".ms-capability-disabled").TextContent;

        text.Should().Contain("Editing documents is not available here.");
        text.Should().NotContain("not enabled").And.NotContain("Capabilities").And.NotContain("All()").And.NotContain("ReadOnly");
        note.FindAll("code").Should().BeEmpty();
    }

    [Fact]
    public void The_component_still_names_the_property_for_an_offered_capability_that_is_off()
    {
        using PostgresComponentContext context = new();

        IRenderedComponent<CapabilityDisabled> note = context.Render<CapabilityDisabled>(parameters => parameters
            .Add(x => x.Capability, nameof(StudioCapability.RunSql))
            .Add(x => x.Action, "Running SQL"));

        note.Find(".ms-capability-disabled").TextContent.Should()
            .Contain("Running SQL is not enabled")
            .And.Contain("PostgresOptions.Capabilities.RunSql");
    }

    /// <summary>UX3-FINAL 7: a capability the module does not offer, where the page asks for a line, is one plain line with the same sentence and no box; one that is offered keeps the box and its property.</summary>
    [Fact]
    public void A_line_is_the_same_sentence_without_a_box_for_a_capability_the_module_does_not_offer_and_an_offered_one_keeps_its_box()
    {
        using PostgresComponentContext context = new();

        IRenderedComponent<CapabilityDisabled> line = context.Render<CapabilityDisabled>(parameters => parameters
            .Add(x => x.Capability, nameof(StudioCapability.ManageDeadLetters))
            .Add(x => x.Action, "Managing dead letters")
            .Add(x => x.Line, true));

        line.FindAll(".ms-alert").Should().BeEmpty("the line is not a box");
        AngleSharp.Dom.IElement note = line.Find(".ms-capability-disabled");
        note.TagName.Should().Be("P");
        note.TextContent.Should().Be("Managing dead letters is not available here.");

        IRenderedComponent<CapabilityDisabled> offered = context.Render<CapabilityDisabled>(parameters => parameters
            .Add(x => x.Capability, nameof(StudioCapability.RunSql))
            .Add(x => x.Action, "Running SQL")
            .Add(x => x.Line, true));

        offered.Find(".ms-alert .ms-capability-disabled, .ms-alert.ms-capability-disabled").TextContent.Should().Contain("PostgresOptions.Capabilities.RunSql", "a capability that is offered names the option a host sets, in its box");
    }
}
