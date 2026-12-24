using Microsoft.Data.Sqlite;

using SQLitePCL;

using DataStudio.Database.Services;

namespace DataStudio.Sqlite.Internal.Sql;

/// <summary>
/// D52's third layer: SQLite's own authorizer on every connection the studio reads through, which decides, for every action a statement
/// would take while it is prepared, whether SQLite may go on. It is an allowlist: what is not named here is denied, and so is any action
/// code SQLite adds later.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why it is the load-bearing layer.</b> <c>Mode=ReadOnly</c> (layer 1) does not stop <c>VACUUM INTO '&lt;path&gt;'</c>, which writes a full copy of the
/// database to any path the process can write; <c>PRAGMA query_only = 1</c> (layer 2) is switched off by the visitor's own <c>PRAGMA query_only = 0</c>, and
/// leaves a zero-byte file behind <c>VACUUM INTO</c>. Only denying <c>ATTACH</c>, which both <c>VACUUM</c> forms raise, stops them; and a named shared-cache
/// memory database cannot be opened read-only at all. Measured in SPIKE-P0, B2, B3 and B6.
/// </para>
/// <para>
/// <b>The decision is the table below, in one place, so a reviewer reads it at once.</b> Nothing here parses SQL.
/// </para>
/// </remarks>
internal static class SqliteAuthorizer
{
    /// <summary>The authorizer's answer that lets the statement go on (<c>SQLITE_OK</c>).</summary>
    internal const int Ok = 0;

    /// <summary>The authorizer's answer that fails the statement's preparation with <c>SQLITE_AUTH</c> (<c>SQLITE_DENY</c>).</summary>
    internal const int Deny = 1;

    // The action codes SQLite hands the authorizer (sqlite3.h, SQLITE_SELECT and its neighbours). Named only where the decision needs them.
    internal const int ActionPragma = 19;
    internal const int ActionRead = 20;
    internal const int ActionSelect = 21;
    internal const int ActionTransaction = 22;
    internal const int ActionFunction = 31;
    internal const int ActionSavepoint = 32;
    internal const int ActionRecursive = 33;

    // ------------------------------------------------------------------------------------------------------------------------------
    // D52: THE ALLOWLIST. Everything not named below is denied: every CREATE_*, DROP_*, INSERT, UPDATE, DELETE, ALTER_TABLE, ANALYZE,
    // REINDEX, ATTACH, DETACH, CREATE_VTABLE and DROP_VTABLE, and any code this table does not know.
    // ------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The actions of a read: reading a column, a select, a recursive CTE, a transaction or a savepoint (a read's own, and <c>EXPLAIN</c>'s).</summary>
    private static readonly int[] AllowedActions = [ActionSelect, ActionRead, ActionRecursive, ActionTransaction, ActionSavepoint];

    /// <summary>The functions that load code or change how SQLite tokenizes, denied whatever the connection's own settings say (compared ignoring case).</summary>
    private static readonly string[] DeniedFunctions = ["load_extension", "fts3_tokenizer"];

    /// <summary>Pragmas the studio reads with or without an argument: they describe a table, an index or a foreign key, or check the file, and an argument names the object (compared ignoring case).</summary>
    private static readonly string[] PragmasWithOrWithoutArgument =
    [
        "table_info", "table_xinfo", "table_list", "index_list", "index_info", "index_xinfo", "foreign_key_list", "foreign_key_check", "quick_check", "integrity_check",
    ];

    /// <summary>
    /// Pragmas that read a setting when they have no argument and assign it when they have one, so they are allowed only without one (compared ignoring case).
    /// Not in this list, so denied even with no argument because they write: <c>optimize</c>, <c>incremental_vacuum</c>, <c>wal_checkpoint</c>, <c>shrink_memory</c>.
    /// </summary>
    private static readonly string[] PragmasWithoutArgument =
    [
        "journal_mode", "page_count", "page_size", "freelist_count", "user_version", "application_id", "schema_version", "data_version", "synchronous", "foreign_keys",
        "busy_timeout", "compile_options", "database_list", "wal_autocheckpoint", "query_only", "mmap_size", "auto_vacuum", "cache_size", "encoding", "temp_store",
        "max_page_count", "function_list", "module_list", "pragma_list", "collation_list", "recursive_triggers", "automatic_index", "secure_delete", "cell_size_check",
        "trusted_schema",
    ];

    /// <summary>Whether SQLite may carry out the action it has described (the pure decision, <see cref="Ok" /> or <see cref="Deny" /> in <see cref="Authorize" />).</summary>
    /// <param name="action">The action code.</param>
    /// <param name="first">The first detail: for <c>PRAGMA</c> the pragma's name.</param>
    /// <param name="second">The second detail: for <c>PRAGMA</c> its argument, or <see langword="null" />; for <c>FUNCTION</c> the function's name.</param>
    public static bool Allows(int action, string? first, string? second)
    {
        if (Array.IndexOf(AllowedActions, action) >= 0)
        {
            return true;
        }

        return action switch
        {
            ActionFunction => !Contains(DeniedFunctions, second),
            ActionPragma => AllowsPragma(first, second),
            _ => false,
        };
    }

    /// <summary>The delegate SQLite calls, for every action of every statement the connection prepares.</summary>
    internal static int Authorize(object? userData, int action, string? first, string? second, string? database, string? triggerOrView) =>
        Allows(action, first, second) ? Ok : Deny;

    /// <summary>Installs the authorizer on <paramref name="connection" />, which is open.</summary>
    /// <exception cref="InvalidOperationException">SQLite refused to install it.</exception>
    public static void Install(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        int result = raw.sqlite3_set_authorizer(connection.Handle, Authorize, null);
        if (result != raw.SQLITE_OK)
        {
            throw new StudioSentenceException("SQLite would not install the studio's read guard (result " + result + "); the connection is not used.");
        }
    }

    /// <summary>Removes the authorizer from <paramref name="connection" />, which is open.</summary>
    public static void Clear(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        raw.sqlite3_set_authorizer(connection.Handle, (strdelegate_authorizer?) null, null);
    }

    private static bool AllowsPragma(string? name, string? argument)
    {
        if (name is null)
        {
            return false;
        }

        if (Contains(PragmasWithOrWithoutArgument, name))
        {
            return true;
        }

        return argument is null && Contains(PragmasWithoutArgument, name);
    }

    private static bool Contains(string[] names, string? name)
    {
        if (name is null)
        {
            return false;
        }

        foreach (string candidate in names)
        {
            if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
