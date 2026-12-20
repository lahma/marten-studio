using DataStudio.Components;

using Microsoft.AspNetCore.WebUtilities;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The Wolverine pages' addresses (D9, D57): the store and the tenant travel in the query string as <c>mstore</c> and <c>mtenant</c>, which no other module reads, and a link is relative to the studio's base
/// so that it honours the mount. Reading is tolerant - a malformed value is absent - and writing never produces a value the reader would not give back.
/// </summary>
internal static class WolverineAddress
{
    /// <summary>The query-string name the store travels under.</summary>
    public const string StoreParameter = "mstore";

    /// <summary>The query-string name the tenant filter travels under.</summary>
    public const string TenantParameter = "mtenant";

    /// <summary>The longest tenant filter taken from an address or a box: the same bound the log keeps of a name.</summary>
    public const int MaxTenantLength = 256;

    /// <summary>The message stores page, the module's home.</summary>
    public const string StoresRoute = "wolverine";

    /// <summary>The dead letter queue.</summary>
    public const string DeadLettersRoute = "wolverine/dead-letters";

    /// <summary>The stuck messages.</summary>
    public const string StuckRoute = "wolverine/stuck";

    /// <summary>The scheduled messages.</summary>
    public const string ScheduledRoute = "wolverine/scheduled";

    /// <summary>The nodes and agents.</summary>
    public const string NodesRoute = "wolverine/nodes";

    /// <summary>The message handlers.</summary>
    public const string HandlersRoute = "wolverine/handlers";

    /// <summary>The element id of the Endpoints panel of the message handlers, which a link from another page lands on.</summary>
    public const string EndpointsPanelId = "ms-wm-endpoints";

    /// <summary>Whether an absolute address ends in the fragment that names the Endpoints panel: <c>#ms-wm-endpoints</c>, nothing else.</summary>
    /// <param name="uri">An absolute address.</param>
    public static bool NamesEndpointsPanel(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        int hash = uri.IndexOf('#', StringComparison.Ordinal);

        return hash >= 0 && uri.Length - hash <= 64 && string.Equals(Uri.UnescapeDataString(uri[(hash + 1)..]), EndpointsPanelId, StringComparison.Ordinal);
    }

    /// <summary>One dead letter, below its list's address (as the store kit's detail pages are below their lists'), so the rail lights the list.</summary>
    public const string DeadLetterRoute = "wolverine/dead-letters/message";

    /// <summary>The query-string name the dead letter's id travels under.</summary>
    public const string IdParameter = "id";

    /// <summary>Whether an absolute address is the page at <paramref name="route" />, below any mount.</summary>
    /// <param name="uri">An absolute address.</param>
    /// <param name="route">The route below the studio root.</param>
    public static bool IsPage(string uri, string route) =>
        Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed)
        && parsed.AbsolutePath.TrimEnd('/').EndsWith("/" + route, StringComparison.OrdinalIgnoreCase);

    /// <summary>The first value of the query-string parameter <paramref name="name" /> of an absolute address, or <see langword="null" />.</summary>
    /// <param name="uri">An absolute address.</param>
    /// <param name="name">The parameter.</param>
    public static string? Get(string uri, string name)
    {
        int query = uri.IndexOf('?', StringComparison.Ordinal);
        if (query < 0)
        {
            return null;
        }

        int fragment = uri.IndexOf('#', query);
        string text = fragment < 0 ? uri[query..] : uri[query..fragment];

        return QueryHelpers.ParseQuery(text).TryGetValue(name, out var values) && values.Count > 0 && !string.IsNullOrEmpty(values[0]) ? values[0] : null;
    }

    /// <summary>
    /// A tenant as a filter: trimmed, Wolverine's default tenant (empty, blank, <c>*DEFAULT*</c>) is none (<see cref="WolverineTenant.Normalize" />, as it is wherever a tenant is read from Wolverine, so that a typed
    /// <c>*DEFAULT*</c> never reaches a policy as a tenant), and a value past <see cref="MaxTenantLength" /> is none as well (it is no tenant Wolverine holds, and is never logged).
    /// </summary>
    /// <param name="text">What a box or an address said.</param>
    public static string? NormalizeTenant(string? text)
    {
        string? trimmed = WolverineTenant.Normalize(text?.Trim());

        return string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxTenantLength ? null : trimmed;
    }

    /// <summary>A link to <paramref name="route" /> below the studio, naming the store and the tenant; a <see langword="null" /> value is left out.</summary>
    /// <param name="route">The route below the studio root.</param>
    /// <param name="store">The store's address, or <see langword="null" /> to name none.</param>
    /// <param name="tenant">The tenant filter, or <see langword="null" />.</param>
    public static string Href(string route, string? store, string? tenant = null)
    {
        string href = StudioLink.To(route);

        if (!string.IsNullOrEmpty(store))
        {
            href = QueryHelpers.AddQueryString(href, StoreParameter, store);
        }

        if (!string.IsNullOrEmpty(tenant))
        {
            href = QueryHelpers.AddQueryString(href, TenantParameter, tenant);
        }

        return href;
    }
}
