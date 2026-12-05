namespace DataStudio.Database.Services.Query;

/// <summary>
/// The read-only SQL console: one statement, against the database a scope names, in the engine's own guarded session. Every database module
/// offers it, and its pages ask for nothing else.
/// </summary>
/// <remarks>
/// <b>What an implementation must not do.</b> Open anything but the resolved database's own connection; run a statement outside the engine's
/// guarded session; skip the capability or the write policy for any reason; or hand the statement to anything that would compose a tenant or
/// soft-delete predicate around it as if it were scoped - it is not, and saying so is the console's job.
/// </remarks>
internal interface IDatabaseConsoleService
{
    /// <summary>Runs one statement in the read-only SQL console.</summary>
    /// <param name="scope">The scope the console is pointed at; its tenant is ignored, never applied.</param>
    /// <param name="request">The statement and what to do with it.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <exception cref="StudioCapabilityDeniedException">
    /// <see cref="StudioCapability.RunSql" /> is off, or the studio is read-only. Nothing is sent.
    /// </exception>
    /// <exception cref="StudioNotAuthorizedException">The write policy refused this scope for <c>RunSql</c>. Nothing is sent.</exception>
    Task<SqlConsoleResult> RunSqlAsync(StudioScope scope, SqlConsoleRequest request, CancellationToken cancellationToken = default);
}
