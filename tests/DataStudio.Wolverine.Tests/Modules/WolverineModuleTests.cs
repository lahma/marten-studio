using DataStudio.Services;
using DataStudio.Services.Settings;
using DataStudio.Wolverine.Services;

using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Tests.Modules;

/// <summary>
/// The Wolverine module as the shell composes it (D34, D57): pure, reading its options live, with one rail entry and no page yet, and accepted beside another module.
/// </summary>
public class WolverineModuleTests
{
    private static WolverineModule Module(WolverineModuleOptions? options = null) => new(Options.Create(options ?? new WolverineModuleOptions()));

    [Fact]
    public void It_says_who_it_is_and_where_its_pages_are()
    {
        WolverineModule module = Module();

        module.Key.Should().Be("wolverine");
        module.ProductName.Should().Be("Wolverine");
        module.HomeRoute.Should().Be("wolverine");
        module.PageAssemblies.Should().ContainSingle().Which.Should().Be(new StudioPageAssembly(typeof(WolverineModule).Assembly, "/wolverine"));
        module.PageAssemblies[0].Segment.Should().Be("wolverine");
        module.Summary.Should().Be("Dead letters, stuck and scheduled messages, and nodes of the application's Wolverine message stores.");
        module.AuditEventIds.Should().Be("9700-9704");
        module.Shortcuts.Should().BeEmpty();
        module.ScopeSelector.Should().Be<DataStudio.Wolverine.Components.Layout.WolverineStoreSelector>();
        module.HeaderSearch.Should().BeNull();
        module.CircuitHost.Should().BeNull();
        module.ScopeGate.Should().BeNull();
    }

    [Fact]
    public void Its_rail_has_one_section_with_the_message_stores_the_dead_letter_queue_the_stuck_and_scheduled_messages_the_nodes_and_the_handlers()
    {
        StudioNavSection section = Module().Navigation.Should().ContainSingle().Which;

        section.Title.Should().Be("Wolverine");
        section.Items.Select(static x => (x.Label, x.Route, x.Icon)).Should().Equal(
            ("Message stores", "wolverine", "grid"),
            ("Dead letter queue", "wolverine/dead-letters", "alert"),
            ("Stuck messages", "wolverine/stuck", "pulse"),
            ("Scheduled messages", "wolverine/scheduled", "list"),
            ("Nodes and agents", "wolverine/nodes", "flow"),
            ("Message handlers", "wolverine/handlers", "doc"));
    }

    [Fact]
    public void Its_capabilities_follow_the_options_live_and_name_the_options_that_switch_them_on()
    {
        WolverineModuleOptions options = new();
        WolverineModule module = Module(options);

        StudioModuleCapabilityGroup group = module.CapabilityGroups.Should().ContainSingle().Which;
        group.Name.Should().Be("writes");
        group.Capabilities.Select(static x => (x.Name, x.Option, x.Configured)).Should().Equal(
            ("ReplayDeadLetters", "WolverineModuleOptions.Capabilities.ReplayDeadLetters", false),
            ("DiscardDeadLetters", "WolverineModuleOptions.Capabilities.DiscardDeadLetters", false));

        options.Capabilities = WolverineCapabilities.All();

        module.CapabilityGroups[0].Capabilities.Select(static x => x.Configured).Should().Equal(true, true);
        module.AllCapabilitiesOption.Should().Be("WolverineCapabilities.All()");
    }

    [Fact]
    public void Its_own_read_only_switch_is_named_while_it_is_on()
    {
        WolverineModuleOptions options = new();
        WolverineModule module = Module(options);

        module.ReadOnlyOption.Should().BeNull();

        options.ReadOnly = true;

        module.ReadOnlyOption.Should().Be("WolverineModuleOptions.ReadOnly");
    }

    [Fact]
    public void The_shell_composes_it_beside_another_module_and_refuses_a_second_one_of_its_own_key()
    {
        StudioShellDescriptor descriptor = StudioModuleComposition.Compose([new OtherModule("kafka"), Module()]);

        descriptor.Modules.Select(static x => x.Key).Should().Equal("kafka", "wolverine");

        FluentActions.Invoking(() => StudioModuleComposition.Compose([Module(), Module()])).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void The_shell_refuses_another_module_that_claims_the_segment_wolverine_serves()
    {
        FluentActions.Invoking(() => StudioModuleComposition.Compose([new OtherModule("other", "/wolverine"), Module()])).Should().Throw<InvalidOperationException>();
    }

    /// <summary>A module of another package, with a key and a root of its own: this suite references no other module, so the module beside Wolverine's is this stand-in.</summary>
    private sealed class OtherModule(string key, string? root = null) : IStudioModule
    {
        public string Key => key;

        public string ProductName => key;

        public IReadOnlyList<StudioPageAssembly> PageAssemblies { get; } = [new(typeof(OtherModule).Assembly, root ?? "/" + key)];

        public IReadOnlyList<StudioNavSection> Navigation { get; } = [new StudioNavSection("Other " + key, [new StudioNavItem("Pages of " + key, key, "grid")])];

        public Type? ScopeSelector => null;

        public Type? HeaderSearch => null;

        public Type? CircuitHost => null;

        public Type? ScopeGate => null;

        public string HomeRoute => key;

        public string Summary => key;

        public string ExposedSentence => key;

        public IReadOnlyList<StudioModuleCapabilityGroup> CapabilityGroups { get; } = [];

        public string? AllCapabilitiesOption => null;

        public IReadOnlyList<StudioShortcutGroup> Shortcuts { get; } = [];

        public string AuditEventIds => string.Empty;
    }
}
