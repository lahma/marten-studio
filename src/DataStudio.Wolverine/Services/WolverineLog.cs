using DataStudio.Database.Services;

using Microsoft.Extensions.Logging;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The Wolverine module's own log events, 9700 to 9749 (D57): source-generated with a pinned id each, declared <c>private</c> and called only through the wrappers below, so that a value a visitor could
/// shape reaches the log only through <see cref="StudioLogValue" /> - control, format and separator characters escaped, a backslash doubled, a name bounded at 256 characters and other text at 4,000
/// (AGENTS.md hard rule 5).
/// </summary>
/// <remarks>
/// 9700 to 9704 are the audit events of the steps that write or open a message; 9720 is a policy that threw while it was asked, 9721 a read of a message store that failed and 9722 a page that could not draw what it read. 9723 to 9749 are held for the module.
/// No event names a tenant: a tenant is a thing a visitor types, and the store is the catalog's own address, a store Wolverine holds, never a spelling the visitor sent (it is capped all the same).
/// </remarks>
internal static partial class WolverineLog
{
    /// <summary>9720: a policy that threw while it was asked about a store: the request is treated as not authorized.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="level">Warning the first time in a window per policy and kind of failure, Debug after.</param>
    /// <param name="exception">What the policy, the authorization service or the authentication state threw.</param>
    /// <param name="policy">Which policy was being asked: <c>store</c> or <c>write</c>.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    public static void PolicyFailed(this ILogger logger, LogLevel level, Exception exception, string policy, string store)
    {
        store = StudioLogValue.Cap(store)!;

        PolicyFailedCore(logger, level, exception, policy, store);
    }

    [LoggerMessage(EventId = 9720, EventName = "WolverinePolicyFailed", Message = "Data Studio could not ask the {Policy} policy about Wolverine message store {Store}: the request is treated as not authorized")]
    private static partial void PolicyFailedCore(ILogger logger, LogLevel level, Exception exception, string policy, string store);

    /// <summary>9721: a read of a message store timed out or failed.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="level">Warning the first time in a window per store and kind of failure, Debug after.</param>
    /// <param name="exception">What the read threw.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    /// <param name="kind">The kind of failure.</param>
    public static void StoreReadFailed(this ILogger logger, LogLevel level, Exception exception, string store, WolverineReadFailure kind)
    {
        store = StudioLogValue.Cap(store)!;

        StoreReadFailedCore(logger, level, exception, store, kind);
    }

    [LoggerMessage(EventId = 9721, EventName = "WolverineStoreReadFailed", Message = "Data Studio could not read Wolverine message store {Store}: {Kind}")]
    private static partial void StoreReadFailedCore(ILogger logger, LogLevel level, Exception exception, string store, WolverineReadFailure kind);

    /// <summary>9722: a page could not draw what it read: its listing of stores or its body threw.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="level">Warning the first time in a window per page and kind of failure, Debug after.</param>
    /// <param name="exception">What was thrown.</param>
    /// <param name="page">The page, a literal of the module's.</param>
    /// <param name="kind">The kind of failure: the exception's type, and its SQLSTATE when it carries one.</param>
    public static void PageFailed(this ILogger logger, LogLevel level, Exception exception, string page, string kind)
    {
        (page, kind) = (StudioLogValue.Cap(page)!, StudioLogValue.Cap(kind)!);

        PageFailedCore(logger, level, exception, page, kind);
    }

    [LoggerMessage(EventId = 9722, EventName = "WolverinePageFailed", Message = "Data Studio could not draw the Wolverine page {Page}: {Kind}")]
    private static partial void PageFailedCore(ILogger logger, LogLevel level, Exception exception, string page, string kind);
}
