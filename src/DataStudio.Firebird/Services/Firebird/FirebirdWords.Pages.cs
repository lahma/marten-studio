using System.Globalization;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>The sentences of the overview, the connection page and the storage page.</summary>
internal static partial class FirebirdWords
{
    // ---------------------------------------------------------------------------------------------------------------
    // The overview.

    /// <summary>What a page says to a visitor the source policy refused.</summary>
    /// <param name="what">What of the database the page shows.</param>
    public static string PageNotAuthorized(string what) =>
        "Your account may not see " + what + ". The source policy (" + FirebirdText.OptionsName + "." + FirebirdText.ScopePolicyOptionName + ") refused it.";

    /// <summary>What the overview shows.</summary>
    public static string OverviewSubject => "this database's overview";

    /// <summary>What the connection page shows.</summary>
    public static string ConnectionSubject => "how this database is connected to";

    /// <summary>What the storage page shows.</summary>
    public static string StorageSubject => "this database's storage";

    /// <summary>A value the database records nothing for.</summary>
    public static string NotRecorded => "not recorded";

    /// <summary>A value the login may not read.</summary>
    public static string NotReadable => "The login may not read this.";

    /// <summary>The link from the overview's transaction numbers to the monitoring page.</summary>
    public static string OverviewTransactionsLink => "See what holds cleanup back on " + ActivityTitle;

    // ---------------------------------------------------------------------------------------------------------------
    // The connection page: the application's connection string.

    /// <summary>A keyword the string does not set.</summary>
    public static string KeywordNotSet => "not set";

    /// <summary>A password or a key the string sets.</summary>
    public static string KeywordSet => "set";

    /// <summary>A value that is not shown.</summary>
    public static string KeywordWithheld => "withheld";

    /// <summary>The one row of the keywords the provider does not know, whose names are not shown either.</summary>
    public static string KeywordUnnamed => "(a keyword the provider does not know)";

    /// <summary>What the connection page says when it could not read a database.</summary>
    /// <param name="reason">What a page may say of the failure.</param>
    public static string ConnectionUnreadable(string reason) => "The server could not be asked: " + reason;

    // ---------------------------------------------------------------------------------------------------------------
    // The connection page: the server's view.

    /// <summary>A connection with no role.</summary>
    public static string NoRole => "none";

    /// <summary>A wire that is encrypted, or compressed, or not.</summary>
    /// <param name="on">Whether it is, or <see langword="null" /> where the server does not report it.</param>
    public static string Wire(bool? on) => on switch { true => "yes", false => "no", null => "not reported before Firebird 4.0" };

    /// <summary>The database triggers where the server was asked not to run them, and did not.</summary>
    public static string TriggersOff => "The studio's connections switch this database's triggers off: none of them runs for a read of the studio's.";

    /// <summary>The database triggers where the login may not switch them off.</summary>
    /// <param name="triggers">How many would run for a read of the studio's.</param>
    public static string TriggersRun(int triggers)
    {
        const string Start =
            "This login may not switch database triggers off (the owner, SYSDBA and, from Firebird 4.0, a login with IGNORE_DB_TRIGGERS may), so they run for the "
            + "studio's connections too. ";

        return triggers switch
        {
            0 => Start + "This database has none that would run.",
            1 => Start + "Each read of the studio's runs 1 of them (on connect, on transaction start, on rollback or on disconnect), and what an ON CONNECT or an ON "
                + "DISCONNECT trigger changes is committed, though the studio's own transaction is read-only.",
            _ => Start + "Each read of the studio's runs " + Number(triggers) + " of them (on connect, on transaction start, on rollback and on disconnect), and what "
                + "an ON CONNECT or an ON DISCONNECT trigger changes is committed, though the studio's own transaction is read-only.",
        };
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The connection page: how the studio connects.

    /// <summary>The studio's own connections.</summary>
    public static string StudioConnects =>
        "The studio reads on connections of its own, never one of the application's pool: unpooled, in UTF8 whatever the application's string says (a column of "
        + "character set NONE is still read as the application's set), each under an application name that starts with \"" + Internal.Sql.FirebirdReadConnectionString.ApplicationName
        + " \" and ends with 16 random hexadecimal digits of its own.";

    /// <summary>The studio's transaction and its limit.</summary>
    /// <param name="limit">The longest a read may run.</param>
    public static string StudioReads(TimeSpan limit) =>
        "Each read is one transaction that is read-only and read committed, waits for no lock, ends in a rollback and is stopped after "
        + limit.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " s (" + FirebirdText.OptionsName + ".QueryTimeout).";

    /// <summary>Who the console runs as, where the host gave it no login of its own.</summary>
    public static string ConsoleRunsAsApplication =>
        "The SQL console runs a statement as the application's own login: " + FirebirdText.OptionsName + ".ConsoleDataSource gives it one of its own.";

    /// <summary>Who the console runs as, where the host gave it a login.</summary>
    /// <param name="user">The login's user name, or <see langword="null" /> where the data source names none.</param>
    public static string ConsoleRunsAs(string? user) =>
        "The SQL console runs a statement as " + (user is null ? "the login" : "the user " + user + " of the login") + " that " + FirebirdText.OptionsName
        + ".ConsoleDataSource gives.";

    // ---------------------------------------------------------------------------------------------------------------
    // The storage page.

    /// <summary>What the storage page says when it could not read a database.</summary>
    /// <param name="reason">What a page may say of the failure.</param>
    public static string StorageUnreadable(string reason) => "The database's storage could not be read: " + reason;

    /// <summary>The database's size.</summary>
    public static string SizeHelp => "The page size times the pages the database has; the file on disk can be larger by what the server reserved ahead.";

    /// <summary>The page size.</summary>
    public static string PageSizeHelp => "The size of one page, set when the database was created; a backup and restore changes it.";

    /// <summary>The page cache.</summary>
    public static string CacheHelp => "The pages the server keeps in memory for this database, beside the file system's cache.";

    /// <summary>The sweep interval.</summary>
    /// <param name="interval">The interval.</param>
    public static string SweepHelp(long interval) =>
        interval == 0
            ? "Zero switches the automatic sweep off: old record versions are removed only as records are read, or by a sweep someone runs."
            : "The server starts a sweep when the oldest interesting transaction falls this many transactions behind the oldest snapshot.";

    /// <summary>Forced writes.</summary>
    /// <param name="on">Whether they are on.</param>
    public static string ForcedWritesHelp(bool on) =>
        on
            ? "Every write goes through to the disk before a commit returns: slower, and safe against a crash of the server's machine."
            : "Writes are left in the operating system's cache: faster, and a crash of the server's machine can corrupt the database.";

    /// <summary>The reserved space.</summary>
    /// <param name="on">Whether space is reserved.</param>
    public static string ReserveHelp(bool on) =>
        on
            ? "Pages keep some room free, so that an update's old version can stay on the record's page."
            : "Pages are filled full, which suits a database that is only read.";

    /// <summary>The linger.</summary>
    public static string LingerHelp => "How long the server keeps the database open, cache included, after its last connection closes.";

    /// <summary>A linger of nothing.</summary>
    public static string NoLinger => "none";

    /// <summary>A linger.</summary>
    /// <param name="seconds">The seconds.</param>
    public static string Seconds(int seconds) => Number(seconds) + " s";

    /// <summary>The backup state.</summary>
    /// <param name="state">0 normal, 1 stalled, 2 merge.</param>
    public static string BackupState(int state) => state switch
    {
        0 => "normal",
        1 => "a physical backup is running (stalled)",
        2 => "merging after a physical backup",
        _ => "unknown (" + Number(state) + ")",
    };

    /// <summary>What the backup state means.</summary>
    public static string BackupHelp => "While nbackup has the database locked, changes go to a delta file that is merged back when it is unlocked.";

    /// <summary>The encryption state.</summary>
    /// <param name="state">0 not encrypted, 1 encrypted, 2 decrypting, 3 encrypting, or <see langword="null" />.</param>
    public static string CryptState(int? state) => state switch
    {
        0 => "not encrypted",
        1 => "encrypted",
        2 => "being decrypted",
        3 => "being encrypted",
        null => "not reported before Firebird 4.0",
        _ => "unknown (" + Number(state.Value) + ")",
    };

    /// <summary>What the encryption state means.</summary>
    public static string CryptHelp => "Database encryption is done by a plugin the server loads; the studio reads only its state.";

    /// <summary>What the list of indexes says of itself.</summary>
    public static string IndexesNote =>
        "The least selective first: an index whose selectivity is near 1 narrows a search very little. The numbers are as of the last SET STATISTICS "
        + "(or when the index was built), not of the data now; an index made on an empty table has none until then.";

    /// <summary>A database with no index of the application's.</summary>
    public static string NoIndexes => "This database has no index on a table of the application's.";

    /// <summary>An index with no computed selectivity.</summary>
    public static string NoSelectivity => "not computed";

    /// <summary>A switched-off index.</summary>
    public static string IndexInactive => "inactive";

    /// <summary>A unique index.</summary>
    public static string IndexUnique => "unique";

    /// <summary>A selectivity.</summary>
    /// <param name="value">The stored value.</param>
    public static string Selectivity(double value) => Real(value);

    /// <summary>What the list of formats says of itself.</summary>
    public static string FormatsNote =>
        "Each change of a table's columns makes a new format, of at most 255 before the database must be backed up and restored. The tables with the most first.";

    /// <summary>A format number against the most there can be.</summary>
    /// <param name="format">The number.</param>
    public static string FormatOf(int format) => Number(format) + " of 255";

    /// <summary>A database with no table of the application's.</summary>
    public static string NoTables => "This database has no table of the application's.";

    /// <summary>That a list was cut.</summary>
    /// <param name="shown">How many are shown.</param>
    public static string ListedFirst(int shown) => "The first " + Number(shown) + " are shown.";

    /// <summary>What the pointer pages give: an upper bound, never a size.</summary>
    public static string BoundNote =>
        "From the catalog alone: each pointer page of a table can hold a fixed number of data pages, so a table's data pages take at most this much. Indexes and large "
        + "blobs are not counted, and the real size may be far smaller.";

    /// <summary>An upper bound.</summary>
    /// <param name="bytes">The bytes, as written.</param>
    public static string UpTo(string bytes) => "up to " + bytes;

    /// <summary>The bound of every table with a single pointer page.</summary>
    /// <param name="bytes">The bytes, as written.</param>
    /// <param name="all">Whether there is no larger one.</param>
    public static string BoundOfTheRest(string bytes, bool all) =>
        all ? "No table's data pages take more than " + bytes + "." : "The data pages of every other table take " + bytes + " at most.";

    // ---------------------------------------------------------------------------------------------------------------
    // Measuring the tables.

    /// <summary>The action the audit names.</summary>
    public static string MeasureAction => "Measure table sizes";

    /// <summary>What the button does, for its help.</summary>
    /// <param name="size">The database's size, as written, or <see langword="null" />.</param>
    public static string MeasureHelp(string? size) =>
        "Asks the server's statistics service (what gstat runs) for every table's pages and fill and every index's depth. It reads every page of the database"
        + (size is null ? string.Empty : ", " + size + ",") + " and cannot be limited to one table or stopped, so it needs " + FirebirdText.OptionsName
        + ".Capabilities.BrowseDatabase and is recorded in the Activity log. On the server, SYSDBA and the owner may; from Firebird 4.0, also a role with "
        + "USE_GSTAT_UTILITY and IGNORE_DB_TRIGGERS.";

    /// <summary>What the page says beside the button of a measure the capability does not allow.</summary>
    /// <param name="option">The option a host would set, as it spells it.</param>
    public static string MeasureNeedsCapability(string option) => "Measuring reads every page of the database, so it needs " + option + ", which is false.";

    /// <summary>What the page says beside the button when a master switch turns the measure off.</summary>
    /// <param name="readOnlyOption">The switch that is on, as a host spells it.</param>
    /// <param name="turnedOff">What the switch turns off, as a sentence names it.</param>
    public static string MeasureReadOnly(string readOnlyOption, string turnedOff) =>
        "Measuring is off because " + readOnlyOption + " is true, which turns " + turnedOff + " off.";

    /// <summary>A measure that reads nothing above the size the studio takes on.</summary>
    /// <param name="size">The database's size, as written.</param>
    /// <param name="most">The most the studio measures, as written.</param>
    /// <param name="database">The database's path or alias, as the server names it.</param>
    public static string MeasureTooLarge(string size, string most, string database) =>
        "This database is " + size + ", more than the " + most + " the studio measures. Where the database file is, run: gstat -d -i -r \"" + database + "\"";

    /// <summary>What a recorded measure of a database too large says.</summary>
    public static string MeasureTooLargeEntry => "The database is larger than the studio measures.";

    /// <summary>A second measure of a database that is being measured.</summary>
    public static string MeasureRunning => "This database is being measured already; one measure runs at a time.";

    /// <summary>A measure the studio stopped waiting for.</summary>
    /// <param name="limit">How long it waited.</param>
    public static string MeasureNotWaitedFor(TimeSpan limit) =>
        "The server did not finish within " + limit.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)
        + " s and the studio stopped waiting. The server may still be reading; a new measure is refused until it ends.";

    /// <summary>A login the statistics service refuses.</summary>
    /// <param name="privilege">The system privilege the server said was missing, or <see langword="null" />.</param>
    public static string MeasureRefused(string? privilege) =>
        "The server refused: " + (privilege is null ? "this login may not read the database's statistics." : "this login lacks the system privilege " + privilege + ".")
        + " SYSDBA and the database's owner may; from Firebird 4.0, also a role with USE_GSTAT_UTILITY and IGNORE_DB_TRIGGERS.";

    /// <summary>A measure that failed for another reason.</summary>
    /// <param name="reason">What a page may say of the failure.</param>
    public static string MeasureFailed(string reason) => "The measure failed: " + reason;

    /// <summary>What a recorded measure says.</summary>
    /// <param name="tables">How many tables it measured.</param>
    public static string Measured(int tables) => "Measured: " + Counted(tables, "table") + ".";

    /// <summary>What a recorded measure that the visitor left says.</summary>
    public static string MeasureLeft => "cancelled";
}
