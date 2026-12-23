namespace DataStudio.Database.Services.Database;

/// <summary>A built statement as the kit sees it: the text the "Show SQL" disclosure prints, and what the failure mask must leave alone. What it runs is the engine's.</summary>
internal interface IRowStatement
{
    /// <summary>The exact text sent.</summary>
    string Sql { get; }

    /// <summary>The parameter names as the text spells them - never the values.</summary>
    IReadOnlyList<string> ParameterNames { get; }

    /// <summary>Every value the statement bound as text - what an engine can echo back in a message, and so what a failure mask leaves as the visitor typed it.</summary>
    IEnumerable<string?> BoundText { get; }
}

/// <summary>What an engine can say, from the facts of a catalog read alone, of how big a relation with no row estimate is.</summary>
internal enum RowSizeJudgement
{
    /// <summary>Small enough that nothing has to be read to be sure: a speculative count would be cheap.</summary>
    Small,

    /// <summary>Large enough that a speculative count or a scan is declined.</summary>
    Large,

    /// <summary>The catalog says nothing; the bounded probe (<see cref="IDatabaseRowTransaction.IsAboveThresholdAsync" />), run on the read's own session, decides.</summary>
    Probe,
}

/// <summary>What an engine says about walking a relation, learned from the connection a read is already on.</summary>
/// <param name="KeysetOnLocator">Whether a relation with no key can be walked by its locator, rather than by offset.</param>
/// <param name="NoLocatorNote">What the page says when it cannot and the relation is an ordinary table, or <see langword="null" /> for nothing.</param>
/// <param name="LocatorWalksOnly">
/// Whether the locator serves the unsorted, forward keyset walk and nothing else, because an order that contains it is wrong or ruinous: every other page of a relation with no
/// key then reads no locator and pages by offset with the tie-break columns.
/// </param>
internal sealed record RowWalkCapabilities(bool KeysetOnLocator, string? NoLocatorNote = null, bool LocatorWalksOnly = false)
{
    /// <summary>
    /// Why a cursor holds no place in the key's own order, as the page says it, or <see langword="null" /> where it holds one. A cursor holds a place only where the engine's
    /// order and its comparisons agree; an order it holds none in is paged by offset.
    /// </summary>
    public string? UnplacedKeyOrder { get; init; }

    /// <summary>The columns in whose sort a cursor holds no place, by name, each with what the page says; <see langword="null" /> for none.</summary>
    public IReadOnlyDictionary<string, string>? UnplacedSorts { get; init; }

    /// <summary>Which orders an index serves, or <see langword="null" /> where the catalog's indexes say it, as the kit reads them.</summary>
    public RowServedOrders? ServedOrders { get; init; }

    /// <summary>
    /// The filter operators this engine serves by no index, beyond the two the kit knows no engine does, each with what its chip says; <see langword="null" /> for none.
    /// </summary>
    public IReadOnlyDictionary<RowFilterOperator, string>? UnservedOperators { get; init; }

    /// <summary>
    /// Whether the unsorted, forward page of a table with no key comes in the order its rows are stored - read as the locator walk is, with no order - rather than sorted by
    /// its columns.
    /// </summary>
    public bool UnkeyedInStoredOrder { get; init; }

    /// <summary>
    /// Why a relation that has a primary key is walked by its locator all the same - the key identifies no row - or <see langword="null" />, where "No key" is said of it
    /// as of any other: a module whose engine never lets a primary key hold NULL has nothing to say.
    /// </summary>
    public string? UnusedPrimaryKeyReason { get; init; }
}

/// <summary>
/// The orders of one relation that an index serves, where the catalog's list of indexes does not say it: an index is walked in one direction only, say. A locator walk and,
/// where <see cref="RowWalkCapabilities.UnkeyedInStoredOrder" />, the stored order need no sort; every order not named here does.
/// </summary>
/// <param name="KeyAscending">Whether an index serves the key's order, ascending.</param>
/// <param name="KeyDescending">Whether an index serves it descending.</param>
/// <param name="Unserved">What the sort's chip says of an order no index serves.</param>
internal sealed record RowServedOrders(bool KeyAscending, bool KeyDescending, string Unserved);

/// <summary>What an engine says must hold before a statement is built for one granted relation.</summary>
/// <param name="Source">The row source that builds and runs this relation's statements: the module's own, or one that knows what the engine learned about the relation.</param>
/// <param name="Refusal">Why the relation's rows are not read at all, or <see langword="null" />.</param>
/// <param name="LeftOut">Columns that are never put into SQL, by name, each with why, or <see langword="null" /> for none.</param>
/// <param name="NotSearched">Columns a <c>~</c> search cannot read as text, by name, each with what the filter says of them, or <see langword="null" /> for none.</param>
internal sealed record RowReadGuard(
    IDatabaseRowSource Source,
    string? Refusal = null,
    IReadOnlyDictionary<string, string>? LeftOut = null,
    IReadOnlyDictionary<string, string>? NotSearched = null);

/// <summary>The rows of one read, each row's raw sort value beside it, and whether the read's byte budget cut any cell short.</summary>
/// <param name="Rows">The rows.</param>
/// <param name="SortValues">One per row.</param>
/// <param name="Shortened">Whether any cell was cut because the budget was spent.</param>
internal sealed record RowPageRead(List<TableRow> Rows, List<string?> SortValues, bool Shortened);

/// <summary>
/// What one engine does for the database kit's row reads: it builds the statements, runs them in its own read guard, reads a cell in its own
/// value vocabulary, and says what a failure of its own was. The kit's <c>TableRowService</c> keeps every gate, the filter's parse, the plan, the
/// verdict, the withhold decision, the cursor, the audit and the reference judging. A module's statements are the kit's one skeleton (<c>Internal/Sql/</c>, hard rule 4) written through the
/// module's dialect; the rest of the kit holds no SQL.
/// </summary>
/// <remarks>
/// <para>
/// <b>One session per read.</b> <see cref="BeginReadAsync" /> opens what the engine reads through - Postgres: a connection - after the row gate
/// has said yes, exactly where the service opened a connection before the seam; the walk's capabilities come from it, so a server-version test
/// is asked of the connection the read is on and no other. Every statement then runs inside <see cref="IDatabaseRowSession.InTransactionAsync{T}" />,
/// the engine's read-only guard.
/// </para>
/// <para>
/// A module registers exactly one row source, next to its <see cref="IDatabaseCatalogSource" /> and <see cref="IDatabaseEngine" />.
/// </para>
/// </remarks>
internal interface IDatabaseRowSource
{
    /// <summary>
    /// Asked after the gate has granted a relation and before any statement is built for it. An engine whose read of a relation can do more than read it (a column that is
    /// computed by a function with side effects) refuses the relation or leaves columns out here; every other engine answers itself.
    /// </summary>
    /// <param name="grant">The granted relation.</param>
    /// <param name="cancellationToken">A token.</param>
    Task<RowReadGuard> GuardAsync(DatabaseRowGrant grant, CancellationToken cancellationToken) => Task.FromResult(new RowReadGuard(this));

    /// <summary>The page read.</summary>
    /// <param name="spec">What to read.</param>
    IRowStatement BuildList(TableRowListSpec spec);

    /// <summary>One row, by its key or its locator.</summary>
    /// <param name="schema">The relation's schema, as the catalog spells it.</param>
    /// <param name="name">The relation's name, as the catalog spells it.</param>
    /// <param name="columns">The cells to read.</param>
    /// <param name="keyColumns">The row key's columns.</param>
    /// <param name="keyValues">Their values.</param>
    /// <param name="locator">The row's locator, for a relation with no key.</param>
    /// <param name="caps">The caps.</param>
    IRowStatement BuildRow(
        string schema,
        string name,
        IReadOnlyList<TableRowColumnRead> columns,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        TableRowCaps caps);

    /// <summary>One cell's whole value, up to <paramref name="cap" />.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="column">The column.</param>
    /// <param name="keyColumns">The row key's columns.</param>
    /// <param name="keyValues">Their values.</param>
    /// <param name="locator">The row's locator, for a relation with no key.</param>
    /// <param name="cap">The most bytes to keep.</param>
    IRowStatement BuildCell(
        string schema,
        string name,
        TableRowColumnRead column,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        string? locator,
        int cap);

    /// <summary>The count of the rows a filter keeps, bounded by <paramref name="cap" />.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="filter">The filter's terms.</param>
    /// <param name="cap">How many rows it looks at before it stops.</param>
    IRowStatement BuildCount(string schema, string name, IReadOnlyList<RowFilterTerm> filter, long cap);

    /// <summary>The read of one row's key values for the columns its references name.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="keyColumns">The row key's columns.</param>
    /// <param name="keyValues">Their values.</param>
    /// <param name="wanted">The columns to read.</param>
    /// <param name="locator">The row's locator, for a relation with no key whose engine opens its rows by it (<see cref="RowLocator.OpensRows" />).</param>
    IRowStatement BuildKeyRead(
        string schema,
        string name,
        IReadOnlyList<string> keyColumns,
        IReadOnlyList<string> keyValues,
        IReadOnlyList<string> wanted,
        string? locator = null);

    /// <summary>Whether the row an outbound reference names exists.</summary>
    /// <param name="schema">The far end's schema.</param>
    /// <param name="name">The far end's name.</param>
    /// <param name="columns">The referenced columns.</param>
    /// <param name="values">The values.</param>
    IRowStatement BuildExists(string schema, string name, IReadOnlyList<string> columns, IReadOnlyList<string> values);

    /// <summary>The bounded count of the rows that point at a row, up to <see cref="DatabaseBrowserLimits.InboundCap" />.</summary>
    /// <param name="schema">The pointing table's schema.</param>
    /// <param name="table">The pointing table.</param>
    /// <param name="columns">Its foreign key's columns.</param>
    /// <param name="values">The values to match.</param>
    IRowStatement BuildInboundCount(string schema, string table, IReadOnlyList<string> columns, IReadOnlyList<string> values);

    /// <summary>What a column's cells are, for the grid's styling, from the type the catalog gave it.</summary>
    /// <param name="type">The type, as the engine's catalog spells it.</param>
    Query.SqlCellKind KindOf(string? type);

    /// <summary>
    /// How big a relation that has no row estimate is, from the catalog facts already in hand - never a statement. Asked only when
    /// <see cref="CatalogRelation.EstimatedRows" /> is <see langword="null" /> and the answer matters.
    /// </summary>
    /// <param name="relation">The relation.</param>
    RowSizeJudgement JudgeSize(CatalogRelation relation);

    /// <summary>Whether an exception is a read going wrong, which a page renders rather than throws.</summary>
    /// <param name="exception">The exception.</param>
    bool IsReadFailure(Exception exception);

    /// <summary>A failed read as a value: the engine's code for it and a sentence that names what governs it.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="relation">The relation read, when it is known.</param>
    TableRowError Describe(Exception exception, CatalogRelation? relation);

    /// <summary>
    /// Whether a failure is one the page explains in words and nothing is wrong with the studio or the database - the visitor's own timeout, a
    /// relation changed under the page, a privilege the role was not given.
    /// </summary>
    /// <param name="error">The failure as <see cref="Describe" /> said it.</param>
    /// <param name="exception">The exception.</param>
    bool IsExpected(TableRowError error, Exception exception);

    /// <summary>The engine's message masked through the visitor's withheld schemas, every value the statement bound left as the visitor typed it.</summary>
    /// <param name="message">What the engine said.</param>
    /// <param name="withheldSchemas">The schemas the visitor may not see.</param>
    /// <param name="boundText">What the statement bound.</param>
    string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas, IEnumerable<string?> boundText);

    /// <summary>Opens what a row read goes through, once the row gate has said yes.</summary>
    /// <param name="grant">The grant the read runs under.</param>
    /// <param name="cancellationToken">Cancels the open.</param>
    Task<IDatabaseRowSession> BeginReadAsync(DatabaseRowGrant grant, CancellationToken cancellationToken);
}

/// <summary>One open read: the engine's connection, and the guard every statement of the read runs in.</summary>
internal interface IDatabaseRowSession : IAsyncDisposable
{
    /// <summary>What the engine says about walking the relation, from the connection this read is on.</summary>
    RowWalkCapabilities WalkCapabilities { get; }

    /// <summary>Runs <paramref name="work" /> in the engine's read-only guard.</summary>
    /// <typeparam name="T">What it returns.</typeparam>
    /// <param name="maxRows">The most rows any statement of it may read.</param>
    /// <param name="statementTimeout">The longest one statement may run, or <see langword="null" /> for the studio's <c>QueryTimeout</c>.</param>
    /// <param name="work">The reads.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    Task<T> InTransactionAsync<T>(
        int maxRows,
        TimeSpan? statementTimeout,
        Func<IDatabaseRowTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken);
}

/// <summary>The reads of one guarded call.</summary>
internal interface IDatabaseRowTransaction
{
    /// <summary>The rows of a page or of one row's detail, cell by cell in the engine's value vocabulary, within <paramref name="caps" />.</summary>
    /// <param name="statement">What <see cref="IDatabaseRowSource.BuildList" /> or <see cref="IDatabaseRowSource.BuildRow" /> built.</param>
    /// <param name="caps">The caps.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<RowPageRead> ReadRowsAsync(IRowStatement statement, TableRowCaps caps, CancellationToken cancellationToken);

    /// <summary>One cell's whole value, up to <paramref name="cap" /> bytes.</summary>
    /// <param name="statement">What <see cref="IDatabaseRowSource.BuildCell" /> built.</param>
    /// <param name="shell">The value to fill in.</param>
    /// <param name="cap">The cap the statement was built with.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<TableCellValue> ReadCellAsync(IRowStatement statement, TableCellValue shell, int cap, CancellationToken cancellationToken);

    /// <summary>One row's values for the columns <paramref name="wanted" />, or <see langword="null" /> when there is no such row.</summary>
    /// <param name="statement">What <see cref="IDatabaseRowSource.BuildKeyRead" /> built.</param>
    /// <param name="wanted">The columns it read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyDictionary<string, string?>?> ReadKeyAsync(IRowStatement statement, IReadOnlyList<string> wanted, CancellationToken cancellationToken);

    /// <summary>One scalar.</summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="statement">The statement.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<T> ScalarAsync<T>(IRowStatement statement, CancellationToken cancellationToken);

    /// <summary>
    /// One scalar that fails alone: a reference check the engine refuses - a column privilege the role lacks, a timeout - is a value, and the checks
    /// after it still run.
    /// </summary>
    /// <typeparam name="T">Its type.</typeparam>
    /// <param name="statement">The statement.</param>
    /// <param name="gate">The visitor's gate, whose withheld schemas mask what the engine says.</param>
    /// <param name="budget">The time the row's checks are given, charged when the engine cancelled this one.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<(bool Ok, T Value, TableRowError? Error)> TryScalarAsync<T>(
        IRowStatement statement,
        DatabaseGate gate,
        ReferenceBudget budget,
        CancellationToken cancellationToken);

    /// <summary>
    /// Whether a relation holds more than <paramref name="threshold" /> rows, by a probe bounded by the threshold, on this guarded call's connection - asked only where
    /// <see cref="IDatabaseRowSource.JudgeSize" /> said <see cref="RowSizeJudgement.Probe" />. It is never a read of its own: it runs inside the call a read is already making.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c>.</param>
    /// <param name="cancellationToken">Cancels the probe.</param>
    Task<bool> IsAboveThresholdAsync(string schema, string name, long threshold, CancellationToken cancellationToken);

    /// <summary>
    /// <see cref="IsAboveThresholdAsync" /> as one of a row's reference checks: it fails alone, so that a probe the engine refuses - a timeout of its own - is a value and the
    /// checks after it still run, and a probe its limit stopped is charged to <paramref name="budget" />.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    /// <param name="threshold">The studio's <c>ExactCountThreshold</c>.</param>
    /// <param name="gate">The visitor's gate, whose withheld schemas mask what the engine says.</param>
    /// <param name="budget">The time the row's checks are given.</param>
    /// <param name="cancellationToken">Cancels the probe.</param>
    Task<(bool Ok, bool Value, TableRowError? Error)> TryIsAboveThresholdAsync(
        string schema,
        string name,
        long threshold,
        DatabaseGate gate,
        ReferenceBudget budget,
        CancellationToken cancellationToken);
}

/// <summary>D8's rule, once: whether an exact count of a relation may run, given the cheap answer already in hand.</summary>
internal static class DatabaseCountPolicy
{
    /// <summary>
    /// An estimate above the threshold declines without touching the table; a relation with no estimate is settled by the bounded probe
    /// rather than by counting it; one that could not be reached at all is not counted either.
    /// </summary>
    /// <param name="estimate">What the cheap answer said.</param>
    /// <param name="threshold">Rows above which an exact count is declined.</param>
    /// <param name="aboveThreshold">The bounded probe, run only for an estimate that does not exist.</param>
    public static async Task<bool> MayCountExactlyAsync(DocumentCount estimate, long threshold, Func<Task<bool>> aboveThreshold)
    {
        ArgumentNullException.ThrowIfNull(aboveThreshold);

        if (estimate.IsUnknown)
        {
            return !await aboveThreshold().ConfigureAwait(false);
        }

        return !estimate.IsUnavailable && estimate.Value <= threshold;
    }
}
