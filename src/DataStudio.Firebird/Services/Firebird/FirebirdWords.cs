using System.Globalization;

using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>
/// The sentences the Firebird module itself says to a host or a visitor, as one place for them to be read, pinned and reworded (<c>FirebirdWordsTests</c>), beside
/// <see cref="FirebirdText" />. None holds a connection string, a user or a password.
/// </summary>
internal static partial class FirebirdWords
{
    // ---------------------------------------------------------------------------------------------------------------
    // Connections and reads (D58).

    /// <summary>The refusal of a value that no connection string can carry to the provider.</summary>
    public static string ConnectionStringNotCarried =>
        "The studio cannot write its own connection string: a value of the application's holds a semicolon, a double quote and a single quote together.";

    /// <summary>The refusal of a connection string one of whose values holds a password: a semicolon is missing before it.</summary>
    public static string ConnectionStringRunsTogether =>
        "A connection string of the application's lacks a semicolon: one of its values holds a password or a key of its own. The studio neither uses it nor shows that value.";

    /// <summary>The refusal of a connection string that asks for the embedded engine and names a server in <c>Database</c>.</summary>
    public static string EmbeddedNamesServer =>
        "The application's connection string asks for the engine inside the application (ServerType=Embedded), and its Database begins with a server's name. The provider "
        + "would open a file of this machine and ask no server, so the studio opens nothing: leave out the one that is not meant.";

    /// <summary>A connection string the provider cannot read. Its own words quote the value, so they are not said.</summary>
    /// <param name="type">The type of what it threw.</param>
    public static string ConnectionStringNotRead(string type) =>
        "The application's connection string holds a value that its .NET provider cannot read (" + type + "): a value of the wrong kind, or a semicolon left out before the "
        + "next keyword.";

    /// <summary>A read the time limit ended.</summary>
    /// <param name="limit">The limit.</param>
    public static string ReadTimedOut(TimeSpan limit) =>
        "The read did not finish within " + limit.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " s and was stopped. "
        + FirebirdText.OptionsName + ".QueryTimeout is what sets that.";

    /// <summary>A read the server ended for a reason of its own.</summary>
    public static string ReadStoppedByServer => "The server stopped the read.";

    /// <summary>A transaction that did not start because a trigger of the application's failed.</summary>
    public static string TransactionTriggerFailed =>
        "The read could not start: a database trigger of this application ran when the studio's transaction started, and could not run in a read-only transaction. "
        + "The studio asks for database triggers to be off, which the server grants the owner, SYSDBA and, from Firebird 4.0, a login with IGNORE_DB_TRIGGERS; "
        + "the login of this connection string is none of these.";

    /// <summary>A database that is not one of this module's.</summary>
    public static string ReadsOnlyItsOwnDatabases => "The Firebird module reads only the Firebird databases of its own sources.";

    /// <summary>A connection asked for to write.</summary>
    public static string NeverWrites => "The Firebird module never writes.";

    /// <summary>A connection asked for to read.</summary>
    public static string ReadsThroughItsReader => "The Firebird module gives no connection of its own: it reads in a read-only transaction that ends with the read.";

    /// <summary>The title of a read's failure.</summary>
    public static string FailureTitleOther => "The read failed";

    /// <summary>What a page says when the overview could not read a database.</summary>
    /// <param name="reason">What a page may say of the failure.</param>
    public static string OverviewUnreadable(string reason) => "The database could not be read: " + reason;

    // ---------------------------------------------------------------------------------------------------------------
    // The embedded engine: a database file opened without a server. None names the file.

    /// <summary>The engine's client library did not load.</summary>
    /// <param name="sixtyFourBit">Whether the application's process is 64-bit.</param>
    public static string ClientLibraryNotLoaded(bool sixtyFourBit) =>
        "The Firebird client library could not be loaded into the application. Name it with the clientLibrary argument of " + FirebirdText.OptionsName
        + ".AddDatabaseFile, or with Client Library in the connection string, as the full path of the engine's fbclient library. It must be built for a "
        + (sixtyFourBit ? "64" : "32") + "-bit process, as the application is, and the libraries it needs must be there too.";

    /// <summary>Another client library than the one this process reads through.</summary>
    public static string AnotherClientLibrary =>
        "The application has loaded another Firebird client library already, and one process can use only one. Name the same library for every database file, or open the "
        + "files of different generations in different applications.";

    /// <summary>Another process has the file open.</summary>
    public static string DatabaseFileInUse =>
        "The database file is open in another process. While one engine has a file open no other process can open it: close it there, or read a copy.";

    /// <summary>There is no file at the path.</summary>
    public static string DatabaseFileNotThere => "There is no such database file, and none was created: check the path the application gives.";

    /// <summary>The engine may not open the file for writing.</summary>
    public static string DatabaseFileNotWritable =>
        "The engine may not open the database file for reading and writing, which it always does: Firebird writes to a file's header even when it only reads. Give the "
        + "application's account write access to the file and its folder, or clear the file's read-only attribute.";

    /// <summary>A file that could not be opened or read for another reason.</summary>
    public static string DatabaseFileNotRead => "The engine could not open or read the database file.";

    /// <summary>A file that is no database.</summary>
    public static string DatabaseFileNotADatabase => "The file is not a Firebird database.";

    /// <summary>A call of the engine's to the operating system that was refused.</summary>
    public static string EngineRefusedByTheSystem =>
        "The operating system refused something the engine asked of it. The engine keeps lock files in a folder of its own (FIREBIRD_LOCK names it), which the "
        + "application's account must be able to write.";

    /// <summary>A file of another on-disk structure than the engine reads.</summary>
    /// <param name="found">The file's structure version.</param>
    /// <param name="foundMinor">Its minor version.</param>
    /// <param name="read">The version the engine reads.</param>
    /// <param name="readMinor">The latest minor version of it the engine reads.</param>
    public static string DatabaseFileOfAnotherGeneration(int found, int foundMinor, int read, int readMinor) =>
        "The database file has on-disk structure " + Number(found) + "." + Number(foundMinor) + ", and the engine that opened it reads " + Number(read) + "."
        + Number(readMinor) + " at the latest. " + EngineGenerations;

    /// <summary>The same where the server did not say which versions.</summary>
    public static string DatabaseFileOfAnUnknownGeneration => "The engine does not read the database file's on-disk structure. " + EngineGenerations;

    private const string EngineGenerations =
        "An engine reads the files of its own generation: Firebird 3.0 reads 12.x, 4.0 reads 13.0, and 5.0 reads 13.0 and 13.1. Name the client library of the "
        + "file's generation.";

    // ---------------------------------------------------------------------------------------------------------------
    // The row pages.

    /// <summary>What a page says of a view the reach check refuses.</summary>
    /// <param name="relation">The relation.</param>
    /// <param name="reason">What the check found, completing "it …".</param>
    /// <param name="cannotJudge">Whether the check could not tell, rather than found that it changes.</param>
    public static string RowsNotShown(string relation, string reason, bool cannotJudge) =>
        "The rows of " + relation + " are not shown: it " + reason + ", " + Consequence(cannotJudge);

    /// <summary>What a page says of a column it leaves out.</summary>
    /// <param name="column">The column.</param>
    /// <param name="reason">What the check found, completing "it …".</param>
    /// <param name="cannotJudge">Whether the check could not tell, rather than found that it changes.</param>
    public static string ColumnLeftOut(string column, string reason, bool cannotJudge) =>
        "The column " + column + " is left out: it " + reason + ", " + Consequence(cannotJudge);

    /// <summary>What a page says of an external table.</summary>
    /// <param name="relation">The relation.</param>
    public static string ExternalTableNotShown(string relation) =>
        "The rows of " + relation + " are not shown: it is an external table, whose rows are a file outside the database.";

    /// <summary>What a cell holding an array shows.</summary>
    public static string ArrayNotRead => "array, not read";

    /// <summary>What follows the bytes of a <c>NONE</c> value that are no text of the set it is read as.</summary>
    /// <param name="characterSet">The set's name.</param>
    public static string NotInCharacterSet(string characterSet) =>
        "not valid " + characterSet + ": " + FirebirdText.OptionsName + ".NoneCharacterSet names how to read it";

    /// <summary>What a grid says of the record key it walks by.</summary>
    public static string LocatorNote => "A record key is not an identity: after a delete and a sweep a new record can take it, so no row is linked or opened by it.";

    /// <summary>Why a table with no key pages by offset on 3.0.</summary>
    public static string NoKeyPagingBeforeFour =>
        "This table has no key, so it pages by offset: Firebird 3.0 loses and repeats rows in a walk by record key.";

    /// <summary>Why a table with no key pages by offset when sorted.</summary>
    public static string NoKeySortedPaging =>
        "This table has no key, so it pages by offset when it is sorted or read backwards: its record keys order only the unsorted pages.";

    /// <summary>What the sort's chip says of an order no index serves.</summary>
    public static string OrderNotServed => "Firebird reads and sorts every row for this order.";

    /// <summary>What the chip of <c>is:notnull</c> says: a Firebird index is not read for the values that are not NULL.</summary>
    public static string NotNullNotServed => "Firebird reads every row to find the values that are not NULL; no index serves it.";

    /// <summary>Why the key's own order pages by offset.</summary>
    /// <param name="why">Why a page cannot start after the last row shown, a sentence.</param>
    public static string KeyOrderByOffset(string why) => "In the key's order it pages by offset, up to " + Number((long) DatabaseBrowserLimits.MaxOffset) + " rows in: " + why;

    /// <summary>Why a sort by a column pages by offset.</summary>
    /// <param name="column">The column.</param>
    /// <param name="why">Why a page cannot start after the last row shown, a sentence.</param>
    public static string SortByOffset(string column, string why) =>
        "Sorted by " + column + ", it pages by offset, up to " + Number((long) DatabaseBrowserLimits.MaxOffset) + " rows in: " + why;

    /// <summary>A key with a <c>DECFLOAT</c> column.</summary>
    public static string KeyHasDecimalFloat => "the key has a DECFLOAT column, whose values are not always sorted the way they are compared, so rows could be missed.";

    /// <summary>A key with a <c>FLOAT</c> or <c>DOUBLE PRECISION</c> column.</summary>
    public static string KeyHasFloating => "the key has a floating-point column, which is not always sorted the way it is compared, so rows could be missed.";

    /// <summary>A key of several columns, one of which ignores case or accents.</summary>
    public static string KeyIgnoresCase => "the key has several columns and one of them ignores case or accents, so rows could be missed.";

    /// <summary>A sort by a column of text.</summary>
    public static string SortByText => "text is not always sorted the way it is compared, so rows could be missed.";

    /// <summary>A sort by a column of floating numbers.</summary>
    public static string SortByFloating => "a floating-point number is not always sorted the way it is compared, so rows could be missed.";

    /// <summary>A sort by a column of anything else.</summary>
    public static string SortByOther => "only a sort by an exact number, a date, a time or a boolean goes on from the last row shown.";

    /// <summary>What the filter says of <c>~</c> on a column of bytes.</summary>
    /// <param name="column">The column.</param>
    public static string BytesNotSearched(string column) => "'" + column + "' holds bytes, not text, so ~ cannot search it. Use = with the x'…' form, or is:null.";

    /// <summary>What the filter says of <c>~</c> on a binary blob.</summary>
    /// <param name="column">The column.</param>
    public static string BlobNotSearched(string column) => "'" + column + "' holds bytes, not text, so ~ cannot search it. Use is:null on it.";

    /// <summary>What the filter says of <c>~</c> on an array.</summary>
    /// <param name="column">The column.</param>
    public static string ArrayNotSearched(string column) => "'" + column + "' is an array, so ~ cannot search it. Use is:null on it.";

    /// <summary>The table or view is gone.</summary>
    public static string ReadNoSuchRelation => "The table or view is no longer in the database. Reload the page.";

    /// <summary>A column is gone.</summary>
    public static string ReadNoSuchColumn => "A column of this page is no longer in the database. Reload the page.";

    /// <summary>The login may not read.</summary>
    public static string ReadNoPrivilege => "The login the studio reads as has no SELECT privilege for this read.";

    /// <summary>A value did not convert.</summary>
    public static string ReadValueNotOfType =>
        "A value is not one the column's type can hold. Bytes are written x'0A1B'; a UUID that way, or in its groups (0a1b2c3d-...).";

    /// <summary>The server could not be reached.</summary>
    public static string ReadConnectionLost => "The database server could not be reached, or the connection to it was lost.";

    /// <summary>A server that answers and cannot open the database's file, or read it.</summary>
    public static string DatabaseNotOpened =>
        "The server could not open the database's file, or read it: the file is not where the application's connection string says, or the server's account may not open it.";

    /// <summary>A database its owner shut down.</summary>
    public static string DatabaseShutDown => "The database is shut down: it takes no connection until it is brought online.";

    /// <summary>Any other refusal of the server's, whose words follow.</summary>
    public static string ReadRefused => "Firebird refused the read.";

    /// <summary>A failure that is not the server's.</summary>
    public static string ReadFailed => "The read failed.";

    private static string Consequence(bool cannotJudge) =>
        cannotJudge
            ? "so the studio cannot tell what reading it does."
            : "which changes the database even in a read-only transaction.";

    // ---------------------------------------------------------------------------------------------------------------
    // The console's login.

    /// <summary>A console data source whose factory gave none.</summary>
    public static string ConsoleDataSourceNotBuilt => FirebirdText.OptionsName + ".ConsoleDataSource could not be built: its factory gave none.";

    /// <summary>
    /// A console data source whose factory, or the data source it gave, failed: the kind of the failure is said, and never what it said, which could hold the connection
    /// string.
    /// </summary>
    /// <param name="exceptionType">The type of what was thrown.</param>
    public static string ConsoleDataSourceFailed(string exceptionType) =>
        FirebirdText.OptionsName + ".ConsoleDataSource could not be built: it failed with " + exceptionType
        + ". What it said is not shown or logged, for it could hold the connection string.";

    /// <summary>A console data source that is not Firebird's.</summary>
    public static string ConsoleDataSourceNotFirebird => FirebirdText.OptionsName + ".ConsoleDataSource does not create Firebird connections.";

    /// <summary>A console data source that names another server than the source's.</summary>
    public static string ConsoleDataSourceAnotherServer =>
        "The SQL console is off for this database: " + FirebirdText.OptionsName + ".ConsoleDataSource names another server (host and port) than the database's own, "
        + "and the studio does not send a password to a server it was not meant for.";

    // ---------------------------------------------------------------------------------------------------------------
    // The reach check's reasons: each follows the name of what was refused, and completes "it …", "This view …" and "This column …", so each starts with a verb.

    /// <summary>Uses a sequence.</summary>
    public static string ReadsSequence(string name) => "reads the sequence " + name;

    /// <summary>Uses a monitoring table; the name is the table's or a column's, as the source writes it.</summary>
    public static string ReadsMonitoringTable(string name) => "reads the monitoring tables (" + name + ")";

    /// <summary>A name a statement writes that starts as the monitoring tables and their columns do: which of the two it is, the statement does not say.</summary>
    public static string OfMonitoring => "belongs to the monitoring tables";

    /// <summary>Uses a system package that changes state.</summary>
    public static string UsesSystemPackage(string name) => "uses the system package " + name;

    /// <summary>Uses a package.</summary>
    public static string ThroughPackage(string name) => "uses the package " + name;

    /// <summary>Uses a table or view.</summary>
    public static string ThroughRelation(string name) => "uses " + name;

    /// <summary>Calls a procedure.</summary>
    public static string ThroughProcedure(string name) => "calls the procedure " + name;

    /// <summary>Calls a function.</summary>
    public static string ThroughFunction(string name) => "calls the function " + name;

    /// <summary>Makes a value of a domain's, which runs the domain's check.</summary>
    public static string ThroughDomainCheck(string name) => "runs the check of the domain " + name;

    /// <summary>A table whose rows are a file outside the database.</summary>
    public static string IsExternalTable => "is an external table, a file outside the database that reading it opens";

    /// <summary>An external, UDR or UDF routine.</summary>
    public static string IsExternal => "runs code outside the database";

    /// <summary>A routine or view with no source.</summary>
    public static string SourceHidden => "has no source in the catalog";

    /// <summary>A source the tokenizer does not read.</summary>
    public static string SourceUnreadable => "has a source the studio cannot read";

    /// <summary>A source that calls <c>GEN_ID</c>.</summary>
    public static string SourceCallsGenId => "calls GEN_ID in its source";

    /// <summary>A source that reads <c>NEXT VALUE FOR</c>.</summary>
    public static string SourceReadsNextValue => "reads NEXT VALUE FOR a sequence in its source";

    /// <summary>A source with <c>POST_EVENT</c>.</summary>
    public static string SourcePostsEvent => "posts an event, which the application's listeners are told of";

    /// <summary>A source with <c>ALTER SESSION RESET</c>.</summary>
    public static string SourceResetsSession => "resets the session (ALTER SESSION RESET), which can end the whole server, or an application that holds the engine";

    /// <summary>A source with <c>INSERT</c>, <c>UPDATE</c>, <c>DELETE</c> or <c>MERGE</c>.</summary>
    public static string SourceWrites =>
        "writes to a table, which a read-only transaction allows for a temporary one, and what that write sets off is not followed";

    /// <summary>A source with <c>EXECUTE STATEMENT</c>.</summary>
    public static string RunsDynamicSql => "runs SQL it builds (EXECUTE STATEMENT)";

    /// <summary>A source with <c>ON EXTERNAL</c>.</summary>
    public static string RunsOnAnotherDatabase => "runs SQL on another database (ON EXTERNAL)";

    // ---------------------------------------------------------------------------------------------------------------
    // The statement check's refusals. Positions are one-based.

    /// <summary>Something the tokenizer does not read.</summary>
    public static string StatementUnreadable(int position) =>
        "The studio cannot read this statement at character " + Number(position) + ": an unclosed quote or comment, or a character it does not know. Nothing ran.";

    /// <summary>No statement.</summary>
    public static string StatementEmpty => "There is no statement to run.";

    /// <summary>More than one statement.</summary>
    public static string OneStatement(int position) =>
        "The SQL console runs one statement at a time, and there is more after the first one, from character " + Number(position) + ". Nothing ran.";

    /// <summary>A statement that is not a read.</summary>
    public static string OnlyReads(string first) =>
        "The SQL console runs statements that start with SELECT or WITH, and this one starts with " + first + ". Nothing ran.";

    /// <summary>A construct that is refused wherever it appears.</summary>
    public static string NotAllowed(string found, FirebirdRefusal refusal, int position) =>
        found + " at character " + Number(position) + " is not allowed: " + refusal switch
        {
            FirebirdRefusal.NextValue or FirebirdRefusal.GenId => "it advances a sequence, which a read-only transaction does not undo.",
            FirebirdRefusal.Profiler => "the profiler creates and fills tables in a transaction of its own.",
            FirebirdRefusal.SetContext => "it sets a value of the session.",
            FirebirdRefusal.WithLock => "it locks rows.",
            FirebirdRefusal.Parameter => "it stands for a value, and the console has none to give.",
            _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "Not a construct refused wherever it appears."),
        } + " Nothing ran.";

    /// <summary>A name whose use can change state.</summary>
    public static string NameReaches(string what, string reason, int position) =>
        what + " at character " + Number(position) + " " + reason + ", which can change the database even in a read-only transaction. Nothing ran.";

    /// <summary>A name the catalog cannot judge.</summary>
    /// <param name="what">The name.</param>
    /// <param name="reason">Why the catalog cannot judge it.</param>
    /// <param name="position">Where the name stands.</param>
    /// <param name="inProcess">Whether the engine runs in the application's process, where no login is enough.</param>
    public static string NameCannotBeJudged(string what, string reason, int position, bool inProcess) =>
        what + " at character " + Number(position) + " " + reason + ", so the studio cannot tell what it does. " + (inProcess
            ? "The engine runs inside the application, which a failure of the engine would end, so it does not run here."
            : "It runs only where " + FirebirdText.OptionsName + ".ConsoleDataSource gives the console a login of its own.") + " Nothing ran.";

    // ---------------------------------------------------------------------------------------------------------------
    // The SQL console's run.

    /// <summary>The refusal of a statement when what it could reach cannot be judged.</summary>
    /// <param name="reason">What a page may say of the failure.</param>
    public static string ConsoleCatalogUnreadable(string reason) =>
        "The catalog could not be read, so the studio cannot tell what this statement would do, and it was not run. " + reason;

    /// <summary>The SQL error code beside a server's message.</summary>
    public static string ConsoleSqlErrorCode(int code) => "SQL error code " + Number(code);

    /// <summary>A result the provider could not decode.</summary>
    /// <param name="exception">The type of what the provider threw.</param>
    /// <param name="major">The server's major version: before 4 it cannot be asked for a value in another form.</param>
    public static string ConsoleAnswerUnreadable(string exception, int major) =>
        "The server's answer could not be read (" + exception + ")." + (major >= 4
            ? string.Empty
            : " On Firebird 3.0 the provider cannot read a VARCHAR(16) CHARACTER SET OCTETS value of other than 16 bytes: select it as cast(column as varchar(17) character "
            + "set octets).");

    /// <summary>The cell of an array column.</summary>
    public static string ConsoleArrayNotRead => "(array, not read)";

    /// <summary>The line under a plan that is not all of it.</summary>
    public static string ConsolePlanCut =>
        "The plan is cut here: the provider gives about 8,000 characters of it, and the monitoring tables did not give the rest to this login.";

    /// <summary>What the statement read, in pages.</summary>
    public static string ConsoleReads(long fetches, long reads) =>
        "This statement read: " + fetches.ToString("N0", CultureInfo.InvariantCulture) + " page fetches, of which "
        + reads.ToString("N0", CultureInfo.InvariantCulture) + " from disk.";

    /// <summary>What the table of records read is called.</summary>
    public static string ConsoleReadsTableLabel => "Records read per table";

    /// <summary>The heading over the tables' names.</summary>
    public static string ConsoleReadsTableHeader => "Table";

    /// <summary>The heading over the records read one after another.</summary>
    public static string ConsoleReadsSequentialHeader => "Sequential reads";

    /// <summary>The heading over the records read through an index.</summary>
    public static string ConsoleReadsIndexedHeader => "Indexed reads";

    // ---------------------------------------------------------------------------------------------------------------
    // What the catalog's pages say.

    /// <summary>The note of an external table: its label, and the sentence behind it.</summary>
    public static string ExternalTableLabel => "external";

    /// <summary>What an external table is.</summary>
    public static string ExternalTableTitle => "An external table: its rows are in a file on the database server, and reading them opens that file.";

    /// <summary>Why an external table's rows are not browsed.</summary>
    public static string ExternalRowsRefused => "The rows of an external table are not browsed: reading them opens a file on the database server.";

    /// <summary>What the Rows tab says of a global temporary table.</summary>
    /// <param name="each">What has rows of its own: a connection, or a transaction.</param>
    public static string TemporaryRowsNotSeen(string each) => "Each " + each + " has rows of its own in this global temporary table, so none can be seen here.";

    /// <summary>The label of a global temporary table.</summary>
    public static string TemporaryTableLabel => "temporary";

    /// <summary>What a global temporary table that keeps its rows past a commit is.</summary>
    public static string TemporaryPreserveTitle =>
        "A global temporary table: each connection has rows of its own, which it keeps until it ends (ON COMMIT PRESERVE ROWS). What the studio's own connection reads is empty.";

    /// <summary>What a global temporary table that empties at commit is.</summary>
    public static string TemporaryDeleteTitle =>
        "A global temporary table: each transaction has rows of its own, which are gone when it ends (ON COMMIT DELETE ROWS). What the studio's own transaction reads is empty.";

    /// <summary>What a view's page says when reading the view can change the database; <paramref name="reason" /> is the reach check's.</summary>
    public static string ViewReaches(string reason) => "This view " + reason + ", which can change the database even in a read-only transaction.";

    /// <summary>What a view's page says when the studio cannot tell what reading the view does.</summary>
    public static string ViewCannotBeJudged(string reason) => "This view " + reason + ", so the studio cannot tell what reading it does.";

    /// <summary>The badge of a column whose reading can change the database.</summary>
    public static string ColumnReachesLabel => "changes state";

    /// <summary>The badge of a column the studio cannot judge.</summary>
    public static string ColumnUnjudgedLabel => "not judged";

    /// <summary>The sentence behind <see cref="ColumnReachesLabel" />.</summary>
    public static string ColumnReaches(string reason) => "This column " + reason + ", which can change the database even in a read-only transaction.";

    /// <summary>The sentence behind <see cref="ColumnUnjudgedLabel" />.</summary>
    public static string ColumnCannotBeJudged(string reason) => "This column " + reason + ", so the studio cannot tell what reading it does.";

    /// <summary>The badge of an index's selectivity.</summary>
    public static string SelectivityLabel(double selectivity) => "selectivity " + Real(selectivity);

    /// <summary>The sentence behind <see cref="SelectivityLabel" />: what the number is, and each segment's where there are several.</summary>
    public static string SelectivityTitle(IReadOnlyList<KeyValuePair<string, double>> segments) =>
        "1 divided by the number of distinct values when it was last calculated."
        + (segments.Count > 1 ? " Up to each segment: " + string.Join(", ", segments.Select(static x => x.Key + " " + Real(x.Value))) + "." : string.Empty);

    /// <summary>The badge of a trigger's position.</summary>
    public static string TriggerPositionLabel(int position) => "position " + Number(position);

    /// <summary>The sentence behind <see cref="TriggerPositionLabel" />.</summary>
    public static string TriggerPositionTitle => "Triggers of the same moment fire in the order of their positions, lowest first.";

    /// <summary>The badge of an inactive trigger.</summary>
    public static string InactiveLabel => "inactive";

    /// <summary>The sentence behind <see cref="InactiveLabel" />.</summary>
    public static string InactiveTriggerTitle => "Inactive: it does not fire until it is made active.";

    /// <summary>What a function declared <c>DETERMINISTIC</c> is called in the list of routines.</summary>
    public static string Deterministic => "deterministic";

    /// <summary>What any other function is called there.</summary>
    public static string NotDeterministic => "not deterministic";

    /// <summary>What a routine declared <c>SQL SECURITY DEFINER</c> says.</summary>
    public static string RunsAsDefiner => "SQL SECURITY DEFINER: it runs with its owner's privileges.";

    /// <summary>What stands for a source the database no longer keeps.</summary>
    public static string SourceRemoved => "The source was removed from the database, so it cannot be shown.";

    /// <summary>What a composed script says above a comment it does not carry whole.</summary>
    public static string CommentCut(int characters) =>
        "The comment below is longer than what the studio reads: it was cut at " + characters.ToString(CultureInfo.InvariantCulture) + " characters.";

    /// <summary>Which part of an object holds a dependency: a trigger.</summary>
    public static string ThroughTrigger(string name) => "trigger " + name;

    /// <summary>An index.</summary>
    public static string ThroughIndex(string name) => "index " + name;

    /// <summary>A check constraint.</summary>
    public static string ThroughCheck(string name) => "check constraint " + name;

    /// <summary>A column, which holds the use of its domain.</summary>
    public static string ThroughColumn(string name) => "column " + name;

    /// <summary>A computed column.</summary>
    public static string ThroughComputedColumn(string name) => "computed column " + name;

    /// <summary>A foreign key.</summary>
    public static string ThroughForeignKey(string name) => "foreign key " + name;

    /// <summary>Which part of an object depends: its primary key.</summary>
    /// <param name="name">The constraint.</param>
    public static string ThroughPrimaryKey(string name) => "primary key " + name;

    /// <summary>Which part of an object depends: a unique constraint.</summary>
    /// <param name="name">The constraint.</param>
    public static string ThroughUnique(string name) => "unique constraint " + name;

    // ---------------------------------------------------------------------------------------------------------------
    // The monitoring page: its reads, as the Activity screen records them.

    /// <summary>What the Activity screen calls a read of the monitoring tables.</summary>
    public static string ActivityAction => "Read database activity";

    /// <summary>What the Activity screen says was to be read.</summary>
    public static string ActivityTarget => "connections, transactions and running statements";

    /// <summary>What the Activity screen says was to be read when a plan was asked for: the statement and its connection by number, never its text.</summary>
    /// <param name="statement">The statement.</param>
    /// <param name="connection">The connection that runs it, or <see langword="null" /> when nothing was read.</param>
    public static string ActivityPlanTarget(long statement, long? connection) =>
        "the plan of statement " + Id(statement) + (connection is { } id ? " of connection " + Id(id) : string.Empty);

    /// <summary>What a recorded read says.</summary>
    public static string ActivityRead(int connections, int transactions, int statements) =>
        "Activity read: " + Counted(connections, "connection") + ", " + Counted(transactions, "transaction") + ", " + Counted(statements, "running statement") + ".";

    /// <summary>What a recorded read of a plan says.</summary>
    public static string ActivityPlanRead => "A running statement's plan read.";

    /// <summary>What the entry says of a plan that was asked for and not there.</summary>
    public static string ActivityPlanMissing => "The statement was no longer running, so no plan was read.";

    /// <summary>A read of the monitoring tables that failed.</summary>
    /// <param name="reason">What a page may say of the failure.</param>
    public static string ActivityUnreadable(string reason) => "The database's activity could not be read: " + reason;

    /// <summary>What stands for the plan of a statement that has ended.</summary>
    public static string ActivityStatementGone => "The statement is no longer running, or this login may not see it.";

    /// <summary>What stands for a plan the server does not keep.</summary>
    public static string ActivityNoPlan => "The server keeps no plan of this statement.";

    // ---------------------------------------------------------------------------------------------------------------
    // The monitoring page.

    /// <summary>The page's title, and its link in the sidebar.</summary>
    public static string ActivityTitle => "Monitoring";

    /// <summary>What the page is.</summary>
    public static string ActivityAbout =>
        "Who is connected to this database, what holds back the cleanup of old record versions, what is running and what each table is read, from the server's "
        + "monitoring tables: all of it read in one transaction when the page opens, on Refresh and while it stays open, then no more often than every five seconds; "
        + "a reading less than four seconds old is shown again instead of being read anew. The studio never ends a connection and never stops a statement.";

    /// <summary>What the page says of a login that is shown only its own user's connections.</summary>
    public static string ActivityOwnOnly =>
        "This login sees only the connections of its own user: the server shows the others to SYSDBA, the database's owner and, from Firebird 4.0, a login with "
        + "MONITOR_ANY_ATTACHMENT.";

    /// <summary>The heading over the transaction numbers.</summary>
    public static string GapHeading => "What holds cleanup back";

    /// <summary>The label of the oldest interesting transaction.</summary>
    public static string GapOldestTransaction => "Oldest interesting";

    /// <summary>The label of the oldest active transaction.</summary>
    public static string GapOldestActive => "Oldest active";

    /// <summary>The label of the oldest snapshot.</summary>
    public static string GapOldestSnapshot => "Oldest snapshot";

    /// <summary>The label of the next transaction.</summary>
    public static string GapNextTransaction => "Next";

    /// <summary>What the gap is, in one sentence.</summary>
    public static string GapWaiting(long transactions) =>
        transactions == 0
            ? "Cleanup of old record versions waits behind no transaction."
            : "Cleanup of old record versions waits behind " + Counted(transactions, "transaction") + ".";

    /// <summary>Who holds the gap open.</summary>
    /// <param name="transaction">The transaction.</param>
    /// <param name="user">The user, or <see langword="null" />.</param>
    /// <param name="program">The program, or <see langword="null" />.</param>
    /// <param name="age">How long it has been open.</param>
    /// <param name="since">When it began, as the page writes a time.</param>
    public static string GapHeldBy(long transaction, string? user, string? program, string age, string since) =>
        "The oldest transaction that holds it back is " + Id(transaction) + " of " + (user ?? "a user the server does not name") + " ("
        + (program ?? "a program that did not name itself") + "), open for " + age + ", since " + since + ".";

    /// <summary>No listed transaction holds cleanup back, to a login that sees every one.</summary>
    public static string GapNoHolder => "No open transaction holds it back now.";

    /// <summary>No listed transaction holds cleanup back, to a login that sees only its own user's.</summary>
    public static string GapHolderHidden =>
        "This login sees only its own user's transactions, so the page cannot say which one holds it back.";

    /// <summary>No listed transaction holds cleanup back, and the list was cut.</summary>
    public static string GapHolderCut => "None of the transactions listed holds it back, but the list is cut: one that is left out may.";

    /// <summary>Cleanup waits behind a read of the studio's own: another page's, for the snapshot leaves out the connection that read it.</summary>
    public static string GapHolderStudio => "The oldest transaction that holds it back is a read of the studio's own, which ends by itself.";

    /// <summary>What to do about the transaction that holds cleanup back, before the button that copies the statement.</summary>
    /// <param name="connection">Its connection.</param>
    public static string GapRemedy(long connection) =>
        "To let it go on, commit or roll back in that program. As a last resort, copy the statement that ends connection " + Id(connection)
        + " and run it in another client: the studio ends no connection, and its console refuses the statement.";

    /// <summary>The heading over the open transactions.</summary>
    public static string TransactionsHeading => "Transactions";

    /// <summary>There is no transaction to list.</summary>
    public static string TransactionsNone => "No transaction is open on another connection.";

    /// <summary>A transaction's isolation, in words.</summary>
    /// <param name="mode"><c>MON$ISOLATION_MODE</c>.</param>
    public static string Isolation(int mode) => mode switch
    {
        0 => "consistency",
        1 => "snapshot",
        2 => "read committed, record versions",
        3 => "read committed, no record version",
        4 => "read committed, read consistency",
        _ => "mode " + Number(mode),
    };

    /// <summary>A transaction that was started read-only.</summary>
    public static string AccessReadOnly => "read-only";

    /// <summary>A transaction that may write.</summary>
    public static string AccessReadWrite => "read and write";

    /// <summary>The transaction cleanup waits behind.</summary>
    public static string CleanupHeld => "holds it back now";

    /// <summary>A transaction that can hold cleanup back.</summary>
    public static string CleanupCanHold => "can hold it back";

    /// <summary>A transaction that does not.</summary>
    public static string CleanupCannotHold => "does not hold it back";

    /// <summary>The heading over the connections.</summary>
    public static string ConnectionsHeading => "Connections";

    /// <summary>There is no connection to list.</summary>
    public static string ConnectionsNone => "No connection to list.";

    /// <summary>The mark of one of the studio's own connections.</summary>
    public static string StudioConnection => "Data Studio";

    /// <summary>What the counts leave out.</summary>
    public static string StudioLeftOut => "The studio's own connections are marked and left out of the counts.";

    /// <summary>The count of connections.</summary>
    public static string FactConnections(int count) => count == 1 ? "connection besides the studio's" : "connections besides the studio's";

    /// <summary>The count of connections that run something.</summary>
    public static string FactActive => "running something";

    /// <summary>The count of connections over an unencrypted wire.</summary>
    public static string FactUnencrypted => "not encrypted";

    /// <summary>A connection that runs something.</summary>
    public static string StateActive => "active";

    /// <summary>A connection that runs nothing.</summary>
    public static string StateIdle => "idle";

    /// <summary>A connection without a network protocol.</summary>
    public static string ProtocolNone => "none (local)";

    /// <summary>An encrypted wire.</summary>
    public static string Encrypted(string? plugin) => plugin is null ? "encrypted" : "encrypted (" + plugin + ")";

    /// <summary>A wire that is not encrypted.</summary>
    public static string Unencrypted => "not encrypted";

    /// <summary>Encryption on a server that does not say.</summary>
    public static string EncryptionNotReported => "not reported";

    /// <summary>Why the studio offers no button that ends a connection, and who may run the statement it copies.</summary>
    public static string EndNote =>
        "The studio never ends a connection. To end one, run the statement copied from its row in another client: SYSDBA and the database's owner may end any "
        + "connection.";

    /// <summary>The name of the button that copies the statement ending a connection.</summary>
    public static string CopyEnd(long connection) => "Copy the statement that ends connection " + Id(connection);

    /// <summary>What the counts of waits and conflicts are, and what they are not.</summary>
    public static string LockNote =>
        "Firebird lists no lock waits, so nothing here says who blocks whom: the counts are of the times a connection waited for a record another transaction held, "
        + "and ran into one another transaction had changed.";

    /// <summary>The heading over the running statements.</summary>
    public static string StatementsHeading => "Running statements";

    /// <summary>There is no statement to list.</summary>
    public static string StatementsNone => "No statement of another connection is running.";

    /// <summary>A statement that is executing.</summary>
    public static string StatementRunning => "running";

    /// <summary>A statement that waits for its client.</summary>
    public static string StatementStalled => "waiting for its client to fetch";

    /// <summary>Opens a statement's plan.</summary>
    public static string ShowPlan => "Show the plan";

    /// <summary>Closes it.</summary>
    public static string HidePlan => "Hide the plan";

    /// <summary>The button on an open plan that closes it.</summary>
    public static string ClosePlan => "Close the plan";

    /// <summary>What stands where the plan will be, while it is read.</summary>
    public static string ActivityPlanReading => "Reading the plan.";

    /// <summary>Over the plan of a statement that has ended since it was read.</summary>
    public static string ActivityStatementEnded => "This statement is no longer running.";

    /// <summary>The heading over a statement's plan.</summary>
    public static string PlanOf(long statement) => "Plan of statement " + Id(statement);

    /// <summary>The heading over the reads per table.</summary>
    public static string ReadsHeading => "Reads per table";

    /// <summary>What the numbers count from, and what they are sorted by.</summary>
    public static string ReadsNote =>
        "Records read since the server opened the database, the tables read one record after another most first; a bar is a table's share of the longest.";

    /// <summary>No table has been read.</summary>
    public static string ReadsNone => "No table of the application has been read since the server opened the database.";

    /// <summary>A server that keeps no reads of the whole database.</summary>
    public static string ReadsNotKept =>
        "This server's architecture (Classic or SuperClassic) keeps no reads of the whole database: each connection counts its own.";

    /// <summary>The heading over what grew since the read before.</summary>
    public static string ReadsSinceLast => "Since the last read";

    /// <summary>What grew since the read before, of one table.</summary>
    public static string ReadsGrowth(long sequential, long indexed) => "+" + Number(sequential) + " / +" + Number(indexed);

    /// <summary>The database's count of waits for a record.</summary>
    public static string FactWaits(long waits) => (waits == 1 ? "wait" : "waits") + " for a record since the server opened the database";

    /// <summary>The database's count of conflicts.</summary>
    public static string FactConflicts(long conflicts) => conflicts == 1 ? "conflict" : "conflicts";

    /// <summary>A list that is cut.</summary>
    public static string ListCut(int listed) => "Only the first " + Number(listed) + " are listed.";

    // ---------------------------------------------------------------------------------------------------------------
    // The Health page.

    /// <summary>What the Health page says to a visitor the source policy does not give the database as a whole.</summary>
    public static string HealthDatabaseGateReason => "needs the source policy to allow this data source and database";

    /// <summary>Why the health interval has a lower bound, after the option's name and its bounds.</summary>
    public static string HealthIntervalWhy => "a check reads the monitoring and system tables, and a page polls them no faster than this";

    /// <summary>What F01 says where it finds nothing: the number the Overview and Monitoring show too, and what would be a finding.</summary>
    /// <param name="waiting">The transactions cleanup waits behind.</param>
    /// <param name="threshold">The most of them that are no finding.</param>
    /// <param name="minutes">How long the snapshot stays before it is one.</param>
    public static string HealthCleanupWaits(long waiting, long threshold, int minutes) =>
        GapWaiting(waiting) + " More than " + Number(threshold) + " are a finding, once the oldest snapshot has stayed or its transaction has been open for "
        + Number(minutes) + " minutes.";

    /// <summary>Why a check that needs other users' connections was not run.</summary>
    public static string HealthSeesOwnConnectionsOnly =>
        "The source's login sees only the connections of its own user, so what the others' transactions and reads are is not known. The server shows them to "
        + "SYSDBA, the database's owner and, from Firebird 4.0, a login with MONITOR_ANY_ATTACHMENT (on 3.0, one under the role RDB$ADMIN).";

    /// <summary>Why a check could not read what it asks of.</summary>
    public static string HealthNoPrivilege =>
        "The source's login may not read a table this check asks of. Every login is granted the SELECT of the system and monitoring tables unless it was revoked.";

    /// <summary>Why the reads of a table are not judged on a server that keeps them for each connection alone.</summary>
    public static string HealthReadsKeptPerConnection =>
        "This server counts the records read for each connection and not for the database (Classic and SuperClassic do), so two checks have nothing to compare.";

    /// <summary>Why the encryption of the connection is not judged.</summary>
    public static string HealthEncryptionNotSaid => "Firebird 3.0 does not say whether a connection is encrypted.";

    /// <summary>What a check says of a connection that goes through no network.</summary>
    public static string HealthNoWire => "The connection goes through no network: there is nothing to encrypt.";

    /// <summary>What a remedy says of a statement that changes a table or its indexes.</summary>
    public static string HealthNeedsTheTable =>
        "Firebird refuses it with \"object is in use\" while another transaction has written the table, so run it when nobody writes it.";

    // ---------------------------------------------------------------------------------------------------------------
    // Sources.

    /// <summary>The refusal of a <c>NoneCharacterSet</c> the studio has no decoder for.</summary>
    public static string NoneCharacterSetNotAName =>
        FirebirdText.OptionsName + ".NoneCharacterSet must name a character set the studio reads, such as UTF8, WIN1252 or ISO8859_1.";

    /// <summary>A data source whose connections are not Firebird's.</summary>
    public static string NotAFirebirdDataSource => "The data source does not create Firebird connections.";

    /// <summary>The refusal of a source name that is not a key.</summary>
    public static string SourceNameNotAKey =>
        FirebirdText.OptionsName + ".AddDataSource and AddDatabaseSource names must each be a letter or digit followed by at most 63 letters, digits, '.', '_' or '-': the name travels in the URL and keys every cache";

    /// <summary>The refusal of a source named <c>default</c>.</summary>
    public static string SourceNamedDefault =>
        FirebirdText.OptionsName + ".AddDataSource and AddDatabaseSource cannot name a source 'default': it is the application's unkeyed DbDataSource's, listed unless IncludeDefaultDataSource is false";

    /// <summary>The refusal of two sources of one name.</summary>
    public static string SourceNamesNotUnique => FirebirdText.OptionsName + ".AddDataSource and AddDatabaseSource names must be unique, ignoring case, across both";

    /// <summary>A data source the registry holds but could not build, as an unattended caller is told.</summary>
    public static string DataSourceCouldNotBeBuilt(string key) => "Data source '" + key + "' could not be built; the server log says why.";

    /// <summary>A host's source whose database list could not be read, as an unattended caller is told.</summary>
    public static string DatabasesCouldNotBeListed(string key) => "The databases of data source '" + key + "' could not be listed; the server log says why.";

    /// <summary>
    /// The refusal when the engine alone is added beside this module, in either order: both register the source seam, and one container has one owner of it.
    /// </summary>
    /// <param name="module">The module's registration, as the host called it: <c>AddFirebird()</c>.</param>
    /// <param name="engine">The engine's registration, as the host called it.</param>
    /// <param name="engineLast">Whether the engine's was the later call.</param>
    public static string EngineBesideModule(string module, string engine, bool engineLast) =>
        (engineLast ? engine : module) + " was called in an application that already called " + (engineLast ? module : engine) + ". "
        + module + " registers the database source seam with a source provider of its own, so " + engine + " would register it a second time, with sources of its own. "
        + "A host adds one database module, and the engine alone counts as one: remove " + engine + ", or remove " + module + ".";

    /// <summary>A scope that names a tenant of a source that has none.</summary>
    public static string NoTenants(string tenant, string sourceKey) => StudioSourceWords.NoTenants(tenant, sourceKey, FirebirdSourceProvider.Module);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Id(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Counted(long count, string noun) => Number(count) + " " + noun + (count == 1 ? string.Empty : "s");

    private static string Real(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
