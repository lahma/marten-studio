using System.Globalization;

using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>What the overview reads of a database.</summary>
/// <param name="ServerVersion">The server's version.</param>
/// <param name="OdsVersion">The database's on-disk structure version.</param>
/// <param name="Database">The database's path or alias, as the server names it.</param>
/// <param name="PageSize">The page size, in bytes.</param>
/// <param name="Pages">The pages allocated to the database.</param>
/// <param name="SqlDialect">The database's SQL dialect.</param>
/// <param name="Owner">The user who owns the database, or <see langword="null" />.</param>
/// <param name="Created">When the database was created or last restored, in the server's time, or <see langword="null" />.</param>
/// <param name="CharacterSet">The default character set, or <see langword="null" />.</param>
/// <param name="Gap">The transaction numbers.</param>
/// <param name="Counts">The objects of each kind, by the token the browser counts under.</param>
internal sealed record FirebirdOverviewFacts(
    Version ServerVersion,
    Version OdsVersion,
    string Database,
    long PageSize,
    long Pages,
    int SqlDialect,
    string? Owner,
    DateTime? Created,
    string? CharacterSet,
    FirebirdTransactionGap Gap,
    IReadOnlyList<(string Kind, int Count)> Counts)
{
    /// <summary>The database's size: page size times pages.</summary>
    public long Bytes => PageSize * Pages;
}

/// <summary>What the server says of the studio's own connection, and the database triggers that would run for it.</summary>
/// <param name="ServerVersion">The server's version.</param>
/// <param name="User">The user the server logged the connection in as.</param>
/// <param name="Role">The connection's role, or <see langword="null" /> where it has none.</param>
/// <param name="AuthMethod">How the login was authenticated, or <see langword="null" />.</param>
/// <param name="Protocol">The protocol of the connection, or <see langword="null" />.</param>
/// <param name="ClientVersion">The version the client told the server, or <see langword="null" />.</param>
/// <param name="WireEncrypted">Whether the wire is encrypted; <see langword="null" /> where the server does not report it (3.0).</param>
/// <param name="WireCompressed">Whether the wire is compressed; <see langword="null" /> where the server does not report it (3.0).</param>
/// <param name="DatabaseTriggers">The active database triggers that run for a read of the studio's: on connect, disconnect, transaction start and rollback.</param>
internal sealed record FirebirdSessionFacts(
    Version ServerVersion,
    string User,
    string? Role,
    string? AuthMethod,
    string? Protocol,
    string? ClientVersion,
    bool? WireEncrypted,
    bool? WireCompressed,
    int DatabaseTriggers);

/// <summary>The settings of a database that decide what it takes and how it writes.</summary>
/// <param name="Database">The database's path or alias, as the server names it.</param>
/// <param name="PageSize">The page size, in bytes.</param>
/// <param name="Pages">The pages allocated to the database.</param>
/// <param name="Buffers">The pages the server caches for the database.</param>
/// <param name="SweepInterval">The sweep interval; zero switches the automatic sweep off.</param>
/// <param name="ForcedWrites">Whether writes go through to the disk.</param>
/// <param name="ReserveSpace">Whether pages keep room for record versions.</param>
/// <param name="Linger">How long the server keeps the database open after the last connection, in seconds, or <see langword="null" />.</param>
/// <param name="BackupState">0 normal, 1 stalled (a physical backup is running), 2 merging.</param>
/// <param name="CryptState">0 not encrypted, 1 encrypted, 2 decrypting, 3 encrypting; <see langword="null" /> where the server does not report it (3.0).</param>
internal sealed record FirebirdStorageSettingsRow(
    string Database,
    long PageSize,
    long Pages,
    long Buffers,
    long SweepInterval,
    bool ForcedWrites,
    bool ReserveSpace,
    int? Linger,
    int BackupState,
    int? CryptState)
{
    /// <summary>The database's size: page size times pages.</summary>
    public long Bytes => PageSize * Pages;
}

/// <summary>One index of a table of the application's.</summary>
/// <param name="Index">The index's name.</param>
/// <param name="Table">The table it is on.</param>
/// <param name="Unique">Whether it is unique.</param>
/// <param name="Inactive">Whether it is switched off.</param>
/// <param name="Selectivity">The server's stored selectivity (lower is better), or <see langword="null" /> where none was computed.</param>
internal sealed record FirebirdIndexSelectivityRow(string Index, string Table, bool Unique, bool Inactive, double? Selectivity);

/// <summary>How many record formats a table has of the 255 it may have.</summary>
/// <param name="Table">The table's name.</param>
/// <param name="Format">The number of its current format.</param>
internal sealed record FirebirdFormatRow(string Table, int Format);

/// <summary>A table's pointer pages, from which the most its data pages can take follows.</summary>
/// <param name="Table">The table's name.</param>
/// <param name="PointerPages">How many it has.</param>
internal sealed record FirebirdPointerPagesRow(string Table, long PointerPages);

/// <summary>Rows of a list that reads one more than it shows, to say that there are more.</summary>
/// <typeparam name="T">The row.</typeparam>
/// <param name="Rows">The rows shown.</param>
/// <param name="More">Whether the database has more.</param>
internal sealed record FirebirdListed<T>(IReadOnlyList<T> Rows, bool More);

/// <summary>What the storage page reads. A part is <see langword="null" /> where the login may not read it.</summary>
/// <param name="ServerVersion">The server's version.</param>
/// <param name="Settings">The database's settings.</param>
/// <param name="Indexes">The indexes, the least selective first.</param>
/// <param name="Formats">The tables, those with the most record formats first.</param>
/// <param name="PointerPages">The tables, those with the most pointer pages first.</param>
internal sealed record FirebirdStorageFacts(
    Version ServerVersion,
    FirebirdStorageSettingsRow? Settings,
    FirebirdListed<FirebirdIndexSelectivityRow>? Indexes,
    FirebirdListed<FirebirdFormatRow>? Formats,
    FirebirdListed<FirebirdPointerPagesRow>? PointerPages);

/// <summary>How big a database is, and where the server has it: what a measure asks before it reads every page of it.</summary>
/// <param name="Database">The database's path or alias, as the server names it.</param>
/// <param name="Bytes">The database's size: page size times pages.</param>
internal sealed record FirebirdDatabaseSize(string Database, long Bytes);

/// <summary>
/// The reads of the overview, the connection page and the storage page (D58): each runs in the one session it is given, so what a page shows was read in one
/// transaction.
/// </summary>
internal static class FirebirdPageQueries
{
    /// <summary>How many indexes, and how many tables, a list shows; a read asks for one more, to say that there are more.</summary>
    public const int Listed = 200;

    private const string Database =
        "select trim(trailing from d.mon$database_name), cast(d.mon$page_size as bigint), cast(d.mon$pages as bigint), cast(d.mon$sql_dialect as integer), "
        + "trim(trailing from d.mon$owner), cast(d.mon$creation_date as timestamp), cast(d.mon$oldest_transaction as bigint), cast(d.mon$oldest_active as bigint), "
        + "cast(d.mon$oldest_snapshot as bigint), cast(d.mon$next_transaction as bigint) from mon$database d";

    private const string Size = "select trim(trailing from d.mon$database_name), cast(d.mon$page_size as bigint) * cast(d.mon$pages as bigint) from mon$database d";

    // MON$CRYPT_STATE came with 4.0; on 3.0 the column is a null.
    private const string Settings4 = "cast(d.mon$crypt_state as integer)";
    private const string Settings3 = "cast(null as integer)";

    private const string SettingsStart =
        "select trim(trailing from d.mon$database_name), cast(d.mon$page_size as bigint), cast(d.mon$pages as bigint), cast(d.mon$page_buffers as bigint), "
        + "cast(d.mon$sweep_interval as bigint), cast(d.mon$forced_writes as integer), cast(d.mon$reserve_space as integer), "
        + "(select cast(r.rdb$linger as integer) from rdb$database r), cast(d.mon$backup_state as integer), ";

    private const string SettingsEnd = " from mon$database d";

    // The attachment's own row, and no other: what the server says of this connection.
    private const string Session =
        "select trim(trailing from current_user), trim(trailing from current_role), trim(trailing from a.mon$auth_method), "
        + "trim(trailing from a.mon$remote_protocol), trim(trailing from a.mon$client_version), ";

    private const string Wire4 = "a.mon$wire_encrypted, a.mon$wire_compressed";
    private const string Wire3 = "cast(null as boolean), cast(null as boolean)";

    private const string SessionFrom = " from mon$attachments a where a.mon$attachment_id = current_connection";

    // The types that run for a read that only rolls back: connect (8192), disconnect (8193), transaction start (8194) and rollback (8196). Commit (8195) does not.
    private const string DatabaseTriggers =
        "select count(*) from rdb$triggers t where t.rdb$trigger_type in (8192, 8193, 8194, 8196) and coalesce(t.rdb$trigger_inactive, 0) = 0 "
        + "and coalesce(t.rdb$system_flag, 0) = 0";

    // A persistent table of the application's: no view, no system table, no external or temporary table.
    private const string OwnTable = "coalesce(r.rdb$system_flag, 0) = 0 and r.rdb$view_blr is null and coalesce(r.rdb$relation_type, 0) = 0";

    // The server keeps 0 for an index made on an empty table until its statistics are computed again, however many rows came since: it says nothing, not "perfect".
    private static readonly string Indexes =
        "select first " + Invariant(Listed + 1) + " trim(trailing from i.rdb$index_name), trim(trailing from i.rdb$relation_name), "
        + "cast(coalesce(i.rdb$unique_flag, 0) as integer), cast(coalesce(i.rdb$index_inactive, 0) as integer), nullif(i.rdb$statistics, 0) "
        + "from rdb$indices i join rdb$relations r on r.rdb$relation_name = i.rdb$relation_name "
        + "where coalesce(i.rdb$system_flag, 0) = 0 and " + OwnTable + " "
        + "order by case when coalesce(i.rdb$statistics, 0) = 0 then 1 else 0 end, i.rdb$statistics desc, i.rdb$relation_name, i.rdb$index_name";

    private static readonly string Formats =
        "select first " + Invariant(Listed + 1) + " trim(trailing from r.rdb$relation_name), cast(coalesce(r.rdb$format, 0) as integer) from rdb$relations r "
        + "where " + OwnTable + " order by 2 desc, 1";

    // A pointer page is type 4 in RDB$PAGES: one row for each.
    private static readonly string PointerPages =
        "select first " + Invariant(Listed + 1) + " trim(trailing from r.rdb$relation_name), cast(count(*) as bigint) from rdb$pages p "
        + "join rdb$relations r on r.rdb$relation_id = p.rdb$relation_id where p.rdb$page_type = 4 and " + OwnTable
        + " group by r.rdb$relation_name order by 2 desc, 1";

    /// <summary>Reads the overview's facts in <paramref name="session" />.</summary>
    /// <param name="session">The read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<FirebirdOverviewFacts> ReadOverviewAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        FirebirdRows reader = await session.CreateCommand(Database).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new FirebirdModuleException("MON$DATABASE answered no row.");
        }

        string database = reader.GetString(0);
        long pageSize = reader.GetInt64(1);
        long pages = reader.GetInt64(2);
        int dialect = reader.GetInt32(3);
        string? owner = Text(reader, 4);
        DateTime? created = reader.IsDBNull(5) ? null : reader.GetDateTime(5);
        FirebirdTransactionGap gap = new(reader.GetInt64(6), reader.GetInt64(7), reader.GetInt64(8), reader.GetInt64(9));

        string? characterSet = await FirebirdCatalogQueries.ReadDefaultCharacterSetAsync(session, cancellationToken).ConfigureAwait(false);
        List<(string Kind, int Count)> counts = await FirebirdCatalogQueries.ReadCountsAsync(session, cancellationToken).ConfigureAwait(false);

        return new FirebirdOverviewFacts(
            session.ServerVersion, session.OdsVersion, database, pageSize, pages, dialect, owner, created, characterSet, gap, counts);
    }

    /// <summary>Reads what the server says of this read's own connection, and how many database triggers there are.</summary>
    /// <param name="session">The read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<FirebirdSessionFacts> ReadSessionAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        FirebirdRows reader = await session
            .CreateCommand(Session + (session.IsAtLeast(4) ? Wire4 : Wire3) + SessionFrom)
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new FirebirdModuleException("MON$ATTACHMENTS answered no row for this connection.");
        }

        string user = Text(reader, 0) ?? string.Empty;
        string? role = Text(reader, 1) is { } named && !string.Equals(named, "NONE", StringComparison.Ordinal) ? named : null;
        string? auth = Text(reader, 2);
        string? protocol = Text(reader, 3);
        string? client = Text(reader, 4);
        bool? encrypted = Flag(reader, 5);
        bool? compressed = Flag(reader, 6);

        object? triggers = await session.CreateCommand(DatabaseTriggers).ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);

        return new FirebirdSessionFacts(
            session.ServerVersion, user, role, auth, protocol, client, encrypted, compressed, Convert.ToInt32(triggers, CultureInfo.InvariantCulture));
    }

    /// <summary>Reads the storage page's facts in <paramref name="session" />, each part apart: one the login may not read is <see langword="null" />.</summary>
    /// <param name="session">The read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<FirebirdStorageFacts> ReadStorageAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        FirebirdStorageSettingsRow? settings = await PermittedAsync(() => ReadSettingsAsync(session, cancellationToken)).ConfigureAwait(false);

        FirebirdListed<FirebirdIndexSelectivityRow>? indexes = await PermittedAsync(() => ListAsync(
            session,
            Indexes,
            static r => new FirebirdIndexSelectivityRow(r.GetString(0), r.GetString(1), r.GetInt32(2) != 0, r.GetInt32(3) != 0, r.IsDBNull(4) ? null : r.GetDouble(4)),
            cancellationToken)).ConfigureAwait(false);

        FirebirdListed<FirebirdFormatRow>? formats = await PermittedAsync(() => ListAsync(
            session,
            Formats,
            static r => new FirebirdFormatRow(r.GetString(0), r.GetInt32(1)),
            cancellationToken)).ConfigureAwait(false);

        FirebirdListed<FirebirdPointerPagesRow>? pointerPages = await PermittedAsync(() => ListAsync(
            session,
            PointerPages,
            static r => new FirebirdPointerPagesRow(r.GetString(0), r.GetInt64(1)),
            cancellationToken)).ConfigureAwait(false);

        return new FirebirdStorageFacts(session.ServerVersion, settings, indexes, formats, pointerPages);
    }

    /// <summary>Reads how big the database is.</summary>
    /// <param name="session">The read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<FirebirdDatabaseSize> ReadSizeAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        FirebirdRows reader = await session.CreateCommand(Size).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new FirebirdModuleException("MON$DATABASE answered no row.");
        }

        return new FirebirdDatabaseSize(reader.GetString(0), reader.GetInt64(1));
    }

    private static async Task<FirebirdStorageSettingsRow> ReadSettingsAsync(FirebirdReadSession session, CancellationToken cancellationToken)
    {
        FirebirdRows reader = await session
            .CreateCommand(SettingsStart + (session.IsAtLeast(4) ? Settings4 : Settings3) + SettingsEnd)
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new FirebirdModuleException("MON$DATABASE answered no row.");
        }

        return new FirebirdStorageSettingsRow(
            reader.GetString(0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetInt64(4),
            reader.GetInt32(5) != 0,
            reader.GetInt32(6) != 0,
            reader.IsDBNull(7) ? null : reader.GetInt32(7),
            reader.GetInt32(8),
            reader.IsDBNull(9) ? null : reader.GetInt32(9));
    }

    private static async Task<FirebirdListed<T>> ListAsync<T>(FirebirdReadSession session, string sql, Func<FirebirdRows, T> read, CancellationToken cancellationToken)
    {
        List<T> rows = await session.CreateCommand(sql).ListAsync(read, cancellationToken).ConfigureAwait(false);

        bool more = rows.Count > Listed;

        if (more)
        {
            rows.RemoveRange(Listed, rows.Count - Listed);
        }

        return new FirebirdListed<T>(rows, more);
    }

    /// <summary>What <paramref name="read" /> gives, or <see langword="null" /> where the server says the login has no permission.</summary>
    private static async Task<T?> PermittedAsync<T>(Func<Task<T>> read)
        where T : class
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (FbException exception) when (exception.ErrorCode == FirebirdReader.NoPermission)
        {
            return null;
        }
    }

    private static string? Text(FirebirdRows reader, int ordinal)
    {
        string? value = reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>A flag, or <see langword="null" /> where the server has none to give.</summary>
    private static bool? Flag(FirebirdRows reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetBoolean(ordinal);

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
