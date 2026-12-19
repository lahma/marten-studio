using DataStudio.Wolverine.Services;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>What the Message handlers page reads of Wolverine, written out in a test.</summary>
/// <param name="snapshot">The handlers and endpoints the fake runtime holds.</param>
internal sealed class FakeHandlerParts(WolverineHandlersSnapshot snapshot) : IWolverineHandlerParts
{
    /// <summary>How many times the page asked.</summary>
    public int Reads { get; private set; }

    /// <inheritdoc />
    public WolverineHandlersSnapshot Read()
    {
        Reads++;

        return snapshot;
    }

    /// <summary>A chain of one handler method.</summary>
    /// <param name="message">The message type's full name.</param>
    /// <param name="handler">The handler type's full name.</param>
    /// <param name="method">The method.</param>
    /// <param name="saga">The saga type, or <see langword="null" />.</param>
    /// <param name="sticky">The sticky endpoints' URIs.</param>
    public static WolverineHandlerChain Chain(string message, string handler, string method = "Handle", string? saga = null, params string[] sticky) =>
        new(message, [new WolverineHandlerMethod(handler, method)], saga, sticky);

    /// <summary>An endpoint.</summary>
    /// <param name="uri">The address.</param>
    /// <param name="system">Whether Wolverine configured it itself.</param>
    /// <param name="listener">Whether it listens.</param>
    public static WolverineEndpointInfo Endpoint(string uri, bool system = false, bool listener = true) =>
        new(uri, uri, "LocalQueue", "queue", system, "BufferedInMemory", listener, "Durable", null);
}
