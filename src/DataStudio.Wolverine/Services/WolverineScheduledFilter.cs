using System.Globalization;

using Microsoft.AspNetCore.WebUtilities;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The view of the Scheduled messages page an address names (D57): the message type, the due time's bounds, the grouping and the page, each in the query string so that a link reproduces the view. Reading is tolerant (a
/// malformed or oversized value is absent) and writing never produces a value the reader would not give back. Times are kept in UTC with a <c>Z</c>, as the Dead letter queue's are. It holds only the studio's own types, and
/// what is sent to Wolverine is built from it by <c>WolverineScheduledMessagesService</c>, which sends <b>no</b> tenant (it only routes), saga id (Wolverine filters it in memory), group id or message ids.
/// </summary>
internal sealed record WolverineScheduledFilter
{
    /// <summary>The query-string name of the message type filter.</summary>
    public const string TypeParameter = "type";

    /// <summary>The query-string name of the due time's lower bound.</summary>
    public const string FromParameter = "from";

    /// <summary>The query-string name of the due time's upper bound.</summary>
    public const string ToParameter = "to";

    /// <summary>The query-string name of the grouping.</summary>
    public const string GroupParameter = "group";

    /// <summary>The query-string name of the page.</summary>
    public const string PageParameter = "page";

    /// <summary>Message type, compared as Wolverine compares it (exactly).</summary>
    public string? MessageType { get; init; }

    /// <summary>The due time's lower bound, UTC.</summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>The due time's upper bound, UTC.</summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>Whether the table counts scheduled messages per message type.</summary>
    public bool GroupByType { get; init; }

    /// <summary>The page, from 1.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Whether any filter (not the page or the grouping) is set.</summary>
    public bool HasFilters => MessageType is not null || From is not null || To is not null;

    /// <summary>Reads the view an absolute address names.</summary>
    /// <param name="uri">The circuit's address.</param>
    public static WolverineScheduledFilter FromAddress(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        string? type = WolverineAddress.Get(uri, TypeParameter)?.Trim();

        return new WolverineScheduledFilter
        {
            MessageType = string.IsNullOrEmpty(type) || type.Length > WolverineDeadLetterFilter.MaxTextLength ? null : type,
            From = WolverineDeadLetterFilter.ParseTime(WolverineAddress.Get(uri, FromParameter)),
            To = WolverineDeadLetterFilter.ParseTime(WolverineAddress.Get(uri, ToParameter)),
            GroupByType = WolverineAddress.Get(uri, GroupParameter) == "type",
            Page = int.TryParse(WolverineAddress.Get(uri, PageParameter), NumberStyles.None, CultureInfo.InvariantCulture, out int page) && page is >= 1 and <= 10_000_000 ? page : 1,
        };
    }

    /// <summary>A link to <paramref name="route" /> for this view, naming the store and the tenant; a value that is not set is left out.</summary>
    /// <param name="route">The route below the studio root.</param>
    /// <param name="store">The store's address.</param>
    /// <param name="tenant">The tenant filter of the header, or <see langword="null" />.</param>
    public string Href(string route, string? store, string? tenant)
    {
        string href = WolverineAddress.Href(route, store, tenant);

        foreach ((string name, string? value) in Pairs())
        {
            if (value is not null)
            {
                href = QueryHelpers.AddQueryString(href, name, value);
            }
        }

        return href;
    }

    /// <summary>The same view on another page.</summary>
    /// <param name="page">The page, from 1.</param>
    public WolverineScheduledFilter OnPage(int page) => this with { Page = Math.Max(page, 1) };

    /// <summary>The view a group's message type selects: the type as a filter, the grouping cleared and the first page.</summary>
    /// <param name="messageType">The group's message type.</param>
    public WolverineScheduledFilter ForType(string messageType) => this with { MessageType = messageType, GroupByType = false, Page = 1 };

    private IEnumerable<(string Name, string? Value)> Pairs()
    {
        yield return (TypeParameter, MessageType);
        yield return (FromParameter, WolverineDeadLetterFilter.FormatTime(From));
        yield return (ToParameter, WolverineDeadLetterFilter.FormatTime(To));
        yield return (GroupParameter, GroupByType ? "type" : null);
        yield return (PageParameter, Page > 1 ? Page.ToString(CultureInfo.InvariantCulture) : null);
    }
}
