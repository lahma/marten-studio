using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Services.Database;

/// <summary>
/// What Firebird does for the kit's SQL console (D58): the statement check, and the one statement run by <see cref="FirebirdConsoleRunner" /> through the module's one
/// way to read, as the console's login when the host set one. The gate, the audit and the log are the kit's (<see cref="DatabaseConsoleService" />, D51).
/// </summary>
/// <remarks>
/// <para>
/// <b><see cref="Check" /> is advice.</b> It has no catalog, so it refuses only what a statement says by itself; the run reads the reach map in the statement's own
/// transaction and checks again, and that refusal is audited as this one is.
/// </para>
/// <para>
/// <b>The statement is sent as typed</b>, Explain included: its plan is asked of the prepared statement, which is never run.
/// </para>
/// </remarks>
internal sealed class FirebirdConsoleEngine(FirebirdReader reader, FirebirdConsoleLogin login, IOptions<FirebirdOptions> options) : IDatabaseConsoleEngine
{
    /// <summary>A catalog with nothing in it: what the check knows before it has read one. A login of its own is assumed, which refuses nothing for want of one.</summary>
    private static readonly FirebirdReachMap NoCatalog = FirebirdReach.Close(FirebirdReachRows.Empty);

    /// <inheritdoc />
    public ConsoleExplainModes ExplainModes => ConsoleExplainModes.Plan;

    /// <inheritdoc />
    public bool HasNotices => false;

    /// <inheritdoc />
    public IReadOnlyList<(string Title, string Snippet, string? Alias)> Examples => FirebirdConsoleStatements.Examples;

    /// <inheritdoc />
    public ConsoleGuardResult Check(string? statement)
    {
        FirebirdCheckResult check = FirebirdStatementCheck.Check(statement ?? string.Empty, NoCatalog, hasConsoleLogin: true);

        return new ConsoleGuardResult(check.Allowed, check.Allowed ? string.Empty : check.Refusal.ToString(), check.Message, check.Token, check.Position);
    }

    /// <inheritdoc />
    public ConsoleSent Wrap(string statement, SqlExplain explain) => new(statement, 0);

    /// <inheritdoc />
    public async Task<ConsoleOutcome> RunAsync(ResolvedSource resolved, ConsoleStatement statement, ConsoleLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(limits);

        try
        {
            FirebirdDatabase database = resolved.Target as FirebirdDatabase ?? throw new FirebirdModuleException(FirebirdWords.ReadsOnlyItsOwnDatabases);

            return await FirebirdConsoleRunner
                .RunAsync(
                    reader,
                    login.Apply(database),
                    login.IsConfigured,
                    statement.Sent,
                    statement.Explain != SqlExplain.None,
                    limits,
                    options.Value.NoneCharacterSet,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (StudioSourceTimeoutException exception)
        {
            return new ConsoleOutcome([], [], false, limits.Timeout, [], FirebirdConsoleErrors.TimedOut(exception.Message));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The login, the connection string or the connection itself, or a server that ended the read: what the module says of it, and never the provider's own
            // message, which can name a path. A value, so that it is audited.
            return new ConsoleOutcome([], [], false, TimeSpan.Zero, [], new SqlError(FirebirdConsoleErrors.NoState, StudioHostFailure.Words(exception, FirebirdText.Instance), 0, null, null))
            {
                ConnectionFailed = true,
            };
        }
    }

    /// <inheritdoc />
    public string? DescribeError(SqlError error, TimeSpan timeout, DatabaseText text) => null;
}
