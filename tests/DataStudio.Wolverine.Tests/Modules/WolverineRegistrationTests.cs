using DataStudio.Services.Settings;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DataStudio.Wolverine.Tests.Modules;

/// <summary>
/// <c>AddWolverine()</c> (D57): what it registers, that calling it twice changes nothing, that its options are validated, and that it connects to, starts and runs nothing in a host that is never started.
/// </summary>
public class WolverineRegistrationTests
{
    [Fact]
    public void The_module_and_its_options_and_catalog_are_registered()
    {
        using ServiceProvider host = WolverineHost.Build();

        host.GetServices<IStudioModule>().Should().ContainSingle().Which.Should().BeOfType<WolverineModule>().Which.Key.Should().Be("wolverine");
        host.GetRequiredService<IOptions<WolverineModuleOptions>>().Value.Should().NotBeNull();
        host.GetRequiredService<WolverineStoreCatalog>().Should().BeSameAs(host.GetRequiredService<WolverineStoreCatalog>());
    }

    [Fact]
    public void Registering_the_module_puts_no_time_provider_in_the_hosts_container_and_a_hosts_own_registration_after_it_wins()
    {
        using ServiceProvider none = WolverineHost.Build();

        none.GetService<TimeProvider>().Should().BeNull("registering Data Studio must not change the host: the module takes the host's clock when it has one and the system's otherwise");

        FixedTimeProvider fake = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        using ServiceProvider host = WolverineHost.Build(registerAfter: services => services.TryAddSingleton<TimeProvider>(fake));

        host.GetRequiredService<TimeProvider>().Should().BeSameAs(fake, "a TryAdd of the module's would have swallowed the host's own");
        using IServiceScope scope = host.CreateScope();

        // The services that read a clock take the host's when it has one: the field each keeps is that very object.
        Clock(scope.ServiceProvider.GetRequiredService<WolverineStuckMessagesService>()).Should().BeSameAs(fake);
        Clock(scope.ServiceProvider.GetRequiredService<WolverineScheduledMessagesService>()).Should().BeSameAs(fake);
        Clock(scope.ServiceProvider.GetRequiredService<WolverineNodesService>()).Should().BeSameAs(fake);

        // A host with no clock resolves the same services, on the system's.
        using IServiceScope bare = none.CreateScope();

        Clock(bare.ServiceProvider.GetRequiredService<WolverineStuckMessagesService>()).Should().BeSameAs(TimeProvider.System);
        Clock(bare.ServiceProvider.GetRequiredService<WolverineScheduledMessagesService>()).Should().BeSameAs(TimeProvider.System);
        Clock(bare.ServiceProvider.GetRequiredService<WolverineNodesService>()).Should().BeSameAs(TimeProvider.System);
    }

    private static TimeProvider Clock(object service) =>
        (TimeProvider) service.GetType().GetField("time", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(service)!;

    [Fact]
    public void Calling_it_twice_registers_one_module_and_one_validation()
    {
        using ServiceProvider once = WolverineHost.Build();
        using ServiceProvider twice = WolverineHost.Build(calls: 2);

        twice.GetServices<IStudioModule>().Should().ContainSingle();
        twice.GetServices<IValidateOptions<WolverineModuleOptions>>().Should().ContainSingle();
        twice.GetServices<IValidateOptions<WolverineModuleOptions>>().Count().Should().Be(once.GetServices<IValidateOptions<WolverineModuleOptions>>().Count());
        twice.GetServices<IStudioModule>().Count().Should().Be(once.GetServices<IStudioModule>().Count());
    }

    [Fact]
    public void A_null_builder_is_refused()
    {
        FluentActions.Invoking(() => WolverineDataStudioBuilderExtensions.AddWolverine(null!)).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void The_options_default_to_no_capability_no_policy_and_thirty_seconds()
    {
        WolverineModuleOptions options = new();

        options.ReadOnly.Should().BeFalse();
        options.StoreAuthorizationPolicy.Should().BeNull();
        options.WriteAuthorizationPolicy.Should().BeNull();
        options.QueryTimeout.Should().Be(TimeSpan.FromSeconds(30));
        options.Capabilities.ReplayDeadLetters.Should().BeFalse();
        options.Capabilities.DiscardDeadLetters.Should().BeFalse();
    }

    [Fact]
    public void None_is_nothing_and_All_is_every_capability()
    {
        WolverineCapabilities.None().Should().BeEquivalentTo(new WolverineCapabilities());
        WolverineCapabilities.All().Should().BeEquivalentTo(new WolverineCapabilities { ReplayDeadLetters = true, DiscardDeadLetters = true });
    }

    [Fact]
    public void Null_capabilities_are_refused_with_the_way_to_say_none()
    {
        using ServiceProvider host = WolverineHost.Build(static options => options.Capabilities = null!);

        FluentActions.Invoking(() => host.GetRequiredService<IOptions<WolverineModuleOptions>>().Value)
            .Should().Throw<OptionsValidationException>()
            .Which.Message.Should().Contain("WolverineModuleOptions.Capabilities cannot be null: use new WolverineCapabilities() for none, or WolverineCapabilities.All()");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    [InlineData(600_001)]
    [InlineData(-1)]
    public void A_query_timeout_outside_one_second_to_ten_minutes_is_refused(int milliseconds)
    {
        using ServiceProvider host = WolverineHost.Build(options => options.QueryTimeout = TimeSpan.FromMilliseconds(milliseconds));

        FluentActions.Invoking(() => host.GetRequiredService<IOptions<WolverineModuleOptions>>().Value)
            .Should().Throw<OptionsValidationException>()
            .Which.Message.Should().Contain("WolverineModuleOptions.QueryTimeout must be between one second and ten minutes");
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(30_000)]
    [InlineData(600_000)]
    public void A_query_timeout_inside_the_bounds_is_accepted(int milliseconds)
    {
        using ServiceProvider host = WolverineHost.Build(options => options.QueryTimeout = TimeSpan.FromMilliseconds(milliseconds));

        host.GetRequiredService<IOptions<WolverineModuleOptions>>().Value.QueryTimeout.Should().Be(TimeSpan.FromMilliseconds(milliseconds));
    }

    /// <summary>The module changes nothing of the host: its one hosted service is the startup guard, which starts nothing, and in a container with no Wolverine its catalog says so without starting anything.</summary>
    [Fact]
    public void Registering_connects_nothing_and_starts_nothing_in_a_host_that_never_starts()
    {
        using ServiceProvider without = WolverineHost.Build(calls: 0);
        using ServiceProvider with = WolverineHost.Build();

        with.GetServices<IHostedService>().Select(static x => x.GetType()).Except(without.GetServices<IHostedService>().Select(static x => x.GetType()))
            .Should().ContainSingle().Which.Should().Be<DataStudio.Wolverine.Internal.WolverineStartupGuard>("the module's only hosted service is its startup guard (D57)");

        // Resolving and asking the catalog reads the container for a Wolverine runtime and finds none: no connection, no store, nothing started.
        WolverineStoreList list = with.GetRequiredService<WolverineStoreCatalog>().Stores();

        list.State.Should().Be(WolverineHostState.NoWolverine);
        list.Stores.Should().BeEmpty();
    }
}
