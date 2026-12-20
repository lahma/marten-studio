namespace DataStudio.Wolverine.Services;

/// <summary>The Message handlers page's view an address names: two contains filters, each in the query string so that a link reproduces the view.</summary>
internal sealed record WolverineHandlersFilter
{
    /// <summary>The query-string name of the message type filter.</summary>
    public const string MessageTypeParameter = "type";

    /// <summary>The query-string name of the handler type filter.</summary>
    public const string HandlerTypeParameter = "handler";

    /// <summary>Part of a message type's full name; case is ignored.</summary>
    public string? MessageType { get; init; }

    /// <summary>Part of a handler type's full name; case is ignored.</summary>
    public string? HandlerType { get; init; }

    /// <summary>Whether any filter is set.</summary>
    public bool HasFilters => MessageType is not null || HandlerType is not null;

    /// <summary>Reads the view an absolute address names; a malformed or oversized value is absent.</summary>
    /// <param name="uri">The circuit's address.</param>
    public static WolverineHandlersFilter FromAddress(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        return new WolverineHandlersFilter { MessageType = Clean(WolverineAddress.Get(uri, MessageTypeParameter)), HandlerType = Clean(WolverineAddress.Get(uri, HandlerTypeParameter)) };
    }

    /// <summary>A link to the page for this view; a value that is not set is left out.</summary>
    /// <param name="store">The store's address, or <see langword="null" />.</param>
    /// <param name="tenant">The tenant filter, or <see langword="null" />.</param>
    public string Href(string? store, string? tenant)
    {
        string href = WolverineAddress.Href(WolverineAddress.HandlersRoute, store, tenant);

        foreach ((string name, string? value) in new[] { (MessageTypeParameter, MessageType), (HandlerTypeParameter, HandlerType) })
        {
            if (value is not null)
            {
                href = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(href, name, value);
            }
        }

        return href;
    }

    /// <summary>A filter text as the box and the address take it: trimmed, and none when empty or longer than a name the log keeps.</summary>
    /// <param name="text">What a box or an address said.</param>
    public static string? Clean(string? text)
    {
        string? trimmed = text?.Trim();

        return string.IsNullOrEmpty(trimmed) || trimmed.Length > WolverineDeadLetterFilter.MaxTextLength ? null : trimmed;
    }
}

/// <summary>What the Message handlers page shows: the chains that match, the endpoints, and what is needed to say that Wolverine found no handler.</summary>
/// <param name="Chains">The handled message types that match the filter, by message type.</param>
/// <param name="TotalChains">How many chains Wolverine holds, before the filter.</param>
/// <param name="Endpoints">The endpoints, by address.</param>
/// <param name="SearchedAssemblies">The assemblies searched for handlers.</param>
/// <param name="HttpEndpoints">How many HTTP endpoints Wolverine.HTTP mapped in the host.</param>
internal sealed record WolverineHandlersPage(IReadOnlyList<WolverineHandlerChain> Chains, int TotalChains, IReadOnlyList<WolverineEndpointInfo> Endpoints, IReadOnlyList<string> SearchedAssemblies, int HttpEndpoints = 0)
{
    /// <summary>Whether Wolverine holds no handler chain at all.</summary>
    public bool NoHandlers => TotalChains == 0;
}

/// <summary>
/// The Message handlers page's reads (D57): the application's Wolverine configuration, from memory, through <see cref="IWolverineHandlerParts" />. It asks the shell's policy only (the page shows configuration, and no store is read),
/// and reads no message store, routes nothing and compiles nothing.
/// </summary>
/// <param name="parts">What the runtime holds.</param>
internal sealed class WolverineHandlersService(IWolverineHandlerParts parts)
{
    private static string? FirstHandler(WolverineHandlerChain chain) => chain.Handlers.Count > 0 ? chain.Handlers[0].HandlerType : null;

    /// <summary>Reads the handlers and endpoints and applies <paramref name="filter" />: a message type or handler type that contains the text, ignoring case.</summary>
    /// <param name="filter">The view the address names.</param>
    public WolverineHandlersPage Read(WolverineHandlersFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        WolverineHandlersSnapshot snapshot = parts.Read();

        IEnumerable<WolverineHandlerChain> chains = snapshot.Chains;

        if (filter.MessageType is { } message)
        {
            chains = chains.Where(x => x.MessageType.Contains(message, StringComparison.OrdinalIgnoreCase));
        }

        if (filter.HandlerType is { } handler)
        {
            chains = chains.Where(x => x.Handlers.Any(method => method.HandlerType.Contains(handler, StringComparison.OrdinalIgnoreCase))
                || (x.SagaType?.Contains(handler, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        // Every address is cleaned here, once, whatever the parts read (an HTTP endpoint's address is its outbound URL, with whatever secret it carries).
        List<WolverineHandlerChain> matched = [.. chains.Select(static x => x with { StickyEndpoints = [.. x.StickyEndpoints.Select(WolverineDisplay.Address)] })];
        matched.Sort(static (left, right) =>
        {
            int type = string.CompareOrdinal(left.MessageType, right.MessageType);

            return type != 0 ? type : string.CompareOrdinal(FirstHandler(left), FirstHandler(right));
        });

        List<WolverineEndpointInfo> endpoints = [.. snapshot.Endpoints.Select(static x => x with { Uri = WolverineDisplay.Address(x.Uri), Name = WolverineDisplay.Address(x.Name) })];
        endpoints.Sort(static (left, right) => string.CompareOrdinal(left.Uri, right.Uri));

        return new WolverineHandlersPage(matched, snapshot.Chains.Count, endpoints, snapshot.SearchedAssemblies, snapshot.HttpEndpoints);
    }
}
