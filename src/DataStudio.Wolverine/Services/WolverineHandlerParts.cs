using System.Reflection;

using JasperFx.CodeGeneration.Frames;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Wolverine;
using Wolverine.Configuration;
using Wolverine.Persistence.Sagas;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;

namespace DataStudio.Wolverine.Services;

/// <summary>One handler method of a chain: the type that declares it and its name.</summary>
/// <param name="HandlerType">The handler type's full name.</param>
/// <param name="Method">The method's name.</param>
internal sealed record WolverineHandlerMethod(string HandlerType, string Method);

/// <summary>One message type Wolverine handles and how: the studio's own values, so that nothing of Wolverine's is kept past the read.</summary>
/// <param name="MessageType">The message type's full name.</param>
/// <param name="Handlers">The handler methods of the chain.</param>
/// <param name="SagaType">The saga type when the chain is a saga's, or <see langword="null" />.</param>
/// <param name="StickyEndpoints">The URIs of the endpoints the chain is bound to, when it is sticky.</param>
internal sealed record WolverineHandlerChain(string MessageType, IReadOnlyList<WolverineHandlerMethod> Handlers, string? SagaType, IReadOnlyList<string> StickyEndpoints);

/// <summary>One endpoint Wolverine knows: its plain members.</summary>
/// <param name="Uri">The endpoint's address.</param>
/// <param name="Name">Its name.</param>
/// <param name="Transport">The endpoint's own runtime type name, which says the transport.</param>
/// <param name="BrokerRole">What the endpoint is at its broker (<c>endpoint</c>, <c>queue</c>, <c>topic</c>...).</param>
/// <param name="IsSystem">Whether Wolverine configured it itself (<c>EndpointRole.System</c>).</param>
/// <param name="Mode">Its mode (<c>Durable</c>, <c>BufferedInMemory</c>, <c>Inline</c>...).</param>
/// <param name="IsListener">Whether it listens.</param>
/// <param name="DeadLetterStorage">Where its dead letters go.</param>
/// <param name="ExternalSystem">The external system it names, or <see langword="null" />.</param>
/// <param name="Sender">This node's sending agent for it, or <see langword="null" /> when this node has none (the page sets it; the reading of the configuration never does). Its address is the cleaned one.</param>
/// <param name="Listener">This node's listener on it, or <see langword="null" /> when this node has none (set by the page too, cleaned too).</param>
/// <param name="AgentOnly">Whether the row is an agent of this node that matches no endpoint Wolverine lists: it has an address and its state and nothing else.</param>
internal sealed record WolverineEndpointInfo(string Uri, string Name, string Transport, string BrokerRole, bool IsSystem, string Mode, bool IsListener, string DeadLetterStorage, string? ExternalSystem, WolverineSendingAgentInfo? Sender = null, WolverineListenerInfo? Listener = null, bool AgentOnly = false)
{
    /// <summary>Whether the endpoint listens, as the Listening column reads it: Wolverine says so (<c>IsListener</c>), or this node reports a listener for it. A local queue is the second case only: Wolverine leaves its <c>IsListener</c> false.</summary>
    public bool ListensOnThisNode => IsListener || Listener is not null;

    /// <summary>
    /// Whether the name says nothing the address does not: it is the whole address or the address's last segment (a local queue's name is its path, a stub's too; the path's trailing slash and a slash before a query are not part of a segment).
    /// The endpoints' table then has no column for names, so that the two columns of this node's agents fit beside the rest at 1440 px. A row of an agent has no name.
    /// </summary>
    public bool NameRepeatsAddress
    {
        get
        {
            if (AgentOnly)
            {
                return true;
            }

            // The name is split into its path and query the same way as the address is before they are compared, so a slash before the query (https://h/hook/?code=•••) is not a difference.
            (string path, string query) = SplitAddress(Uri);
            string whole = path + query;
            string last = path[(path.LastIndexOf('/') + 1)..] + query;
            (string namePath, string nameQuery) = SplitAddress(Name);
            string name = namePath + nameQuery;

            return string.Equals(name, whole, StringComparison.OrdinalIgnoreCase) || string.Equals(name, last, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>An address as its path, with no trailing slash, and its query with its <c>?</c> (or none).</summary>
    private static (string Path, string Query) SplitAddress(string address)
    {
        int query = address.IndexOf('?', StringComparison.Ordinal);

        return query < 0 ? (address.TrimEnd('/'), string.Empty) : (address[..query].TrimEnd('/'), address[query..]);
    }
}

/// <summary>What Wolverine's configuration holds of handlers and endpoints.</summary>
/// <param name="Chains">The chains, one for each message type and handler type.</param>
/// <param name="Endpoints">The endpoints.</param>
/// <param name="SearchedAssemblies">The assemblies Wolverine searched for handlers, by name.</param>
/// <param name="HttpEndpoints">How many of the host's ASP.NET Core endpoints Wolverine.HTTP mapped: those whose metadata holds a Wolverine chain.</param>
internal sealed record WolverineHandlersSnapshot(IReadOnlyList<WolverineHandlerChain> Chains, IReadOnlyList<WolverineEndpointInfo> Endpoints, IReadOnlyList<string> SearchedAssemblies, int HttpEndpoints = 0)
{
    /// <summary>The snapshot of a host with no Wolverine.</summary>
    public static WolverineHandlersSnapshot Empty { get; } = new([], [], []);
}

/// <summary>What the Message handlers page reads of the application's Wolverine: the seam that lets its logic be tested without a host (D57). The real reading is <see cref="WolverineRuntimeHandlerParts" />.</summary>
internal interface IWolverineHandlerParts
{
    /// <summary>Reads the handlers and endpoints from memory. Pure: no IO, and it never throws for a host that has no Wolverine.</summary>
    WolverineHandlersSnapshot Read();
}

/// <summary>
/// The real reading, of the host's own runtime and its handler graph (D57, "Message handlers"): configuration in memory, read through plain getters only. It never builds
/// <c>MessageHandlerDescriptor</c> or <c>EndpointDescriptor</c> (their base, JasperFx's <c>OptionsDescription</c>, calls every public getter of what it describes, by reflection), never asks for a route, an invoker or a handler,
/// and compiles and generates nothing. Read only once the host has started, as every other read of the runtime is. <c>WolverineCallAllowListTests</c> lists every call of it.
/// </summary>
/// <remarks>
/// A saga chain's handler calls are cleared when Wolverine generates its code, so a saga's methods are read from its starting and existing calls as well (the same method is listed once).
/// Three getters are not plain fields: <c>Endpoint.EndpointName</c> (a name, or the URI's text), and the virtual <c>Endpoint.BrokerRole</c> and <c>Endpoint.DeadLetterStorage</c>, which a transport overrides with a constant.
/// </remarks>
/// <param name="services">The application's root service provider.</param>
internal sealed class WolverineRuntimeHandlerParts(IServiceProvider services) : IWolverineHandlerParts
{
    /// <inheritdoc />
    public WolverineHandlersSnapshot Read()
    {
        IWolverineRuntime? runtime = services.GetService<IWolverineRuntime>();
        HandlerGraph? graph = services.GetService<HandlerGraph>();

        if (runtime is null || graph is null)
        {
            return WolverineHandlersSnapshot.Empty;
        }

        WolverineOptions options = runtime.Options;

        List<WolverineHandlerChain> chains = [];

        foreach (HandlerChain chain in graph.AllChains())
        {
            chains.Add(MapChain(chain));
        }

        List<WolverineEndpointInfo> endpoints = [];

        foreach (Endpoint endpoint in options.Transports.AllEndpoints())
        {
            endpoints.Add(MapEndpoint(endpoint));
        }

        List<string> searched = [];

        foreach (Assembly assembly in graph.ExtensionAssemblies)
        {
            AddAssembly(searched, assembly);
        }

        if (options.ApplicationAssembly is { } application)
        {
            AddAssembly(searched, application);
        }

        return new WolverineHandlersSnapshot(chains, endpoints, searched, CountHttpEndpoints());
    }

    /// <summary>
    /// How many endpoints of the host's route table carry a Wolverine chain in their metadata: Wolverine.HTTP adds its <c>HttpChain</c>, an <see cref="IChain" />, to every endpoint it maps, so no WolverineFx.Http reference is needed.
    /// A host with no routing (no <see cref="EndpointDataSource" />) has none. Counts in memory and reads nothing of a chain.
    /// </summary>
    private int CountHttpEndpoints()
    {
        EndpointDataSource? routes = services.GetService<EndpointDataSource>();

        if (routes is null)
        {
            return 0;
        }

        int count = 0;

        foreach (Microsoft.AspNetCore.Http.Endpoint endpoint in routes.Endpoints)
        {
            if (endpoint.Metadata.GetMetadata<IChain>() is not null)
            {
                count++;
            }
        }

        return count;
    }

    private static void AddAssembly(List<string> searched, Assembly assembly)
    {
        string name = assembly.GetName().Name ?? assembly.FullName ?? string.Empty;

        if (name.Length > 0 && !searched.Contains(name, StringComparer.Ordinal))
        {
            searched.Add(name);
        }
    }

    private static WolverineHandlerChain MapChain(HandlerChain chain)
    {
        List<WolverineHandlerMethod> methods = [];
        string? sagaType = null;

        foreach (MethodCall call in chain.HandlerCalls())
        {
            AddMethod(methods, call);
        }

        if (chain is SagaChain saga)
        {
            sagaType = saga.SagaType.FullName ?? saga.SagaType.Name;

            foreach (MethodCall call in saga.StartingCalls)
            {
                AddMethod(methods, call);
            }

            foreach (MethodCall call in saga.ExistingCalls)
            {
                AddMethod(methods, call);
            }
        }

        List<string> sticky = [];

        foreach (Endpoint endpoint in chain.Endpoints)
        {
            sticky.Add(endpoint.Uri.ToString());
        }

        Type messageType = chain.MessageType;

        return new WolverineHandlerChain(messageType.FullName ?? messageType.Name, methods, sagaType, sticky);
    }

    private static void AddMethod(List<WolverineHandlerMethod> methods, MethodCall call)
    {
        Type handlerType = call.HandlerType;
        WolverineHandlerMethod method = new(handlerType.FullName ?? handlerType.Name, call.Method.Name);

        if (!methods.Contains(method))
        {
            methods.Add(method);
        }
    }

    private static WolverineEndpointInfo MapEndpoint(Endpoint endpoint) => new(
        endpoint.Uri.ToString(),
        endpoint.EndpointName,
        endpoint.GetType().Name,
        endpoint.BrokerRole,
        endpoint.Role == EndpointRole.System,
        endpoint.Mode.ToString(),
        endpoint.IsListener,
        endpoint.DeadLetterStorage.ToString(),
        endpoint.ExternalSystemName);
}
