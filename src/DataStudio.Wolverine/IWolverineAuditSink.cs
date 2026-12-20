namespace DataStudio.Wolverine;

/// <summary>
/// The host's own audit sink for the Wolverine module (AGENTS.md D57): a service the host registers in its own container (<c>services.AddSingleton&lt;IWolverineAuditSink, MySink&gt;()</c>) and the module calls once per
/// replay, discard and opening of a dead letter, at the moments that write log events 9700, 9701 and 9704. It is called when the action ran, when it failed, when it was not run, when it may have run and when a
/// <see cref="IWolverineReplayGate" /> refused it, and never for a refusal by a capability or a policy. Every registered sink is called, each on its own: one sink's failure does not skip the next. A sink that throws or runs
/// out of <see cref="WolverineModuleOptions.QueryTimeout" /> never undoes or hides the write: the page says the action ran and the application's audit record failed, and the log says so as event 9705.
/// </summary>
public interface IWolverineAuditSink
{
    /// <summary>
    /// Records one action. The record carries what the log line carries, and never a body, a header or the exception message of a dead letter. <paramref name="cancellationToken" /> is cancelled at
    /// <see cref="WolverineModuleOptions.QueryTimeout" />, and never because the visitor left: a write that ran always reaches its audit record.
    /// </summary>
    /// <param name="record">What was done, by whom and to what.</param>
    /// <param name="cancellationToken">Cancelled when the sink has taken longer than <see cref="WolverineModuleOptions.QueryTimeout" />.</param>
    Task RecordAsync(WolverineAuditRecord record, CancellationToken cancellationToken);
}
