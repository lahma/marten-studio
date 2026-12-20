using DataStudio.Wolverine.Services;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine;
using Wolverine.Configuration;
using Wolverine.Runtime.Handlers;

namespace DataStudio.Wolverine.Tests.Modules;

/// <summary>
/// The Message handlers page's real reading, <c>WolverineRuntimeHandlerParts</c>, against a real Wolverine handler graph (no Docker, and no host start: the graph is grouped, which is what discovers the chains, and nothing
/// is compiled or generated): the plain members it reads, a host with no handler and the assemblies it names, and a host with no Wolverine.
/// </summary>
public class WolverineRuntimeHandlerPartsTests
{
    private static IHost Build(Action<WolverineOptions> configure, Action<IServiceCollection>? services = null) => Host.CreateDefaultBuilder()
        .UseEnvironment(Environments.Production)
        .ConfigureServices(x => services?.Invoke(x))
        .UseWolverine(options =>
        {
            options.ServiceName = "wm-8";
            options.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Static;
            configure(options);
        })
        .Build();

    /// <summary>What discovery does when the host starts, without starting it: the handler calls are added to the graph and grouped into chains. Nothing is compiled or generated.</summary>
    private static void Group(IHost host, params (Type Handler, string Method)[] calls)
    {
        HandlerGraph graph = host.Services.GetRequiredService<HandlerGraph>();
        graph.AddRange(calls.Select(static x => new HandlerCall(x.Handler, x.Handler.GetMethod(x.Method)!)));
        graph.Group(host.Services.GetRequiredService<WolverineOptions>());
    }

    [Fact]
    public void The_chains_and_endpoints_of_a_real_handler_graph_are_read_from_their_plain_members()
    {
        using IHost host = Build(static options => options.Discovery.DisableConventionalDiscovery());
        Group(host, (typeof(PingWork), nameof(PingWork.Handle)), (typeof(OrderSaga), nameof(OrderSaga.Start)));

        WolverineHandlersSnapshot snapshot = new WolverineRuntimeHandlerParts(host.Services).Read();

        snapshot.Chains.Select(static x => x.MessageType).Should().BeEquivalentTo([typeof(Ping).FullName, typeof(OrderPlaced).FullName]);

        WolverineHandlerChain ping = snapshot.Chains.Single(static x => x.MessageType == typeof(Ping).FullName);
        ping.Handlers.Should().ContainSingle().Which.Should().Be(new WolverineHandlerMethod(typeof(PingWork).FullName!, nameof(PingWork.Handle)));
        ping.SagaType.Should().BeNull();
        ping.StickyEndpoints.Should().BeEmpty();

        WolverineHandlerChain order = snapshot.Chains.Single(static x => x.MessageType == typeof(OrderPlaced).FullName);
        order.SagaType.Should().Be(typeof(OrderSaga).FullName);
        order.Handlers.Select(static x => x.Method).Should().Contain(nameof(OrderSaga.Start));

        snapshot.Endpoints.Should().NotBeEmpty("Wolverine's local queues are endpoints");
        snapshot.Endpoints.Should().OnlyContain(static x => x.Uri.Length > 0 && x.Name.Length > 0 && x.Transport.Length > 0 && x.Mode.Length > 0);
        snapshot.SearchedAssemblies.Should().Contain(typeof(PingWork).Assembly.GetName().Name!);
    }

    [Fact]
    public void A_host_with_wolverine_and_no_handler_has_no_chain_and_names_the_assemblies_it_searched()
    {
        using IHost host = Build(static options => options.Discovery.DisableConventionalDiscovery());
        Group(host);

        WolverineHandlersSnapshot snapshot = new WolverineRuntimeHandlerParts(host.Services).Read();

        snapshot.Chains.Should().BeEmpty();
        snapshot.SearchedAssemblies.Should().NotBeEmpty();
    }

    [Fact]
    public void The_http_endpoints_are_the_routes_whose_metadata_holds_a_wolverine_chain()
    {
        List<Microsoft.AspNetCore.Http.Endpoint> routes = [];
        using IHost host = Build(static options => options.Discovery.DisableConventionalDiscovery(), x => x.AddSingleton<EndpointDataSource>(_ => new DefaultEndpointDataSource(routes)));
        Group(host, (typeof(PingWork), nameof(PingWork.Handle)));
        IChain chain = host.Services.GetRequiredService<HandlerGraph>().AllChains().First();

        // What Wolverine.HTTP does to every endpoint it maps (HttpChain.cs: .WithMetadata(this)), with a chain of the graph in its place; and an application's own endpoint, which has none.
        routes.Add(new Microsoft.AspNetCore.Http.Endpoint(static _ => Task.CompletedTask, new EndpointMetadataCollection(chain), "wolverine get"));
        routes.Add(new Microsoft.AspNetCore.Http.Endpoint(static _ => Task.CompletedTask, new EndpointMetadataCollection(chain), "wolverine post"));
        routes.Add(new Microsoft.AspNetCore.Http.Endpoint(static _ => Task.CompletedTask, new EndpointMetadataCollection("anything else"), "minimal api"));

        new WolverineRuntimeHandlerParts(host.Services).Read().HttpEndpoints.Should().Be(2);
    }

    [Fact]
    public async Task A_real_web_application_counts_the_endpoint_that_carries_a_wolverine_chain_and_not_the_plain_one()
    {
        // Built and never run: the route table is what Wolverine.HTTP's mapping fills, and a real WebApplication shows that its container resolves it beside Wolverine's.
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Host.UseWolverine(static options =>
        {
            options.ServiceName = "wm-8";
            options.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Static;
            options.Discovery.DisableConventionalDiscovery();
        });

        await using WebApplication app = builder.Build();
        Group(app, (typeof(PingWork), nameof(PingWork.Handle)));
        IChain chain = app.Services.GetRequiredService<HandlerGraph>().AllChains().First();

        app.MapGet("/with-chain", static () => "wolverine").WithMetadata(chain);
        app.MapGet("/plain", static () => "plain");

        // A route table the container resolves holds what was mapped only once the pipeline is built, which a started host does (the page reads only then) and a built one does not: UseEndpoints is the call that hands the
        // mapped endpoints to the route options the container's EndpointDataSource reads. The pipeline is built here and never run: no server is started and no port is opened.
        app.UseRouting();
        app.UseEndpoints(static _ => { });

        new WolverineRuntimeHandlerParts(app.Services).Read().HttpEndpoints.Should().Be(1);
    }

    [Fact]
    public void A_host_with_no_routing_has_no_http_endpoint()
    {
        using IHost host = Build(static options => options.Discovery.DisableConventionalDiscovery());
        Group(host);

        new WolverineRuntimeHandlerParts(host.Services).Read().HttpEndpoints.Should().Be(0);
    }

    [Fact]
    public void A_container_with_no_wolverine_reads_nothing()
    {
        using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        new WolverineRuntimeHandlerParts(services).Read().Should().Be(WolverineHandlersSnapshot.Empty);
    }

    // Internal and not named like a handler: Wolverine's convention would find a public one in this assembly and ask the other tests' hosts for generated code for it.
    internal sealed record Ping(int Id);

    internal sealed record OrderPlaced(Guid Id);

    internal sealed class PingWork
    {
        public static void Handle(Ping message)
        {
        }
    }

#pragma warning disable WOLV0001 // Internal on purpose: Wolverine finds no internal type, so no other test's host is asked for generated code for it; this test adds its call to the graph by hand.
    internal sealed class OrderSaga : Saga
    {
        public Guid Id { get; set; }

        public static OrderSaga Start(OrderPlaced message) => new() { Id = message.Id };
    }
#pragma warning restore WOLV0001
}
