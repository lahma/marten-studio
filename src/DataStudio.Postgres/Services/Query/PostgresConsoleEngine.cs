using System.Net.Sockets;

using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

using Npgsql;

namespace DataStudio.Postgres.Services.Query;

/// <summary>
/// What Postgres does for the kit's SQL console (P205A): the statement guard, the Explain prefixes, and the guarded session - <see cref="ReadOnlySqlSession" />'s
/// read-only transaction, <c>statement_timeout</c> and role - that actually makes a typed statement safe (D13). The gate, the audit and the log are the kit's
/// (<see cref="DatabaseConsoleService" />).
/// </summary>
internal sealed class PostgresConsoleEngine(IStudioSettings settings) : IDatabaseConsoleEngine
{
    /// <inheritdoc />
    public ConsoleExplainModes ExplainModes => ConsoleExplainModes.Plan | ConsoleExplainModes.Analyze;

    /// <inheritdoc />
    public bool HasNotices => true;

    /// <inheritdoc />
    public IReadOnlyList<(string Title, string Snippet, string? Alias)> Examples => ConsoleExamples.All;

    /// <inheritdoc />
    public ConsoleGuardResult Check(string? statement) => ReadOnlySqlGuard.Check(statement).ToConsole();

    /// <inheritdoc />
    public ConsoleSent Wrap(string statement, SqlExplain explain)
    {
        ArgumentNullException.ThrowIfNull(statement);

        string sent = ExplainStatements.Wrap(statement, explain);

        return new ConsoleSent(sent, sent.Length - statement.Length);
    }

    /// <inheritdoc />
    public ConsoleRefusal? RefuseBeforeRun() => null;

    /// <inheritdoc />
    public string? DescribeError(SqlError error, TimeSpan timeout, DatabaseText text) => PostgresSqlErrors.Describe(error, timeout, text);

    /// <inheritdoc />
    /// <remarks>Postgres counts from one, in the statement it was sent; the editor's caret is zero-based, in the statement as typed.</remarks>
    public int ErrorOffset(SqlError error, ConsoleSent sent)
    {
        ArgumentNullException.ThrowIfNull(error);

        int position = error.Position - 1 - sent.PrefixLength;

        return error.Position > 0 && position >= 0 ? position : -1;
    }

    /// <inheritdoc />
    public async Task<ConsoleOutcome> RunAsync(ResolvedSource resolved, ConsoleStatement statement, ConsoleLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(limits);

        // The one place the opaque binding is read: a statement a studio composed binds the same values its read bound.
        Action<NpgsqlCommand>? bind = statement.Binding switch
        {
            null => null,
            Action<NpgsqlCommand> action => action,
            _ => throw new ArgumentException("A Postgres console binding is an Action<NpgsqlCommand>.", nameof(statement)),
        };

        List<string> notices = [];

        void OnNotice(object? sender, NpgsqlNoticeEventArgs args)
        {
            // Synchronous by construction: an `async` handler on an event is an async void with different spelling,
            // and AGENTS.md hard rule 6 forbids it in every shape.
            if (notices.Count < 50)
            {
                notices.Add(args.Notice.Severity + ": " + args.Notice.MessageText);
            }
        }

        var session = new ReadOnlySqlSession(new ReadOnlySqlOptions
        {
            StatementTimeout = limits.Timeout,
            MaxRows = limits.MaxRows,
            Role = settings.SqlConsoleRole,
            Formatting = new SqlValueFormatterOptions
            {
                MaxCellLength = limits.Cells.MaxCellLength,
                MaxJsonLength = limits.Cells.MaxJsonLength,
                MaxBinaryBytes = limits.Cells.MaxBinaryBytes,
                MaxArrayElements = limits.Cells.MaxArrayElements,
            },
        });

        await using NpgsqlConnection connection = resolved.Target.CreateNpgsqlConnection(StudioConnectionUsage.Read);
        connection.Notice += OnNotice;

        try
        {
            await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);

            SqlResultSet result = await session
                .ExecuteAsync(
                    connection,
                    statement.Sent,
                    bind,
                    // Postgres raises some notices when it parses a statement (an identifier it will truncate) and again when
                    // it runs it: the describe's are dropped here, the statement's kept. A describe that fails never gets here.
                    notices.Clear,
                    cancellationToken)
                .ConfigureAwait(false);

            return new ConsoleOutcome(result.Columns, result.Rows, result.Truncated, result.Duration, notices, result.Error)
            {
                PlanJson = result.Plan,
                PlanUnavailable = result.PlanCharacters is { } characters ? QueryPlanReader.TooLarge(characters) : null,
            };
        }
        catch (Exception exception) when (exception is (NpgsqlException and not PostgresException) or SocketException)
        {
            // The connection itself, rather than the statement: nothing ran, and the page says so with the same shape it uses for a
            // SQLSTATE. A host name that does not resolve reaches here as the SocketException itself - Npgsql 9.0.4 does not wrap it -
            // and used to escape unaudited.
            return new ConsoleOutcome([], [], false, TimeSpan.Zero, notices, new SqlError("08006", exception.Message, 0, null, null))
            {
                ConnectionFailed = true,
            };
        }
        finally
        {
            connection.Notice -= OnNotice;
        }
    }
}
