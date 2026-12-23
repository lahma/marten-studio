using System.Diagnostics.CodeAnalysis;

namespace DataStudio.Wolverine;

/// <summary>
/// A step of the host's own around the one statement a replay or a discard of dead letters runs (AGENTS.md D57): a service the host registers in its own container (<c>services.AddSingleton&lt;IWolverineWriteHook, MyHook&gt;()</c>), so that it
/// can run the statement in a transaction of its own, together with its audit record. It is called once per replay or discard, after the capability, the policies and the replay gates allowed it, and never for one they refused. A host registers
/// one: a second one refuses the application at start.
/// </summary>
/// <remarks>
/// Wolverine opens a connection of the message store's own data source for the statement and closes it, and Npgsql enlists that connection in an ambient <c>TransactionScope</c> (with <c>TransactionScopeAsyncFlowOption.Enabled</c>). Write first and
/// audit second, on the same <c>NpgsqlDataSource</c>: a second connection that is open at the same time, or one of another data source, aborts the transaction, and nothing is written. <c>Enlist=false</c> in the connection string turns the
/// enlisting off, and the statement then commits alone.
/// </remarks>
public interface IWolverineWriteHook
{
    /// <summary>
    /// Runs one replay or discard. A hook that returns without calling <paramref name="next" /> has written nothing (<see cref="WolverineAuditOutcome.NotRun" />), and so has one that throws before it calls it
    /// (<see cref="WolverineAuditOutcome.Failed" />). One that throws, or runs out of time, after <paramref name="next" /> returned leaves it unknown whether the change was kept (<see cref="WolverineAuditOutcome.Unknown" />): only the host
    /// knows whether it committed. A hook that fails is written as event 9708. To take the write back, throw: one that rolls its transaction back and returns is reported as having succeeded.
    /// </summary>
    /// <param name="write">What is about to be written, by whom.</param>
    /// <param name="next">
    /// Runs Wolverine's statement and says how many dead letters it affected; it throws when the statement failed, so a transaction that is completed only after it never keeps half of the work. Call it at most once: a second call, or one
    /// after the hook ended or ran out of time, throws and runs nothing.
    /// </param>
    /// <param name="cancellationToken">Cancelled at <see cref="WolverineModuleOptions.QueryTimeout" />, which the statement and the hook share, and never because the visitor left.</param>
    /// <returns>What <paramref name="next" /> returned. The studio reports the count of the statement itself, whatever is returned here.</returns>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "next is what .NET calls the rest of a pipeline (IMiddleware, IEndpointFilter), and an implementation names the parameter as it likes.")]
    Task<WolverineWriteReceipt> RunAsync(WolverineWriteContext write, Func<CancellationToken, Task<WolverineWriteReceipt>> next, CancellationToken cancellationToken);
}
