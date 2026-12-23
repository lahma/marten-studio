namespace DataStudio.Database.Services.Query;

/// <summary>What the SQL console was asked to run.</summary>
/// <param name="Statement">
/// The statement as typed. Never rewritten before it is sent - but for <see cref="Explain" />, which the engine puts its plan prefix in front
/// of once the guard has let it through.
/// </param>
internal sealed record SqlConsoleRequest(string Statement)
{
    /// <summary>
    /// Whether to run it as typed, plan it, or plan and run it - the console's Explain buttons (X1, K1). <see cref="SqlExplain.None" /> by default.
    /// </summary>
    public SqlExplain Explain { get; init; }
}

/// <summary>
/// What the SQL console came back with, including the two ways it can refuse before the engine sees anything.
/// </summary>
/// <param name="Columns">The columns, with the type of each for the grid header.</param>
/// <param name="Rows">The rows, already formatted and capped by the engine.</param>
/// <param name="Truncated">Whether the reader was stopped at the row cap.</param>
/// <param name="RowLimit">The row cap that was in force.</param>
/// <param name="Duration">How long the statement took.</param>
/// <param name="Notices">Anything the engine raised as a notice, for the Messages tab.</param>
/// <param name="Error">The engine's error, when there was one.</param>
/// <param name="Rejection">The guard's refusal, when the statement was never sent.</param>
internal sealed record SqlConsoleResult(
    IReadOnlyList<SqlResultColumn> Columns,
    IReadOnlyList<IReadOnlyList<SqlCell>> Rows,
    bool Truncated,
    int RowLimit,
    TimeSpan Duration,
    IReadOnlyList<string> Notices,
    SqlError? Error,
    SqlRejection? Rejection)
{
    /// <summary>Whether the statement ran and the engine was happy with it.</summary>
    public bool Succeeded => Error is null && Rejection is null;

    /// <summary>
    /// The plan, whole, when the statement was an <c>EXPLAIN (FORMAT JSON)</c> - typed, or asked for by an Explain button - for the module's
    /// own plan view (X1). The grid's cell of it is capped; this is not.
    /// </summary>
    public string? PlanJson { get; init; }

    /// <summary>The plan, as a tree of text the kit draws itself, when the engine's plan is not JSON (<see cref="ConsolePlanNode" />).</summary>
    public IReadOnlyList<ConsolePlanNode>? PlanTree { get; init; }

    /// <summary>
    /// Whether <see cref="Error" /> is a failure of the connection itself, with nothing run, and not the engine's answer to the statement: state
    /// only, which the editor reads to leave its box unmarked. The service sets it from what the engine reported.
    /// </summary>
    public bool ConnectionFailed { get; init; }

    /// <summary>Why a plan the statement returned is not drawn - it is larger than the studio draws - or <see langword="null" />.</summary>
    public string? PlanUnavailable { get; init; }

    /// <summary>Whether the plan is beside rows that are the answer: the grid is drawn and the plan waits on its tab.</summary>
    public bool PlanBesideRows { get; init; }

    /// <summary>Whether <see cref="PlanTree" /> is not the whole plan, though no row was cut.</summary>
    public bool PlanCut { get; init; }

    /// <summary>What the statement read, when the engine says it; drawn under the result.</summary>
    public ConsoleReads? Reads { get; init; }

    /// <summary>Whether the result is a plan, drawn as one: the grid is not shown beside it.</summary>
    public bool HasPlan => !PlanBesideRows && (PlanJson is not null || PlanTree is { Count: > 0 });

    /// <summary>The result of a statement the guard refused.</summary>
    public static SqlConsoleResult Refused(SqlRejection rejection, int rowLimit) =>
        new([], [], false, rowLimit, TimeSpan.Zero, [], null, rejection);
}

/// <summary>
/// What one SQL console shows - the statement in its editor, the last result, the error under it and the status
/// line - kept by whoever hosts the console, so that leaving its tab and coming back finds them where they were.
/// </summary>
/// <remarks>
/// Plain state, one per page and never shared: it holds nothing a visitor may not see, because everything in it is
/// what the console already showed this circuit. A scope change forgets the result (<see cref="ForgetResult" />),
/// since a grid read from one database must not sit under another's name.
/// </remarks>
internal sealed class SqlConsoleSession
{
    /// <summary>The statement in the editor.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The last result, or <see langword="null" /> before anything ran in this scope.</summary>
    public SqlConsoleResult? Result { get; set; }

    /// <summary>The error the editor shows, or <see langword="null" />.</summary>
    public string? Error { get; set; }

    /// <summary>Where in <see cref="Text" /> the error is, zero-based, or <c>-1</c> for no caret.</summary>
    public int ErrorPosition { get; set; } = -1;

    /// <summary>
    /// Whether <see cref="Error" /> is a refusal of the statement itself - the guard's, or the database's - which marks the editor's box, and not a
    /// failure that is not about the text (a capability, an authorization, the connection).
    /// </summary>
    public bool ErrorIsStatement { get; set; }

    /// <summary>
    /// Set when <see cref="Error" /> is that the source could not be built, to what the run asked for, so that Retry asks for the same again, whatever the editor holds by
    /// then; <see langword="null" /> for every other error.
    /// </summary>
    public SqlConsoleRequest? Retry { get; set; }

    /// <summary>The status line under the editor: the row count and time, or "Cancelled.".</summary>
    public string? Status { get; set; }

    /// <summary>
    /// The statement an Explain button planned into <see cref="Result" /> - which a what-if (X2) plans again - or
    /// <see langword="null" /> when the result is not one of theirs. The editor's text may have moved on since.
    /// </summary>
    public string? Planned { get; set; }

    /// <summary>Puts a statement into the editor that nobody typed there: an example, a saved query, the address. The error was about the one before it.</summary>
    /// <param name="text">The statement.</param>
    public void Put(string text)
    {
        Text = text;
        ForgetError();
    }

    /// <summary>Forgets the error, with its place and its Retry.</summary>
    public void ForgetError()
    {
        Error = null;
        Retry = null;
        ErrorPosition = -1;
        ErrorIsStatement = false;
    }

    /// <summary>Forgets what the last run answered, its result or its error, as a scope change does.</summary>
    public void ForgetResult()
    {
        Result = null;
        Planned = null;
        ForgetError();
    }
}

/// <summary>
/// The statement guard's refusal, as a value the editor can point at.
/// </summary>
/// <remarks>
/// <see cref="Position" /> is a zero-based character offset into the statement, so the editor can show the offending character with a caret
/// under it rather than only saying that something was wrong.
/// </remarks>
/// <param name="Reason">Which rule refused it, for the tests and the log.</param>
/// <param name="Message">What to tell the person who typed it.</param>
/// <param name="Token">The offending token, when there is one.</param>
/// <param name="Position">Where in the statement the problem is, zero-based.</param>
internal sealed record SqlRejection(string Reason, string Message, string? Token, int Position)
{
    /// <summary>Adapts an engine's guard answer.</summary>
    public static SqlRejection From(ConsoleGuardResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return new SqlRejection(result.Reason, result.Message, result.Token, result.Position);
    }
}
