using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Services;
using DataStudio.Fisher.Tests.Support;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Services.Settings;
using DataStudio.StoreKit.Components.Slots;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Projections;
using DataStudio.StoreKit.Services.Settings;
using DataStudio.StoreKit.Services.Shapes;

namespace DataStudio.Fisher.Tests.Modules;

/// <summary>
/// What the Fisher module registers for the store kit (P402-0): the settings seam answered by the module's one options object, the routes, the slots, the module's own front doors and the eight
/// hooks - and what it does not yet register, the kit's own services and so its pages (decision O1).
/// </summary>
public class FisherStoreKitSeamsTests
{
    [Fact]
    public void The_kits_settings_are_the_one_object_that_answers_the_database_settings()
    {
        using ServiceProvider host = FisherHost.Build(options => options.RebuildShardTimeout = TimeSpan.FromMinutes(90));

        IStoreSettings store = host.GetRequiredService<IStoreSettings>();

        store.Should().BeSameAs(host.GetRequiredService<IDatabaseSettings>()).And.BeOfType<FisherSettings>();
        store.RebuildShardTimeout.Should().Be(TimeSpan.FromMinutes(90));
        store.ProjectionLagThresholds.Should().BeEmpty("the page's colours follow the thresholds Fisher stores per shard");
        store.StoreText.Should().BeSameAs(FisherStoreText.Instance);
    }

    [Fact]
    public void The_rebuild_timeout_defaults_to_an_hour_and_is_at_least_a_minute()
    {
        using (ServiceProvider host = FisherHost.Build())
        {
            host.GetRequiredService<IStoreSettings>().RebuildShardTimeout.Should().Be(TimeSpan.FromHours(1));
        }

        using ServiceProvider tooShort = FisherHost.Build(options => options.RebuildShardTimeout = TimeSpan.FromSeconds(59));

        FluentActions.Invoking(() => tooShort.GetRequiredService<Microsoft.Extensions.Options.IOptions<FisherOptions>>().Value)
            .Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>()
            .Which.Message.Should().Contain("FisherOptions.RebuildShardTimeout must be at least one minute");
    }

    /// <summary>
    /// What the kit's routes hold once the module is registered. The module initializer of this suite (<c>StoreRoutesForFisherTests</c>) assigns the same values before any test runs, so this test passes
    /// whether or not <c>AddFisher</c> assigns them: that <c>AddFisher</c> does, and after the one-module refusal, is proven by the source check in
    /// <c>The_eight_hooks_are_called_in_order_and_the_kit_is_not_registered_by_the_module</c>. What this test pins is the values, and that another module's are refused.
    /// </summary>
    [Fact]
    public void The_kits_routes_hold_the_module_and_the_sqlite_segment_and_refuse_another_modules()
    {
        using ServiceProvider host = FisherHost.Build();

        StoreRoutes.Root.Should().Be("fisher");
        StoreRoutes.PagesSegment.Should().Be("sqlite");
        StoreRoutes.Configure("fisher", "sqlite");
        FluentActions.Invoking(() => StoreRoutes.Configure("marten", "postgres")).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void No_slot_is_filled_and_the_modules_own_front_doors_are_registered_scoped()
    {
        using ServiceProvider host = FisherHost.Build();
        using IServiceScope scope = host.CreateScope();

        host.GetRequiredService<StoreSlots>().Should().BeSameAs(StoreSlots.None);
        scope.ServiceProvider.GetRequiredService<FisherScope>().Should().BeSameAs(scope.ServiceProvider.GetRequiredService<FisherScope>());
        scope.ServiceProvider.GetRequiredService<FisherReadSession>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<FisherWriteGate>().Should().NotBeNull();
    }

    /// <summary>The kit's own registration, and so its pages' services, is the last step's (O1): until then a served kit page would throw at render.</summary>
    [Fact]
    public void The_kits_own_registration_is_not_called_yet()
    {
        using ServiceProvider host = FisherHost.Build();

        host.GetService<ShapeCheckCache>().Should().BeNull();
        host.GetService<StudioOperationTracker>().Should().BeNull();
        host.GetService<DaemonControlState>().Should().BeNull();
    }

    [Fact]
    public void The_eight_hooks_are_called_in_order_and_the_kit_is_not_registered_by_the_module()
    {
        string source = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Fisher", "Services", "FisherKitServices.cs"));
        string[] hooks = ["AddDocuments", "AddDocumentWrites", "AddEvents", "AddProjections", "AddTenants", "AddConfiguration", "AddShapes", "AddNavigation"];

        int previous = -1;
        foreach (string hook in hooks)
        {
            source.Should().Contain("static partial void " + hook + "(IServiceCollection services);");

            int call = source.IndexOf("        " + hook + "(services);", StringComparison.Ordinal);
            call.Should().BeGreaterThan(previous, hook + " is called after the one before it");
            previous = call;
        }

        string registration = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Fisher", "FisherDataStudioBuilderExtensions.cs"));
        registration.Should().Contain("StoreRoutes.Configure(FisherRoutes.Root, SqliteRoutes.Root);").And.Contain("FisherKitServices.Add(services);");
        registration.Should().NotContain("AddStoreKit(", "the kit is registered by the last step of the module (O1)");
        registration.IndexOf("SqliteCoreRegistration.Add(", StringComparison.Ordinal)
            .Should().BeLessThan(registration.IndexOf("StoreRoutes.Configure(", StringComparison.Ordinal), "the routes are assigned after the one-module refusal");
    }

    /// <summary>
    /// O13: the Marten module and the Fisher module refuse each other at the two markers each claims - the shell's registration marker and the core's source seam - in both orders, built here
    /// as the Marten module builds them (this suite has no reference to the Marten module, and the fence keeps it so).
    /// </summary>
    [Fact]
    public void A_Marten_registration_and_a_Fisher_registration_refuse_each_other_at_the_markers_in_both_orders()
    {
        StudioRegistrationMarker marten = new("marten", "the Marten module", "AddMarten()");

        // Marten first: the marker and the seam are its.
        ServiceCollection martenFirst = new();
        StudioRegistrationMarker.Claim(martenFirst, marten);
        StudioSourceSeamClaim.Claim(martenFirst, "AddMarten()", byModule: true, static (module, engine, later) => module + "/" + engine + "/" + later);

        FluentActions.Invoking(() => martenFirst.AddDataStudio().AddFisher())
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("AddFisher() was called in an application that already registered the Marten module with AddMarten()");

        // Fisher first, then the Marten module's marker.
        ServiceCollection fisherFirst = new();
        fisherFirst.AddDataStudio().AddFisher();

        FluentActions.Invoking(() => StudioRegistrationMarker.Claim(fisherFirst, marten))
            .Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("AddMarten() was called in an application that already registered the Fisher module with AddFisher()");
    }
}
