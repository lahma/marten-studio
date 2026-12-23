namespace DataStudio.Wolverine;

/// <summary>
/// What a visitor must read and confirm before a dead letter is replayed whose <see cref="IWolverineReplayGate" /> answered <see cref="WolverineReplayVerdict.Confirm" /> (AGENTS.md D57): a service the host registers in its own container
/// (<c>services.AddSingleton&lt;IWolverineReplayConfirmation, MyConfirmation&gt;()</c>). The module asks for the lines when the visitor presses Replay on that dead letter's page, shows them as plain text, and replays only once the visitor
/// ticked that they were read; what was confirmed is in <see cref="WolverineAuditRecord.Confirmation" />. A host registers one: a second one refuses the application at start. With none, a type whose gate asks for a confirmation cannot be replayed.
/// </summary>
public interface IWolverineReplayConfirmation
{
    /// <summary>
    /// The lines the visitor must read and confirm, each shown on a line of its own. No line, an exception (event 9707) or no answer within <see cref="WolverineModuleOptions.QueryTimeout" /> means that nothing can be confirmed, so the dead letter
    /// is not replayed. At most 50 lines of 1,000 characters are shown, and what was left out is said.
    /// </summary>
    /// <param name="question">The dead letter, by its id: the module never deserializes a message, so a host that needs its content reads it itself.</param>
    /// <param name="cancellationToken">Cancelled at <see cref="WolverineModuleOptions.QueryTimeout" />, and when the visitor closes the dialog or leaves the page.</param>
    Task<IReadOnlyList<string>> DescribeAsync(WolverineReplayConfirmationQuestion question, CancellationToken cancellationToken);
}
