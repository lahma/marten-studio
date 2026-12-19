using System.Globalization;

using Microsoft.AspNetCore.WebUtilities;

namespace DataStudio.Wolverine.Services;

/// <summary>Which dead letters a view selects by their archived state (the store must report <c>ArchiveAndRestore</c>).</summary>
internal enum WolverineArchived
{
    /// <summary>Not archived: Wolverine's default.</summary>
    Exclude,

    /// <summary>Only archived dead letters.</summary>
    Only,

    /// <summary>Archived or not.</summary>
    Any,
}

/// <summary>What the Dead letter queue counts by when a view is grouped.</summary>
internal enum WolverineGrouping
{
    /// <summary>Not grouped: the page's table lists dead letters.</summary>
    None,

    /// <summary>By message type.</summary>
    MessageType,

    /// <summary>By exception type.</summary>
    ExceptionType,

    /// <summary>By the endpoint that received the message.</summary>
    Endpoint,

    /// <summary>By failure group, when the store reports them.</summary>
    FailureGroup,
}

/// <summary>
/// The view of the Dead letter queue an address names (D57): every filter, the grouping and the page, each in the query string so that a link reproduces the view. Reading is tolerant (a malformed or oversized value is
/// absent) and writing never produces a value the reader would not give back. It holds only the studio's own types: what is sent to Wolverine is built from it by <c>WolverineDeadLettersService</c>, which sends
/// no header filter, no tenant and no message ids.
/// </summary>
internal sealed record WolverineDeadLetterFilter
{
    /// <summary>The query-string name of the message type filter.</summary>
    public const string TypeParameter = "type";

    /// <summary>The query-string name of the exception type filter.</summary>
    public const string ExceptionParameter = "exception";

    /// <summary>The query-string name of the exception message filter.</summary>
    public const string MessageParameter = "error";

    /// <summary>The query-string name of the endpoint filter.</summary>
    public const string EndpointParameter = "endpoint";

    /// <summary>The query-string name of the failure time's lower bound.</summary>
    public const string FromParameter = "from";

    /// <summary>The query-string name of the failure time's upper bound.</summary>
    public const string ToParameter = "to";

    /// <summary>The query-string name of the archived filter.</summary>
    public const string ArchivedParameter = "archived";

    /// <summary>The query-string name of the replayable filter.</summary>
    public const string ReplayableParameter = "replayable";

    /// <summary>The query-string name of the grouping.</summary>
    public const string GroupParameter = "group";

    /// <summary>The query-string name of the failure group filter.</summary>
    public const string FailureParameter = "failure";

    /// <summary>The query-string name of the page.</summary>
    public const string PageParameter = "page";

    /// <summary>The longest text taken from an address for a filter.</summary>
    public const int MaxTextLength = 512;

    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm'Z'";

    private static readonly string[] TimeFormats = [TimeFormat, "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mmK"];

    /// <summary>Message type, compared as Wolverine compares it (exactly).</summary>
    public string? MessageType { get; init; }

    /// <summary>Exception type, compared exactly.</summary>
    public string? ExceptionType { get; init; }

    /// <summary>Exception message, contains (only sent to a store that reports <c>ExceptionMessageMatching</c>).</summary>
    public string? ExceptionMessage { get; init; }

    /// <summary>The endpoint that received the message, as its address.</summary>
    public string? Endpoint { get; init; }

    /// <summary>The failure time's lower bound, UTC.</summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>The failure time's upper bound, UTC.</summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>Whether the dead letter is marked replayable, or <see langword="null" /> for either.</summary>
    public bool? Replayable { get; init; }

    /// <summary>The archived state selected.</summary>
    public WolverineArchived Archived { get; init; }

    /// <summary>A failure group's key, when a group's link set it.</summary>
    public string? FailureGroup { get; init; }

    /// <summary>What the table counts by, or none.</summary>
    public WolverineGrouping Grouping { get; init; }

    /// <summary>The page, from 1.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Whether any filter (not the page or the grouping) is set.</summary>
    public bool HasFilters =>
        MessageType is not null || ExceptionType is not null || ExceptionMessage is not null || Endpoint is not null || From is not null || To is not null
        || Replayable is not null || Archived != WolverineArchived.Exclude || FailureGroup is not null;

    /// <summary>Reads the view an absolute address names.</summary>
    /// <param name="uri">The circuit's address.</param>
    public static WolverineDeadLetterFilter FromAddress(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        return new WolverineDeadLetterFilter
        {
            MessageType = Text(uri, TypeParameter),
            ExceptionType = Text(uri, ExceptionParameter),
            ExceptionMessage = Text(uri, MessageParameter),
            Endpoint = Text(uri, EndpointParameter),
            From = ParseTime(WolverineAddress.Get(uri, FromParameter)),
            To = ParseTime(WolverineAddress.Get(uri, ToParameter)),
            Replayable = WolverineAddress.Get(uri, ReplayableParameter) switch { "yes" => true, "no" => false, _ => null },
            Archived = WolverineAddress.Get(uri, ArchivedParameter) switch { "only" => WolverineArchived.Only, "any" => WolverineArchived.Any, _ => WolverineArchived.Exclude },
            FailureGroup = Text(uri, FailureParameter),
            Grouping = WolverineAddress.Get(uri, GroupParameter) switch
            {
                "type" => WolverineGrouping.MessageType,
                "exception" => WolverineGrouping.ExceptionType,
                "endpoint" => WolverineGrouping.Endpoint,
                "failure" => WolverineGrouping.FailureGroup,
                _ => WolverineGrouping.None,
            },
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
    public WolverineDeadLetterFilter OnPage(int page) => this with { Page = Math.Max(page, 1) };

    /// <summary>The view a group's key selects: the key as a filter, the grouping cleared and the first page.</summary>
    /// <param name="grouping">What the group counted by.</param>
    /// <param name="key">The group's key.</param>
    public WolverineDeadLetterFilter ForGroup(WolverineGrouping grouping, string key) => (grouping switch
    {
        WolverineGrouping.MessageType => this with { MessageType = key },
        WolverineGrouping.ExceptionType => this with { ExceptionType = key },
        WolverineGrouping.Endpoint => this with { Endpoint = key },
        WolverineGrouping.FailureGroup => this with { FailureGroup = key },
        _ => this,
    }) with { Grouping = WolverineGrouping.None, Page = 1 };

    /// <summary>A time as the address writes it: UTC with a <c>Z</c> suffix, to the minute, so that a link means the same instant in every zone. The page's boxes are in the circuit's zone and convert at the edge.</summary>
    /// <param name="time">The time, or <see langword="null" />.</param>
    public static string? FormatTime(DateTimeOffset? time) => time?.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);

    /// <summary>A link to one dead letter of this view, which the link back to the queue reproduces.</summary>
    /// <param name="store">The store's address.</param>
    /// <param name="tenant">The tenant filter of the header, or <see langword="null" />.</param>
    /// <param name="id">The dead letter's id.</param>
    public string DetailHref(string? store, string? tenant, Guid id) =>
        QueryHelpers.AddQueryString(Href(WolverineAddress.DeadLetterRoute, store, tenant), WolverineAddress.IdParameter, id.ToString("D", CultureInfo.InvariantCulture));

    private IEnumerable<(string Name, string? Value)> Pairs()
    {
        yield return (TypeParameter, MessageType);
        yield return (ExceptionParameter, ExceptionType);
        yield return (MessageParameter, ExceptionMessage);
        yield return (EndpointParameter, Endpoint);
        yield return (FromParameter, FormatTime(From));
        yield return (ToParameter, FormatTime(To));
        yield return (ReplayableParameter, Replayable switch { true => "yes", false => "no", _ => null });
        yield return (ArchivedParameter, Archived switch { WolverineArchived.Only => "only", WolverineArchived.Any => "any", _ => null });
        yield return (FailureParameter, FailureGroup);
        yield return (GroupParameter, Grouping switch
        {
            WolverineGrouping.MessageType => "type",
            WolverineGrouping.ExceptionType => "exception",
            WolverineGrouping.Endpoint => "endpoint",
            WolverineGrouping.FailureGroup => "failure",
            _ => null,
        });
        yield return (PageParameter, Page > 1 ? Page.ToString(CultureInfo.InvariantCulture) : null);
    }

    private static string? Text(string uri, string name)
    {
        string? value = WolverineAddress.Get(uri, name)?.Trim();

        return string.IsNullOrEmpty(value) || value.Length > MaxTextLength ? null : value;
    }

    /// <summary>A time as the address writes it, read back as UTC (a value with no suffix is taken as UTC too); anything else is none.</summary>
    /// <param name="text">What the address or the box said.</param>
    public static DateTimeOffset? ParseTime(string? text) =>
        text is not null && DateTimeOffset.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed)
            ? parsed
            : null;
}
