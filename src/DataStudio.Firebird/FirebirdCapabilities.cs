namespace DataStudio.Firebird;

/// <summary>
/// The reads of the Firebird module that are authorized like writes, each off by default: a freshly mapped studio shows the structure of the application's Firebird
/// databases and reads no row, definition or statement. The Firebird module has no mutating capability: it never writes.
/// </summary>
/// <remarks>
/// Every capability is also off while <see cref="FirebirdOptions.ReadOnly" />, or the shell's <c>ReadOnly</c>, is on. <see cref="All" /> is the one greppable line that turns
/// every one on.
/// </remarks>
public sealed class FirebirdCapabilities
{
    /// <summary>Run read-only SQL from the Query page, on a connection of the studio's own in a read-only transaction.</summary>
    public bool RunSql { get; set; }

    /// <summary>Read the rows and the definitions of the tables, views and other objects of a database.</summary>
    public bool BrowseDatabase { get; set; }

    /// <summary>Read the definitions of a database's objects - a view's query, a trigger's source - without their rows.</summary>
    public bool ViewDefinitions { get; set; }

    /// <summary>See what the server's monitoring tables say of the database's other connections: who is connected and the statements they run.</summary>
    public bool ViewDatabaseActivity { get; set; }

    /// <summary>A capabilities object with every capability on.</summary>
    /// <returns>A new instance, so a host can switch one off after.</returns>
    public static FirebirdCapabilities All() => new()
    {
        RunSql = true,
        BrowseDatabase = true,
        ViewDefinitions = true,
        ViewDatabaseActivity = true,
    };
}
