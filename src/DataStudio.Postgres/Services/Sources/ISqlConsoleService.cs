using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Query;

namespace DataStudio.Postgres.Services.Sources;

/// <summary>
/// The read-only SQL console: one statement, against the database a scope names, as the visitor's console role.
/// </summary>
/// <remarks>
/// <para>
/// Shared by every studio, because nothing in it is a store's: the gate is <see cref="StudioCapability.RunSql" />, the
/// scope is resolved with the capability named and <em>no tenant</em> (D27's "reach, not scope": nothing narrows a
/// typed statement to a tenant), the statement passes <c>ReadOnlySqlGuard</c> for a nicer refusal, and the real guard
/// is the transaction - <c>ReadOnlySqlSession</c>'s <c>SET TRANSACTION READ ONLY</c>, <c>statement_timeout</c> and
/// <c>SET LOCAL ROLE</c> to the console role (D13). Every run and every refusal is audited and logged (9204, 9205).
/// </para>
/// <para>
/// <b>What an implementation must not do.</b> Open anything but the resolved database's own connection
/// (<see cref="IStudioDatabase.CreateConnection" />); run a statement outside the read-only session; skip the capability
/// or the write policy for any reason; or hand the statement to anything that would compose a tenant or soft-delete
/// predicate around it as if it were scoped - it is not, and saying so is the console's job.
/// </para>
/// </remarks>
internal interface ISqlConsoleService
{
    /// <summary>
    /// Runs one statement in the read-only SQL console.
    /// </summary>
    /// <param name="scope">The scope the console is pointed at; its tenant is ignored, never applied.</param>
    /// <param name="request">The statement and its paging.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <exception cref="StudioCapabilityDeniedException">
    /// <see cref="StudioCapability.RunSql" /> is off, or the studio is read-only. Nothing is sent.
    /// </exception>
    /// <exception cref="StudioNotAuthorizedException">
    /// The write policy refused this scope for <c>RunSql</c>. Nothing is sent.
    /// </exception>
    Task<SqlConsoleResult> RunSqlAsync(StudioScope scope, SqlConsoleRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// X2: the statement's plan now and under one hypothetical index hypopg imagines - behind the console's own gate
    /// (<c>RunSql</c>, the write policy for the database as a whole, the statement guard), in its read-only transaction, and
    /// audited as a <c>RunSql</c> run. Every refusal is a value; nothing is thrown but for cancellation.
    /// </summary>
    /// <param name="scope">The scope the console is pointed at; its tenant is ignored, never applied.</param>
    /// <param name="statement">The statement as typed - the one the Explain buttons planned.</param>
    /// <param name="index">The index to imagine: one the plan suggested (<see cref="HypotheticalIndexCandidates" />).</param>
    /// <param name="cancellationToken">Cancels the what-if; never the reset that follows it.</param>
    Task<WhatIfResult> WhatIfAsync(StudioScope scope, string statement, HypotheticalIndex index, CancellationToken cancellationToken = default);

    /// <summary>
    /// X3 (issue #28): the Query › Plan page's plan of a statement - planned, analyzed, or as the generic or a custom plan of a
    /// statement with <c>$n</c> placeholders - through the console's own gate, in its read-only transaction and under its
    /// statement timeout, audited as a <c>RunSql</c> run exactly as the console's Explain buttons are. A statement the guard
    /// refuses, an <c>EXPLAIN</c> typed already and a request that cannot be planned come back as a <see cref="PlanRunResult.Rejection" />;
    /// <c>EXPLAIN ANALYZE</c> runs only under the console's guard, so a write is never analyzed.
    /// </summary>
    /// <param name="scope">The scope the console is pointed at; its tenant is ignored, never applied.</param>
    /// <param name="request">The statement, the mode, the options and the values.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <exception cref="StudioCapabilityDeniedException">
    /// <see cref="StudioCapability.RunSql" /> is off, or the studio is read-only. Nothing is sent.
    /// </exception>
    /// <exception cref="StudioNotAuthorizedException">
    /// The write policy refused this scope for <c>RunSql</c>. Nothing is sent.
    /// </exception>
    Task<PlanRunResult> PlanAsync(StudioScope scope, PlanRunRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// 0.10-B (issue #28): the Plan page's "What if?" in place - the page's own statement, with its values, planned before and
    /// after one hypothetical index hypopg imagines (X2's engine), behind the console's own gate (<c>RunSql</c>, the write policy for
    /// the database as a whole, the statement guard), in its read-only transaction, audited as a <c>RunSql</c> run. Both plans are
    /// plain plans: a hypothetical index serves <c>EXPLAIN</c> alone. Only an index the studio's builder writes is imagined - its
    /// definition is built again here from its parts. Every refusal is a value; nothing is thrown but for cancellation.
    /// </summary>
    /// <param name="scope">The scope the console is pointed at; its tenant is ignored, never applied.</param>
    /// <param name="request">The statement, the mode (never analyzed here) and the values; its settings and timeout are not applied.</param>
    /// <param name="index">The index to imagine: one the plan suggested.</param>
    /// <param name="cancellationToken">Cancels the what-if; never the reset that follows it.</param>
    Task<WhatIfResult> PlanWhatIfAsync(StudioScope scope, PlanRunRequest request, HypotheticalIndex index, CancellationToken cancellationToken = default);
}
