using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Settings;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Services.Settings;
using DataStudio.StoreKit;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>The Fisher module's settings, capabilities and descriptor: what the SQLite pages it brings read, and what an authorization handler is shown.</summary>
public class FisherSettingsTests
{
    private static readonly StudioCapability[] NotOffered =
    [
        StudioCapability.ManageDeadLetters,
        StudioCapability.ViewDatabaseActivity,
        StudioCapability.RunLinqQueries,
    ];

    [Fact]
    public void Every_capability_the_module_offers_has_a_flag_and_every_other_one_is_off()
    {
        FisherCapabilities none = new();
        FisherCapabilities all = FisherCapabilities.All();

        FisherSettings.Offered.Should().HaveCount(11).And.OnlyHaveUniqueItems();

        foreach (StudioCapability offered in FisherSettings.Offered)
        {
            FisherSettings.IsConfigured(none, offered).Should().BeFalse(offered + " is off by default (D4)");
            FisherSettings.IsConfigured(all, offered).Should().BeTrue(offered + " is on in All()");
        }

        foreach (StudioCapability other in NotOffered)
        {
            FisherSettings.Offered.Should().NotContain(other);
            FisherSettings.IsConfigured(all, other).Should().BeFalse(other + " is not Fisher's: the store kit's pages ask about it without knowing the module, so it answers off, and never throws (O2)");
        }

        Enum.GetValues<StudioCapability>().Should().BeEquivalentTo([.. FisherSettings.Offered, .. NotOffered], "a capability added to the enum is placed here deliberately");
    }

    /// <summary>The three the store kit's pages ask about unguarded (the Dead letters, the Feed and the activity pages) answer off through the settings a page reads, on a host with every Fisher capability on.</summary>
    [Fact]
    public void The_capabilities_the_kit_asks_about_and_the_module_does_not_offer_are_off_even_with_everything_on()
    {
        using ServiceProvider host = FisherHost.Build(options => options.Capabilities = FisherCapabilities.All());
        using IServiceScope scope = host.CreateScope();
        StudioCapabilityGuard guard = scope.ServiceProvider.GetRequiredService<StudioCapabilityGuard>();

        foreach (StudioCapability other in NotOffered)
        {
            guard.IsEnabled(other).Should().BeFalse(other + " is asked by shared pages and is off");
            FluentActions.Invoking(() => guard.Require(other)).Should().Throw<StudioCapabilityDeniedException>();
        }

        guard.IsEnabled(StudioCapability.EditDocuments).Should().BeTrue();
    }

    [Fact]
    public void The_options_flags_match_the_offered_capabilities_one_for_one()
    {
        typeof(FisherCapabilities).GetProperties().Select(static x => x.Name).Should().BeEquivalentTo(FisherSettings.Offered.Select(static x => x.ToString()));
        typeof(FisherCapabilities).GetProperties().Should().OnlyContain(static x => x.PropertyType == typeof(bool));
        new FisherCapabilities().GetType().GetProperties().Select(static x => x.GetValue(new FisherCapabilities())).Should().OnlyContain(static x => (bool) x! == false);
    }

    [Fact]
    public void The_settings_read_the_options_live_and_name_the_Fisher_options()
    {
        using ServiceProvider host = FisherHost.Build(options =>
        {
            options.StoreAuthorizationPolicy = "Stores";
            options.WriteAuthorizationPolicy = "Writes";
            options.QueryTimeout = TimeSpan.FromSeconds(7);
            options.Capabilities = new FisherCapabilities { RunSql = true };
        });

        IDatabaseSettings settings = host.GetRequiredService<IDatabaseSettings>();

        settings.OptionsTypeName.Should().Be("FisherOptions");
        settings.CapabilitiesTypeName.Should().Be("FisherCapabilities");
        settings.ScopePolicy.Should().Be("Stores");
        settings.WritePolicy.Should().Be("Writes");
        settings.QueryTimeout.Should().Be(TimeSpan.FromSeconds(7));
        settings.IsConfigured(StudioCapability.RunSql).Should().BeTrue();
        settings.IsConfigured(StudioCapability.EditDocuments).Should().BeFalse();
        settings.BrowsableSchemas.Should().Equal("main");
        settings.IsDocumentTypeVisible.Should().BeNull();
        settings.ReadOnlyOptionName.Should().Be("FisherOptions.ReadOnly");
        settings.Text.Should().BeSameAs(FisherText.Instance);
    }

    [Fact]
    public void ReadOnly_is_either_switchs()
    {
        using ServiceProvider module = FisherHost.Build(options => options.ReadOnly = true);
        module.GetRequiredService<IDatabaseSettings>().ReadOnly.Should().BeTrue();
        module.GetRequiredService<IDatabaseSettings>().ReadOnlyOptionName.Should().Be("FisherOptions.ReadOnly");
    }

    [Fact]
    public void The_descriptor_is_the_fisher_module_serving_the_store_kits_pages_and_bringing_the_sqlite_pages_at_their_own_segment()
    {
        StudioDescriptor descriptor = FisherDescriptor.Instance;

        descriptor.Key.Should().Be("fisher");
        descriptor.ProductName.Should().Be("Fisher");
        descriptor.PagesSegment.Should().Be("sqlite", "the pages the module brings are served at the segment of the module that brings them (D51)");
        descriptor.PageAssemblies.Select(static x => x.Segment).Should().Equal("fisher", "fisher", "sqlite", "sqlite");
        descriptor.PageAssemblies[0].CompileTimeRoot.Should().Be("/fisher");
        descriptor.PageAssemblies[1].Assembly.Should().BeSameAs(typeof(StoreKitAssembly).Assembly);
        descriptor.PageAssemblies[1].CompileTimeRoot.Should().Be("/store", "the kit's pages are compiled at their own root and served at the module's segment");
        FisherDescriptor.Marker.Should().Be(new StudioRegistrationMarker("fisher", "the Fisher module", "AddFisher()"));
    }

    [Fact]
    public void The_resource_an_authorization_handler_is_shown_is_the_Fisher_stores_and_carries_the_tenant()
    {
        object resource = FisherDescriptor.Instance.CreateResource(new StudioScope("default", "app.db", "t1"), "EditDocuments");

        resource.Should().Be(new FisherStoreResource("default", "app.db", "t1", "EditDocuments"));
        FisherDescriptor.Instance.CreateResource(new StudioScope("default", "app.db", null), null).Should().Be(new FisherStoreResource("default", "app.db", null, null));
    }
}
