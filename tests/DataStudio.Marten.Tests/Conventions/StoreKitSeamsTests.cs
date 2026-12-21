using System.Reflection;

using DataStudio.Marten.Components.Slots;
using DataStudio.Marten.Services;
using DataStudio.StoreKit;

using DataStudio.Postgres.Services.Settings;

using Marten;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The seams the Marten module gives the store kit (3.0, P301-F1): its routes, its slots and its settings. None of them changes an address, a word or a rendering the module had before.
/// </summary>
public class StoreKitSeamsTests
{
    /// <summary>Every route the link classes held as a constant is the same address as a property over the kit's routes: the module's segment, spelled once.</summary>
    [Fact]
    public void The_link_routes_are_the_addresses_they_always_were()
    {
        EventLinks.StreamsRoute.Should().Be("marten/events/streams");
        EventLinks.StreamDetailRoute.Should().Be("marten/events/streams/s");
        EventLinks.StreamStepperRoute.Should().Be("marten/events/streams/step");
        EventLinks.FeedRoute.Should().Be("marten/events/feed");
        EventLinks.EventTypesRoute.Should().Be("marten/events/types");
        EventLinks.EventFlowRoute.Should().Be("marten/events/flow");
        EventLinks.ProjectionsRoute.Should().Be("marten/projections");
        EventLinks.DeadLettersRoute.Should().Be("marten/events/dead-letters");
        EventLinks.QueryRoute.Should().Be("postgres/query");
        DocumentLinks.Root.Should().Be("marten/documents");
        MartenDescriptor.StoresRoute.Should().Be("marten/stores");
        MartenDescriptor.TenantsRoute.Should().Be("marten/tenants");
        MartenDescriptor.DeadLettersBadge.Should().Be("dead-letters");
        MartenDescriptor.ProjectionsBadge.Should().Be("projections");
        StoreRoutes.Page("projections").Should().Be(MartenRoutes.Page("projections"));
    }

    /// <summary>One store module serves the kit in a process (D51): the same assignment is a no-op and another one is refused.</summary>
    [Fact]
    public void The_routes_are_assigned_once_and_a_second_module_is_refused()
    {
        StoreRoutes.Configure("marten", "postgres");

        Action other = () => StoreRoutes.Configure("fisher", "sqlite");

        other.Should().Throw<InvalidOperationException>().WithMessage("*one store module serves the kit in a process*");
        StoreRoutes.Root.Should().Be("marten");
        StoreRoutes.PagesSegment.Should().Be("postgres");
    }

    /// <summary>The descriptor's sidebar is the one it always drew: the kit's entries composed with the module's own, in the same order, at the same addresses.</summary>
    [Fact]
    public void The_sidebar_is_unchanged_by_the_kits_navigation_helper()
    {
        IReadOnlyList<DataStudio.Services.Settings.StudioNavSection> sections =
            MartenDescriptor.Instance.Navigation(MartenSettings.Of(new MartenOptions()));

        sections.Select(static x => x.Title).Should().Equal("Data", "Database", "Events", "Operations", "System");

        sections[0].Items.Select(static x => (x.Label, x.Route)).Should().Equal(
            ("Overview", "marten"),
            ("Stores", "marten/stores"),
            ("Tenants", "marten/tenants"),
            ("Documents", "marten/documents"),
            ("Query", "postgres/query"),
            ("Plan", DataStudio.Postgres.Services.Query.PlanLinks.Route));
        sections[0].Items[0].Exact.Should().BeTrue();
        sections[0].Items[1].ShownWhen.Should().Be(DataStudio.Database.Services.Live.DatabaseRailConditions.SeveralSources);
        sections[0].Items[2].ShownWhen.Should().Be(DataStudio.Database.Services.Live.DatabaseRailConditions.TenantSelector);

        sections[2].Items.Select(static x => (x.Label, x.Route, x.BadgeKey)).Should().Equal(
            ("Streams", "marten/events/streams", (string?) null),
            ("Feed", "marten/events/feed", null),
            ("Event types", "marten/events/types", null),
            ("Event flow", "marten/events/flow", null),
            ("Dead letters", "marten/events/dead-letters", "dead-letters"));
        sections[2].Items[4].IsShown.Should().NotBeNull("the dead-letter entry fails closed while the host hides the type");
        sections[3].Items.Single(static x => x.Label == "Projections").Route.Should().Be("marten/projections");
    }

    /// <summary>The kit's page assembly is served at the module's segment, beside the module's own.</summary>
    [Fact]
    public void The_store_kit_is_a_page_assembly_served_at_the_modules_segment()
    {
        DataStudio.Services.Settings.StudioPageAssembly kit = MartenDescriptor.Instance.PageAssemblies.Single(static x => x.CompileTimeRoot == "/store");

        kit.Assembly.Should().BeSameAs(typeof(StoreKitAssembly).Assembly);
        kit.ServedAt.Should().Be("marten");
    }

    /// <summary>Every slot the module fills declares exactly the parameters of the kit's contract for it, and the kit's <c>Parameters</c> names exactly the contract's parameters.</summary>
    [Fact]
    public void Every_slot_component_honours_the_kits_contract()
    {
        (string Slot, Type? Component, IReadOnlyDictionary<string, Type> Contract)[] contracts = [.. MartenStoreSlots.Instance.Contracts()];

        contracts.Should().HaveCount(6).And.OnlyContain(static x => x.Component != null, "the module fills every hole");

        foreach ((string slot, Type? component, IReadOnlyDictionary<string, Type> contract) in contracts)
        {
            typeof(IComponent).IsAssignableFrom(component).Should().BeTrue(slot + " is a component");

            Dictionary<string, Type> declared = component!.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(static x => x.GetCustomAttribute<ParameterAttribute>() is not null)
                .ToDictionary(static x => x.Name, static x => x.PropertyType, StringComparer.Ordinal);

            declared.Should().BeEquivalentTo(contract, slot + " declares exactly the parameters, with the types, of the kit's contract");
        }

        // The kit's own Parameters(...) of each slot names the same parameters: a page cannot pass one the contract lacks.
        (Type Slot, string Name)[] kits =
        [
            (typeof(StoreHealthBannerSlot), nameof(StoreSlots.HealthBanner)), (typeof(StoreOverviewHealthSlot), nameof(StoreSlots.OverviewHealth)),
            (typeof(StoresHealthCellSlot), nameof(StoreSlots.StoresHealthCell)), (typeof(DocumentsWhatIfSlot), nameof(StoreSlots.DocumentsWhatIf)),
            (typeof(ConfigurationAcceptedSlot), nameof(StoreSlots.ConfigurationAccepted)), (typeof(ConfigurationConnectionSlot), nameof(StoreSlots.ConfigurationConnection)),
        ];

        foreach ((Type kit, string name) in kits)
        {
            MethodInfo factory = kit.GetMethod("Parameters", BindingFlags.Public | BindingFlags.Static)!;
            object?[] arguments = [.. factory.GetParameters().Select(static x => x.HasDefaultValue ? x.DefaultValue : null)];
            IDictionary<string, object?> built = (IDictionary<string, object?>) factory.Invoke(null, arguments)!;
            IReadOnlyDictionary<string, Type> contract = (IReadOnlyDictionary<string, Type>) kit.GetProperty("Contract")!.GetValue(null)!;

            built.Keys.Order(StringComparer.Ordinal).Should().Equal(contract.Keys.Order(StringComparer.Ordinal), name + "'s Parameters(...) names every parameter of its contract and nothing else");
        }
    }

    /// <summary>A module with no slots is given none: every hole draws nothing.</summary>
    [Fact]
    public void A_module_with_no_slots_gets_none()
    {
        StoreSlots.None.Contracts().Should().OnlyContain(static x => x.Component == null);
    }

    /// <summary>The Marten settings answer the kit's: the host's lag thresholds mapped onto the kit's record, and the module's own store words.</summary>
    [Fact]
    public void The_Marten_settings_answer_the_store_kits_seam()
    {
        MartenOptions options = new();
        options.ProjectionThresholds["Orders"] = new ProjectionLagThreshold(10, 20);

        MartenSettings settings = MartenSettings.Of(options);

        settings.Should().BeAssignableTo<IStoreSettings>();

        settings.ProjectionLagThresholds.Should().ContainSingle().Which.Should().Be(new KeyValuePair<string, StoreLagThreshold>("Orders", new StoreLagThreshold(10, 20)));
        settings.ProjectionLagThresholds.Should().BeSameAs(settings.ProjectionLagThresholds, "the mapping is made once for the frozen thresholds");
        settings.StoreText.Should().BeSameAs(MartenStoreText.Instance);
    }

    /// <summary>
    /// 3.2.0: the projections seam keeps its five reads and nothing that operates the daemon - the page shows it and the
    /// application runs it. A member added here is a control coming back, which is a decision of its own, not a refactoring;
    /// and the seam inherits nothing, so no member can arrive through a base interface either.
    /// </summary>
    [Fact]
    public void The_projections_seam_declares_its_five_reads_and_nothing_else()
    {
        Type seam = typeof(IProjectionDataService);

        seam.GetInterfaces().Should().BeEmpty();
        seam.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(static x => x.Name)
            .Order(StringComparer.Ordinal)
            .Should().Equal(
                nameof(IProjectionDataService.DescribeRebuildAsync),
                nameof(IProjectionDataService.ExplainHighWaterAsync),
                nameof(IProjectionDataService.GetProjectionsAsync),
                nameof(IProjectionDataService.GetSummaryAsync),
                nameof(IProjectionDataService.SubscribeToLiveStateAsync));
    }

    /// <summary>The kit cannot name the engine's health history, so the number of samples a window is counted in is written once in the kit and held equal to the engine's here.</summary>
    [Fact]
    public void The_kits_history_capacity_is_the_engines()
    {
        DaemonThresholds.HistorySamples.Should().Be(DataStudio.Postgres.Services.Health.HealthHistory.Capacity);
    }

    /// <summary>The kit's seam is a service of the container: <c>IStoreSettings</c> resolves, and is the very object the module's other settings seams are.</summary>
    [Fact]
    public async Task The_store_kits_settings_are_registered_and_are_the_modules_one_settings_object()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddAuthorizationCore();
        services.AddMarten(static options => options.Connection("Host=marten-studio-registration.invalid;Database=none;Username=none;Password=none"));
        services.AddDataStudio().AddMarten();

        await using ServiceProvider provider = services.BuildServiceProvider();

        IStoreSettings store = provider.GetRequiredService<IStoreSettings>();

        store.Should().BeSameAs(provider.GetRequiredService<IStudioSettings>());
        store.Should().BeSameAs(provider.GetRequiredService<IStoreSettings>(), "a singleton");
    }

    /// <summary>
    /// A refused <c>AddMarten()</c> leaves nothing behind: the kit's routes are assigned after the one-database-module refusal in <c>AddMartenServices</c>, not before it. The values are the same in every host
    /// of the process, so the order is what the source says.
    /// </summary>
    [Fact]
    public void The_kits_routes_are_assigned_after_the_one_database_module_refusal()
    {
        string source = File.ReadAllText(RepositoryRoot.Combine("src", "DataStudio.Marten", "MartenDataStudioBuilderExtensions.cs"));

        int refusal = source.IndexOf("StudioCoreRegistration.Add(", StringComparison.Ordinal);
        int configure = source.IndexOf("StoreRoutes.Configure(", StringComparison.Ordinal);

        refusal.Should().BePositive();
        configure.Should().BeGreaterThan(refusal, "the refusal comes first, so a refused AddMarten() assigns no process-wide route");
    }

    /// <summary>Beside <c>AddPostgres()</c> the refusal is the one-database-module one, whatever the kit's routes hold.</summary>
    [Fact]
    public void A_refused_AddMarten_says_the_database_module_reason()
    {
        ServiceCollection services = new();
        services.AddDataStudio().AddPostgres();

        Action add = () => services.AddDataStudio().AddMarten();

        add.Should().Throw<InvalidOperationException>().Which.Message.Should().NotContain("kit's routes");
    }
}
