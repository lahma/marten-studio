using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine;
using Wolverine.Runtime;

namespace DataStudio.Wolverine.Tests.Modules;

/// <summary>
/// The catalog's real reading, <c>WolverineRuntimeStoreParts</c>, against a real Wolverine with no persistence (no Docker): before the host has started nothing of Wolverine is resolved
/// and the catalog says that Wolverine has not started; once it has, the catalog is started and holds no store, because Wolverine's own null store is no store (D57, "The stores").
/// </summary>
public class WolverineRuntimeHostTests
{
    [Fact]
    public void Before_the_host_has_started_nothing_of_wolverine_is_resolved_and_the_catalog_says_not_started()
    {
        int built = 0;

        using ServiceProvider host = WolverineHost.Build(register: services =>
        {
            services.AddWolverine(static options => options.ServiceName = "wm-3");
            CountBuildsOfTheRuntime(services, () => built++);
        });

        WolverineStoreList list = host.GetRequiredService<WolverineStoreCatalog>().Stores();

        list.State.Should().Be(WolverineHostState.NotStarted);
        list.Stores.Should().BeEmpty();
        built.Should().Be(0, "asking before the host has started must not build Wolverine's singleton runtime, which sets Envelope.IdGenerator, creates a meter and logs");

        host.GetRequiredService<WolverineStoreCatalog>().Stores().State.Should().Be(WolverineHostState.NotStarted, "asking again changes nothing");
        built.Should().Be(0);
    }

    [Fact]
    public void Before_the_host_has_started_a_container_with_no_wolverine_says_so_from_its_registrations()
    {
        using ServiceProvider host = WolverineHost.Build();

        host.GetRequiredService<WolverineStoreCatalog>().Stores().State.Should().Be(WolverineHostState.NoWolverine);
    }

    [Fact]
    public async Task Once_a_wolverine_host_with_no_persistence_has_started_the_catalog_is_started_and_holds_no_store()
    {
        using IHost host = Host.CreateDefaultBuilder()
            .UseEnvironment(Environments.Production)
            .UseWolverine(static options =>
            {
                options.ServiceName = "wm-3";

                // No handler, so nothing to generate: Static says so, and no runtime compiler (WolverineFx.RuntimeCompilation) is needed.
                options.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Static;
            })
            .ConfigureServices(static services => RemoveTheShellsStartupGuard(services.AddDataStudio().AddWolverine().Services))
            .Build();

        WolverineStoreCatalog catalog = host.Services.GetRequiredService<WolverineStoreCatalog>();

        catalog.Stores().State.Should().Be(WolverineHostState.NotStarted);

        await host.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            WolverineStoreList list = catalog.Stores();

            list.State.Should().Be(WolverineHostState.Started);
            list.Stores.Should().BeEmpty("Wolverine's null store of an application with no durable messaging is no store");
            host.Services.GetRequiredService<IWolverineRuntime>().Should().NotBeNull();
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Replaces the runtime's registration with one that counts each time the container builds it, and builds it as it did.</summary>
    private static void CountBuildsOfTheRuntime(IServiceCollection services, Action built)
    {
        ServiceDescriptor original = services.Single(static x => x.ServiceType == typeof(IWolverineRuntime));
        Type implementation = original.ImplementationType ?? throw new InvalidOperationException("Wolverine registers its runtime by type");

        services.Remove(original);
        services.AddSingleton(typeof(IWolverineRuntime), provider =>
        {
            built();

            return ActivatorUtilities.CreateInstance(provider, implementation);
        });
    }

    /// <summary>The shell's own hosted service checks that the studio was mapped; a host with no endpoints has nothing to map, and this test is about the Wolverine module.</summary>
    private static void RemoveTheShellsStartupGuard(IServiceCollection services)
    {
        foreach (ServiceDescriptor descriptor in services.Where(static x => x.ServiceType == typeof(IHostedService) && x.ImplementationType?.Namespace == "DataStudio.Internal").ToList())
        {
            services.Remove(descriptor);
        }
    }
}
