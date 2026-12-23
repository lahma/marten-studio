using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services.Query;

/// <summary>
/// What one database engine does for the kit's SQL console (P205A): it reads the statement as typed, wraps it for an Explain button, opens
/// its own guarded session, runs the one statement in it and describes what went wrong. Everything the visitor is allowed to do - the
/// capability, the scope and the write policy, the audit, the log, the row cap - is the kit's (<see cref="DatabaseConsoleService" />, D51),
/// and the guard that makes it safe is the engine's (D13, D52).
/// </summary>
/// <remarks>
/// <para>
/// <b>Registered by the module, one per process</b>, before the module calls <c>DatabaseKitRegistration.AddDatabaseConsole</c>, as it registers
/// its catalog and row sources. It holds no SQL the kit sees: the Explain prefix is the engine's text (<see cref="Wrap" />), and the kit
/// knows only the statement as typed and as sent.
/// </para>
/// <para>
/// <b>What an implementation must not do.</b> Open anything but the resolved source's own connection; run a statement outside its guarded
/// session; skip the guard because the kit's check passed; or return a statement the visitor did not send as the one that ran.
/// </para>
/// </remarks>
internal interface IDatabaseConsoleEngine
{
    /// <summary>
    /// The advisory guard over the statement as typed - a nicer sentence than the engine's own refusal, never the boundary. Pure: no connection.
    /// </summary>
    /// <param name="statement">The statement as typed.</param>
    ConsoleGuardResult Check(string? statement);

    /// <summary>Which Explain buttons the engine has.</summary>
    ConsoleExplainModes ExplainModes { get; }

    /// <summary>
    /// <paramref name="statement" /> as sent for <paramref name="explain" />, and the length of what was put in front of it, which an error's
    /// position counts. SQL text, so the engine's own.
    /// </summary>
    /// <param name="statement">The statement as typed.</param>
    /// <param name="explain">What the button asked for.</param>
    ConsoleSent Wrap(string statement, SqlExplain explain);

    /// <summary>
    /// A reason the engine cannot run anything at all, which is not about the statement - a library too old to be trusted with a typed
    /// statement - or <see langword="null" /> to go on. Asked after the capability and the scope are resolved, so the refusal is audited under
    /// the right scope, and before the guard and any connection; a visitor with no <c>RunSql</c> never reaches it.
    /// </summary>
    ConsoleRefusal? RefuseBeforeRun() => null;

    /// <summary>
    /// Runs one statement in the engine's own guarded session. An error the visitor's statement caused is a value (<see cref="ConsoleOutcome.Error" />),
    /// and so is a failure of the connection itself (<see cref="ConsoleOutcome.ConnectionFailed" />); cancellation is an
    /// <see cref="OperationCanceledException" /> the kit audits and rethrows.
    /// </summary>
    /// <param name="resolved">The database the gate resolved.</param>
    /// <param name="statement">What to run.</param>
    /// <param name="limits">The row cap, the timeout and the cell caps.</param>
    /// <param name="cancellationToken">Cancels the statement itself.</param>
    Task<ConsoleOutcome> RunAsync(ResolvedSource resolved, ConsoleStatement statement, ConsoleLimits limits, CancellationToken cancellationToken);

    /// <summary>The headline the page shows above the engine's own message, or <see langword="null" /> when the message says it all.</summary>
    /// <param name="error">What the engine said.</param>
    /// <param name="timeout">The timeout the statement ran under.</param>
    /// <param name="text">The module's words, for the option a sentence names.</param>
    string? DescribeError(SqlError error, TimeSpan timeout, DatabaseText text);

    /// <summary>
    /// Where in the statement as typed <paramref name="error" /> points, zero-based, or <c>-1</c> for no caret.
    /// </summary>
    /// <remarks>
    /// An error's position counts from one, in the statement as sent; the editor's caret is zero-based, in the statement as typed. An engine that says where an error is
    /// puts it in <see cref="SqlError.Position" /> so, and a position of zero is none.
    /// </remarks>
    /// <param name="error">What the engine said.</param>
    /// <param name="sent">How the statement was sent: the length of the prefix its position counts.</param>
    int ErrorOffset(SqlError error, ConsoleSent sent)
    {
        ArgumentNullException.ThrowIfNull(error);

        int position = error.Position - 1 - sent.PrefixLength;

        return error.Position > 0 && position >= 0 ? position : -1;
    }

    /// <summary>The idle console's examples: what each demonstrates, the text, and the alias it is about.</summary>
    IReadOnlyList<(string Title, string Snippet, string? Alias)> Examples { get; }

    /// <summary>Whether the engine has a notice channel: when it has none, the Messages tab is not drawn.</summary>
    bool HasNotices { get; }
}

/// <summary>Which Explain buttons an engine has.</summary>
[Flags]
internal enum ConsoleExplainModes
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>Explain: the statement's plan, planned and never run.</summary>
    Plan = 1,

    /// <summary>Explain analyze: the statement run and measured.</summary>
    Analyze = 2,
}

/// <summary>The statement as sent, and the length of what was put in front of the typed one.</summary>
/// <param name="Text">The whole statement as sent.</param>
/// <param name="PrefixLength">How many characters precede the statement as typed.</param>
internal readonly record struct ConsoleSent(string Text, int PrefixLength);

/// <summary>What the engine is asked to run.</summary>
/// <param name="Typed">The statement as typed.</param>
/// <param name="Sent">The statement as sent.</param>
/// <param name="Explain">What an Explain button asked for.</param>
/// <param name="Binding">The engine's own binding for a composed statement's values; the kit never reads it.</param>
internal sealed record ConsoleStatement(string Typed, string Sent, SqlExplain Explain, object? Binding);

/// <summary>What bounds one run.</summary>
/// <param name="MaxRows">The row cap: one row past it is read only to say "capped", and no <c>limit</c> is ever appended.</param>
/// <param name="Timeout">The statement timeout.</param>
/// <param name="Cells">The caps on one cell.</param>
internal sealed record ConsoleLimits(int MaxRows, TimeSpan Timeout, ConsoleCellCaps Cells);

/// <summary>An engine's advisory guard answer.</summary>
/// <param name="Allowed">Whether the statement may go on.</param>
/// <param name="Reason">Which rule refused it, for the log; empty when allowed.</param>
/// <param name="Message">What to tell the person who typed it; empty when allowed.</param>
/// <param name="Token">The offending token, or the statement's first one when it is allowed.</param>
/// <param name="Position">Where in the statement the problem is, zero-based.</param>
/// <param name="IsExplain">Whether the statement is an <c>EXPLAIN</c> already, which an Explain button refuses.</param>
internal sealed record ConsoleGuardResult(bool Allowed, string Reason, string Message, string? Token, int Position, bool IsExplain = false);

/// <summary>A reason the engine cannot run anything at all.</summary>
/// <param name="Reason">A short name for the log (<c>LibraryTooOld</c>).</param>
/// <param name="Message">What to tell the visitor.</param>
internal sealed record ConsoleRefusal(string Reason, string Message);

/// <summary>What an engine's run came back with: a <see cref="SqlConsoleResult" /> without the guard's rejection, which is the kit's.</summary>
/// <param name="Columns">The columns, empty when the statement failed.</param>
/// <param name="Rows">The rows, already formatted and capped.</param>
/// <param name="Truncated">Whether the reader was stopped at the row cap.</param>
/// <param name="Duration">How long the statement took.</param>
/// <param name="Notices">Anything the engine raised as a notice.</param>
/// <param name="Error">The engine's error, when there was one.</param>
internal sealed record ConsoleOutcome(
    IReadOnlyList<SqlResultColumn> Columns,
    IReadOnlyList<IReadOnlyList<SqlCell>> Rows,
    bool Truncated,
    TimeSpan Duration,
    IReadOnlyList<string> Notices,
    SqlError? Error)
{
    /// <summary>
    /// Whether <see cref="Error" /> is the connection itself rather than the statement: nothing ran, and the audit says what the engine said.
    /// </summary>
    public bool ConnectionFailed { get; init; }

    /// <summary>The plan, whole, for the module's own plan view, when the result is a plan the engine draws in JSON.</summary>
    public string? PlanJson { get; init; }

    /// <summary>The plan as a tree of text the kit draws, when the result is a plan the engine draws as one.</summary>
    public IReadOnlyList<ConsolePlanNode>? PlanTree { get; init; }

    /// <summary>Why a plan the statement returned is not kept - it is larger than the studio draws - or <see langword="null" />.</summary>
    public string? PlanUnavailable { get; init; }

    /// <summary>
    /// Whether the statement ran and its rows are the answer, with <see cref="PlanTree" /> beside them: the grid is drawn and the plan waits on its own tab.
    /// Unset, a plan is the result and no grid is drawn.
    /// </summary>
    public bool PlanBesideRows { get; init; }

    /// <summary>Whether <see cref="PlanTree" /> is not the whole plan, though no row was cut: the tree's counts say they are of the lines shown.</summary>
    public bool PlanCut { get; init; }

    /// <summary>What the statement read, as the engine counted it, or <see langword="null" />: nothing is drawn then.</summary>
    public ConsoleReads? Reads { get; init; }

    /// <summary>
    /// The engine's refusal of the statement, decided inside its own session - from what only the database can say - with nothing run. The service audits it as a
    /// refusal and answers it as the guard's, so <see cref="Error" /> is not read with it.
    /// </summary>
    public SqlRejection? Rejection { get; init; }
}

/// <summary>
/// What a statement read, drawn under its result: one line and a small table. Every word is the module's, so that a module that fills none draws nothing and
/// the kit has no sentence of its own for it.
/// </summary>
/// <param name="Summary">The one line.</param>
/// <param name="TableLabel">What the table's scroll region is called.</param>
/// <param name="TableHeader">The heading over the names.</param>
/// <param name="SequentialHeader">The heading over the records read one after another.</param>
/// <param name="IndexedHeader">The heading over the records read through an index.</param>
/// <param name="Tables">The tables read, in the order they are drawn; empty draws the line alone.</param>
internal sealed record ConsoleReads(
    string Summary,
    string TableLabel,
    string TableHeader,
    string SequentialHeader,
    string IndexedHeader,
    IReadOnlyList<ConsoleTableReads> Tables);

/// <summary>The records a statement read from one table.</summary>
/// <param name="Table">The table's name.</param>
/// <param name="Sequential">Records read one after another.</param>
/// <param name="Indexed">Records read through an index.</param>
internal sealed record ConsoleTableReads(string Table, long Sequential, long Indexed);

/// <summary>One line of a plan drawn as a tree.</summary>
/// <param name="Id">The line's own number; only unique within one plan.</param>
/// <param name="ParentId">The <see cref="Id" /> of the line it belongs under, or one that is not in the plan for a root.</param>
/// <param name="Text">What the engine said of it.</param>
/// <param name="Mark">What the module reads in that text, for the tree to say beside it; <see cref="ConsolePlanMark.None" /> for a line it says nothing about.</param>
internal sealed record ConsolePlanNode(long Id, long ParentId, string Text, ConsolePlanMark Mark = ConsolePlanMark.None);

/// <summary>
/// What a line of a plan says it does, as the engine's module read it in the engine's own words. The module sets it, the kit only draws it: it
/// restates the line and passes no verdict on it.
/// </summary>
internal enum ConsolePlanMark
{
    /// <summary>Nothing to point out: the line is drawn as the engine's text alone.</summary>
    None,

    /// <summary>The line reads a whole table.</summary>
    FullScan,

    /// <summary>The line reads through an index.</summary>
    Index,

    /// <summary>The line sorts.</summary>
    Sort,
}
