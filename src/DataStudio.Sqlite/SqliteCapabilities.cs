namespace DataStudio.Sqlite;

/// <summary>
/// The reads of the SQLite module that are authorized like writes, each off by default: a freshly mapped studio shows the structure and the storage of the application's
/// SQLite databases and reads no row, definition or statement. The SQLite module has no mutating capability: it never writes.
/// </summary>
/// <remarks>
/// Every capability is also off while <see cref="SqliteOptions.ReadOnly" />, or the shell's <c>ReadOnly</c>, is on. <see cref="All" /> is the one greppable line that turns
/// every one on.
/// </remarks>
public sealed class SqliteCapabilities
{
    /// <summary>Run read-only SQL from the Query page, on the studio's own read-only, interruptible connection.</summary>
    public bool RunSql { get; set; }

    /// <summary>Read the rows and the definitions of the tables, views and other objects of a database.</summary>
    public bool BrowseDatabase { get; set; }

    /// <summary>Read the definitions of a database's objects - a view's query, a trigger's statement - without their rows.</summary>
    public bool ViewDefinitions { get; set; }

    /// <summary>A capabilities object with every capability on.</summary>
    /// <returns>A new instance, so a host can switch one off after.</returns>
    public static SqliteCapabilities All() => new()
    {
        RunSql = true,
        BrowseDatabase = true,
        ViewDefinitions = true,
    };
}
