using DataStudio.Database.Services;

using Microsoft.Extensions.Logging;

namespace DataStudio.Wolverine.Services;

/// <summary>
/// The Wolverine module's own log events, 9700 to 9749 (D57): source-generated with a pinned id each, declared <c>private</c> and called only through the wrappers below, so that a value a visitor could
/// shape reaches the log only through <see cref="StudioLogValue" /> - control, format and separator characters escaped, a backslash doubled, a name bounded at 256 characters and other text at 4,000
/// (AGENTS.md hard rule 5).
/// </summary>
/// <remarks>
/// 9700 to 9704 are the audit events of the steps that write or open a message (written here); 9705 is a host's audit sink that failed, 9706 a host's replay gate, 9707 its replay confirmation and 9708 its write hook; 9720 is a policy that threw while it was asked, 9721 a read of a message store that failed and 9722 a page that could not draw what it read. 9723 to 9749 are held for the module.
/// No event of a read names a tenant a visitor typed: the store is the catalog's own address, a store Wolverine holds, never a spelling the visitor sent (it is capped all the same). The audit events 9703 and 9704 name the
/// tenant of the dead letter itself (its envelope's, which Wolverine stored), capped, and never anything of its body or headers.
/// </remarks>
internal static partial class WolverineLog
{
    /// <summary>9700: a replay of dead letters ran, failed or was not run. It names the store, the tenant, the scope, the target, the count and the outcome, and nothing of a body, a header or an exception message.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="user">Who asked.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    /// <param name="tenantId">The tenant the write named, or <see langword="null" />.</param>
    /// <param name="scope">One dead letter or the selected rows, a literal of the module's.</param>
    /// <param name="target">The dead letter's id, or how many rows were selected.</param>
    /// <param name="affected">The count Wolverine affected, or the word for not reported or not run.</param>
    /// <param name="outcome">What happened.</param>
    /// <param name="kind">The kind of failure or of refusal, a literal of the module's.</param>
    public static void DeadLettersReplayed(this ILogger logger, string user, string store, string? tenantId, string scope, string target, string affected, WolverineWriteOutcome outcome, string kind)
    {
        (user, store, scope, target, affected, kind) = (StudioLogValue.Cap(user)!, StudioLogValue.Cap(store)!, StudioLogValue.Cap(scope)!, StudioLogValue.Cap(target)!, StudioLogValue.Cap(affected)!, StudioLogValue.Cap(kind)!);
        string tenant = StudioLogValue.Cap(tenantId) ?? string.Empty;

        DeadLettersReplayedCore(logger, user, store, tenant, scope, target, affected, outcome, kind);
    }

    [LoggerMessage(EventId = 9700, EventName = "DeadLettersReplayed", Level = LogLevel.Information, Message = "Data Studio user {User} replayed dead letters of Wolverine message store {Store}, tenant {TenantId}: scope {Scope}, target {Target}, affected {Affected}, outcome {Outcome} {Kind}")]
    private static partial void DeadLettersReplayedCore(ILogger logger, string user, string store, string tenantId, string scope, string target, string affected, WolverineWriteOutcome outcome, string kind);

    /// <summary>9701: a discard of dead letters ran, failed or was not run; it carries what 9700 does.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="user">Who asked.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    /// <param name="tenantId">The tenant the write named, or <see langword="null" />.</param>
    /// <param name="scope">One dead letter or the selected rows, a literal of the module's.</param>
    /// <param name="target">The dead letter's id, or how many rows were selected.</param>
    /// <param name="affected">The count Wolverine affected, or the word for not reported or not run.</param>
    /// <param name="outcome">What happened.</param>
    /// <param name="kind">The kind of failure or of refusal, a literal of the module's.</param>
    public static void DeadLettersDiscarded(this ILogger logger, string user, string store, string? tenantId, string scope, string target, string affected, WolverineWriteOutcome outcome, string kind)
    {
        (user, store, scope, target, affected, kind) = (StudioLogValue.Cap(user)!, StudioLogValue.Cap(store)!, StudioLogValue.Cap(scope)!, StudioLogValue.Cap(target)!, StudioLogValue.Cap(affected)!, StudioLogValue.Cap(kind)!);
        string tenant = StudioLogValue.Cap(tenantId) ?? string.Empty;

        DeadLettersDiscardedCore(logger, user, store, tenant, scope, target, affected, outcome, kind);
    }

    [LoggerMessage(EventId = 9701, EventName = "DeadLettersDiscarded", Level = LogLevel.Information, Message = "Data Studio user {User} discarded dead letters of Wolverine message store {Store}, tenant {TenantId}: scope {Scope}, target {Target}, affected {Affected}, outcome {Outcome} {Kind}")]
    private static partial void DeadLettersDiscardedCore(ILogger logger, string user, string store, string tenantId, string scope, string target, string affected, WolverineWriteOutcome outcome, string kind);

    /// <summary>9702: a write asked for a capability that is off.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="user">Who asked.</param>
    /// <param name="action">What was tried, a literal of the module's.</param>
    /// <param name="target">What it was aimed at.</param>
    /// <param name="store">The store's address as the catalog lists it, or the word for an unknown one.</param>
    /// <param name="capability">The capability, which is off, or which a master switch turned off.</param>
    /// <param name="option">The option a host would set, or the master switch that is on.</param>
    public static void CapabilityDenied(this ILogger logger, string user, string action, string target, string store, string capability, string option)
    {
        (user, action, target, store, capability, option) = (StudioLogValue.Cap(user)!, StudioLogValue.Cap(action)!, StudioLogValue.Cap(target)!, StudioLogValue.Cap(store)!, StudioLogValue.Cap(capability)!, StudioLogValue.Cap(option)!);

        CapabilityDeniedCore(logger, user, action, target, store, capability, option);
    }

    [LoggerMessage(EventId = 9702, EventName = "WolverineCapabilityDenied", Level = LogLevel.Warning, Message = "Data Studio user {User} was refused {Action} of {Target} in Wolverine message store {Store}: capability {Capability} is off ({Option})")]
    private static partial void CapabilityDeniedCore(ILogger logger, string user, string action, string target, string store, string capability, string option);

    /// <summary>9703: the store, tenant or write policy refused a write, or the opening of a message.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="user">Who asked.</param>
    /// <param name="action">What was tried, a literal of the module's.</param>
    /// <param name="target">What it was aimed at: a dead letter's id.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    /// <param name="tenantId">The tenant of what was aimed at, or <see langword="null" />.</param>
    public static void StoreDenied(this ILogger logger, string user, string action, string target, string store, string? tenantId)
    {
        (user, action, target, store) = (StudioLogValue.Cap(user)!, StudioLogValue.Cap(action)!, StudioLogValue.Cap(target)!, StudioLogValue.Cap(store)!);
        string tenant = StudioLogValue.Cap(tenantId) ?? string.Empty;

        StoreDeniedCore(logger, user, action, target, store, tenant);
    }

    [LoggerMessage(EventId = 9703, EventName = "WolverineStoreDenied", Level = LogLevel.Warning, Message = "Data Studio user {User} was refused {Action} of {Target} in Wolverine message store {Store}, tenant {TenantId}")]
    private static partial void StoreDeniedCore(ILogger logger, string user, string action, string target, string store, string tenantId);

    /// <summary>9704: one dead letter, its headers and body, was shown to a visitor.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="user">Who opened it.</param>
    /// <param name="id">The dead letter's id.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    /// <param name="tenantId">The dead letter's own tenant, or <see langword="null" />.</param>
    public static void DeadLetterOpened(this ILogger logger, string user, string id, string store, string? tenantId)
    {
        (user, id, store) = (StudioLogValue.Cap(user)!, StudioLogValue.Cap(id)!, StudioLogValue.Cap(store)!);
        string tenant = StudioLogValue.Cap(tenantId) ?? string.Empty;

        DeadLetterOpenedCore(logger, user, id, store, tenant);
    }

    [LoggerMessage(EventId = 9704, EventName = "DeadLetterOpened", Level = LogLevel.Information, Message = "Data Studio user {User} opened dead letter {Id} of Wolverine message store {Store}, tenant {TenantId}")]
    private static partial void DeadLetterOpenedCore(ILogger logger, string user, string id, string store, string tenantId);

    /// <summary>9705: a host's audit sink threw or ran out of time. The write it was told about stands, and the page says that the application's audit record could not be written.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">What the sink threw, or the timeout.</param>
    /// <param name="sink">The sink's type name: the host's text.</param>
    /// <param name="action">What the record was about: <c>Replay</c>, <c>Discard</c> or <c>Open</c>.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    /// <param name="tenantId">The tenant the action named, or <see langword="null" />.</param>
    public static void AuditSinkFailed(this ILogger logger, Exception exception, string sink, string action, string store, string? tenantId)
    {
        (sink, action, store) = (StudioLogValue.Cap(sink)!, StudioLogValue.Cap(action)!, StudioLogValue.Cap(store)!);
        string tenant = StudioLogValue.Cap(tenantId) ?? string.Empty;

        AuditSinkFailedCore(logger, exception, sink, action, store, tenant);
    }

    [LoggerMessage(EventId = 9705, EventName = "WolverineAuditSinkFailed", Level = LogLevel.Error, Message = "Data Studio could not record {Action} in Wolverine message store {Store}, tenant {TenantId} with the application's audit sink {Sink}: the action stands")]
    private static partial void AuditSinkFailedCore(ILogger logger, Exception exception, string sink, string action, string store, string tenantId);

    /// <summary>9706: a host's replay gate threw or ran out of time while it was asked about a message type: the replay is refused.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">What the gate threw, or the timeout.</param>
    /// <param name="gate">The gate's type name: the host's text.</param>
    /// <param name="messageType">The message type it was asked about, as Wolverine stored it.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    public static void ReplayGateFailed(this ILogger logger, Exception exception, string gate, string messageType, string store)
    {
        (gate, messageType, store) = (StudioLogValue.Cap(gate)!, StudioLogValue.Cap(messageType)!, StudioLogValue.Cap(store)!);

        ReplayGateFailedCore(logger, exception, gate, messageType, store);
    }

    [LoggerMessage(EventId = 9706, EventName = "WolverineReplayGateFailed", Level = LogLevel.Error, Message = "Data Studio could not ask the application's replay gate {Gate} about message type {MessageType} in Wolverine message store {Store}: the replay is refused")]
    private static partial void ReplayGateFailedCore(ILogger logger, Exception exception, string gate, string messageType, string store);

    /// <summary>9707: the host's replay confirmation threw or ran out of time while it was asked what a visitor has to confirm: the dead letter is not replayed.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">What the confirmation threw, or the timeout.</param>
    /// <param name="confirmation">The confirmation's type name: the host's text.</param>
    /// <param name="messageType">The dead letter's message type, as Wolverine stored it.</param>
    /// <param name="id">The dead letter's id.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    public static void ReplayConfirmationFailed(this ILogger logger, Exception exception, string confirmation, string messageType, Guid id, string store)
    {
        (confirmation, messageType, store) = (StudioLogValue.Cap(confirmation)!, StudioLogValue.Cap(messageType)!, StudioLogValue.Cap(store)!);

        ReplayConfirmationFailedCore(logger, exception, confirmation, messageType, id, store);
    }

    [LoggerMessage(EventId = 9707, EventName = "WolverineReplayConfirmationFailed", Level = LogLevel.Error, Message = "Data Studio could not ask the application's replay confirmation {Confirmation} about dead letter {Id} of message type {MessageType} in Wolverine message store {Store}: it is not replayed")]
    private static partial void ReplayConfirmationFailedCore(ILogger logger, Exception exception, string confirmation, string messageType, Guid id, string store);

    /// <summary>9708: the host's write hook threw or ran out of time around a replay or a discard.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">What the hook threw, or the timeout.</param>
    /// <param name="hook">The hook's type name: the host's text.</param>
    /// <param name="action">What it was called around: <c>Replay</c> or <c>Discard</c>.</param>
    /// <param name="store">The store's address as Wolverine writes it.</param>
    /// <param name="tenantId">The tenant the action named, or <see langword="null" />.</param>
    /// <param name="ran">Whether Wolverine's statement had run by then: the hook's transaction decides whether it was kept. When it had not, nothing was written.</param>
    public static void WriteHookFailed(this ILogger logger, Exception exception, string hook, string action, string store, string? tenantId, bool ran)
    {
        (hook, action, store) = (StudioLogValue.Cap(hook)!, StudioLogValue.Cap(action)!, StudioLogValue.Cap(store)!);
        string tenant = StudioLogValue.Cap(tenantId) ?? string.Empty;

        WriteHookFailedCore(logger, exception, hook, action, store, tenant, ran);
    }

    [LoggerMessage(EventId = 9708, EventName = "WolverineWriteHookFailed", Level = LogLevel.Error, Message = "Data Studio could not finish {Action} in Wolverine message store {Store}, tenant {TenantId} with the application's write hook {Hook} (the statement had run: {StatementRan})")]
    private static partial void WriteHookFailedCore(ILogger logger, Exception exception, string hook, string action, string store, string tenantId, bool statementRan);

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
