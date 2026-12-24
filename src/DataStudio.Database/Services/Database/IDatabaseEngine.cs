namespace DataStudio.Database.Services.Database;

/// <summary>What a failure of the engine's own was, for the sentence a page says about it.</summary>
internal enum DatabaseEngineFailure
{
    /// <summary>Not the engine's own: the kit says the studio's sentence, or of a host's failure its type.</summary>
    None,

    /// <summary>The engine refused a read; <see cref="DatabaseEngineFailureInfo.Code" /> says which, and its own words are withheld.</summary>
    Refused,

    /// <summary>The engine could not be reached.</summary>
    Unreachable,
}

/// <summary>An exception's engine-specific class, and the engine's code for it.</summary>
/// <param name="Kind">What it was.</param>
/// <param name="Code">The engine's code for a refusal (Postgres: the SQLSTATE); empty otherwise.</param>
internal sealed record DatabaseEngineFailureInfo(DatabaseEngineFailure Kind, string Code)
{
    /// <summary>Not the engine's own.</summary>
    public static DatabaseEngineFailureInfo Other { get; } = new(DatabaseEngineFailure.None, string.Empty);
}

/// <summary>
/// How a row of a relation is told from the others when it has no key of its own - the locator a keyset walk is ordered by and a cell is read by.
/// </summary>
/// <param name="Name">The locator's name, as a page prints it and a cell is read by: <c>ctid</c>.</param>
/// <param name="Stable">Whether a row keeps it for as long as it exists.</param>
/// <param name="Note">What the page says of its limits, or <see langword="null" /> for nothing.</param>
/// <param name="OpensRows">
/// Whether a row with no key may be opened on its own - its row page, its cells and its references - by this locator: an engine says so where the locator is steady enough
/// to name a row for as long as a page is open. <see langword="false" /> where it is not (Postgres's <c>ctid</c> moves with every update), and then only a cell is read by it.
/// </param>
/// <param name="NamesRows">
/// Whether the locator names a row at all. <see langword="false" /> where it is only a position in a walk (a row deleted and collected can leave it to another row): then no
/// cell is read by it, no row carries it past its cursor, and no link or log entry holds it.
/// </param>
internal sealed record RowLocator(string Name, bool Stable, string? Note, bool OpensRows = false, bool NamesRows = true);

/// <summary>How a key value reads to a visitor, and how a filter must write it.</summary>
/// <param name="Text">The value as a person reads it: no storage class, no engine's wrapper.</param>
/// <param name="Quote">Whether a filter must write <paramref name="Text" /> as a quoted literal, because unquoted it would read as another kind of value (a text that looks like a number).</param>
internal sealed record KeyPresentation(string Text, bool Quote);

/// <summary>
/// What one engine says about itself to the database kit's services: how its exceptions read, which schemas are its own, and how a row is
/// located. Registered by the module (one per process, D51); the engine's catalog is <see cref="IDatabaseCatalogSource" />, its words
/// are <see cref="DataStudio.Database.Services.Settings.DatabaseText" />'s, and the kit reads nothing of a driver, a character of a catalog
/// or an engine's message but through this.
/// </summary>
internal interface IDatabaseEngine
{
    /// <summary>
    /// What the reading guard is, in a cache key: the role a read ran as (Postgres: <c>SqlConsoleRole</c>), or empty. Two reads under different
    /// guards are different facts.
    /// </summary>
    string ReadIdentity { get; }

    /// <summary>The locator's name, as a page prints it: <c>ctid</c>.</summary>
    string LocatorName { get; }

    /// <summary>Whether <paramref name="schema" /> is the engine's own, which is never browsable.</summary>
    /// <param name="schema">The schema.</param>
    bool IsSystemSchema(string schema);

    /// <summary>
    /// Whether <paramref name="name" /> can be put into this engine's SQL as an identifier: an object whose name cannot is listed and never read.
    /// </summary>
    /// <param name="name">The name.</param>
    bool IsQuotable(string? name);

    /// <summary>Whether an exception is a catalog read going wrong, which a page renders rather than throws.</summary>
    /// <param name="exception">The exception.</param>
    bool IsCatalogFailure(Exception exception);

    /// <summary>
    /// What a page may say of a failed catalog read, after "The catalog could not be read: ": of the engine's own exception its words, masked through
    /// <paramref name="withheldSchemas" /> when there are any, or its code; of any other what <see cref="StudioHostFailure" /> says.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <param name="withheldSchemas">The schemas the visitor may not see, or <see langword="null" /> when no gate has been read.</param>
    string DescribeCatalogFailure(Exception exception, IReadOnlySet<string>? withheldSchemas);

    /// <summary>
    /// The engine's own sentence for an exception that is its own - its error with its code and message, or that it could not be reached - or
    /// <see langword="null" /> for any other exception.
    /// </summary>
    /// <param name="exception">The exception, unwrapped.</param>
    string? DescribeEngineFailure(Exception exception);

    /// <summary>A message with every schema in <paramref name="withheldSchemas" /> masked wherever the engine's own spelling would print it.</summary>
    /// <param name="message">The message.</param>
    /// <param name="withheldSchemas">The schemas the visitor may not see.</param>
    string? RedactMessage(string? message, IReadOnlySet<string> withheldSchemas);

    /// <summary>What kind of failure of the engine's own an exception is, when the scope itself could not be resolved.</summary>
    /// <param name="exception">The exception, unwrapped.</param>
    DatabaseEngineFailureInfo ClassifyScopeFailure(Exception exception);

    /// <summary>
    /// Whether <paramref name="key" /> is a key, cursor or locator value as this engine's row source writes one. A value that is not - a link from another version, a hand-edited address -
    /// is refused where it arrives, never handed to a statement.
    /// </summary>
    /// <param name="key">The value, as an address carries it.</param>
    bool IsKeyValue(string key);

    /// <summary>How a key value, as the row source carries it, reads to a visitor and is written in a filter.</summary>
    /// <param name="key">The value.</param>
    KeyPresentation PresentKey(string key);

    /// <summary>
    /// What a row's own page titles a key value with, where its cell shows the value otherwise than the key has to say it - a time the key names at UTC and the cell in its
    /// zone; <see langword="null" /> (the default) titles it by the key.
    /// </summary>
    /// <param name="key">The value as the key carries it.</param>
    /// <param name="cell">The cell of the same column.</param>
    string? KeyShownAs(string key, DataStudio.Database.Services.Query.SqlCell cell) => null;

    /// <summary>
    /// The key value for what a cell of the grid shows, so that a link built from a column that is not part of the row key names the value the row holds - or <see langword="null" /> for a cell
    /// that cannot name one (the caller has already left out a NULL and a cut cell).
    /// </summary>
    /// <param name="cell">The cell.</param>
    string? KeyFromCell(DataStudio.Database.Services.Query.SqlCell cell);

    /// <summary>
    /// A failed row read's headline - what the page says above the sentence the row source gave - from the engine's own code (<see cref="TableRowError.SqlState" />) and, where one code
    /// stands for several failures, the sentence. The kit holds no engine's table of codes; "The read failed" is what an engine says of one it has no headline for.
    /// </summary>
    /// <param name="error">The failure as the row source described it.</param>
    /// <param name="rowSecurity">Whether the relation has row-level security on, which changes what a refusal of a read means where an engine has such a thing.</param>
    string FailureTitle(TableRowError error, bool rowSecurity);

    /// <summary>
    /// The locator a relation is walked by when it has no key, or <see langword="null" /> when it has none (a view, a partitioned table).
    /// </summary>
    /// <param name="relation">The relation.</param>
    RowLocator? LocatorFor(CatalogRelation relation);
}
