using System.Globalization;

using DataStudio.Database.Services.Database;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// What the monitoring page reads of the <c>MON$</c> tables, all of it in one session: the server takes one snapshot of them per transaction, so the lists agree with
/// each other, and a new read takes a new one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Ages are the server's own.</b> Every age is <c>DATEDIFF</c> to <c>CURRENT_TIMESTAMP</c> in the database, so no time zone and no clock of this process's is in it.
/// </para>
/// <para>
/// <b>A statement's text is read short</b> (<see cref="StatementCap.DisplayCharacters" /> and one more, to know that there was more) and its plan not at all: a blob per row
/// of two hundred connections takes hundreds of milliseconds. The plan is read for the one statement a visitor opens.
/// </para>
/// </remarks>
internal static class FirebirdActivityQueries
{
    /// <summary>How many connections and transactions are listed; a read asks for one more, to say that there are more.</summary>
    public const int Listed = 500;

    /// <summary>How many running statements are listed.</summary>
    public const int ListedStatements = 200;

    /// <summary>How many tables the reads are listed of, those read most one record after another first.</summary>
    public const int ListedTables = 50;

    private const string Gap =
        "select cast(d.mon$oldest_transaction as bigint), cast(d.mon$oldest_active as bigint), cast(d.mon$oldest_snapshot as bigint), "
        + "cast(d.mon$next_transaction as bigint), cast(current_connection as bigint), "
        + "cast(coalesce(r.mon$record_seq_reads, 0) + coalesce(r.mon$record_idx_reads, 0) as bigint), "
        + "cast(coalesce(r.mon$record_waits, 0) as bigint), cast(coalesce(r.mon$record_conflicts, 0) as bigint), ";

    // What the Health page asks of the database and of this read's own connection, in the same row. The connection's own row is joined here, for the list of
    // connections is cut at its oldest, and this one is the newest.
    private const string State =
        ", cast(d.mon$sweep_interval as bigint), cast(d.mon$forced_writes as integer), cast(d.mon$read_only as integer), cast(d.mon$backup_state as integer), "
        + "cast(me.mon$attachment_id as bigint), me.mon$remote_protocol, me.mon$remote_address, ";

    private const string GapFrom =
        " from mon$database d left join mon$record_stats r on r.mon$stat_id = d.mon$stat_id and r.mon$stat_group = 0"
        + " left join mon$attachments me on me.mon$attachment_id = current_connection";

    // Who the server shows every connection to: the owner, SYSDBA, and from 4.0 whoever holds the system privilege; on 3.0 whoever is under the role RDB$ADMIN.
    private const string SeesAll4 =
        "case when current_user = d.mon$owner or current_user = 'SYSDBA' or rdb$system_privilege(monitor_any_attachment) then 1 else 0 end";

    private const string SeesAll3 = "case when current_user = d.mon$owner or current_user = 'SYSDBA' or current_role = 'RDB$ADMIN' then 1 else 0 end";

    // Each list asks for one row more than it shows, to say that there are more; what is left out of a list is left out here, so that it takes no place in it.

    // The studio's own read is this session's, and is in none of the lists' statements.
    private static readonly string Statements =
        "select first " + Invariant(ListedStatements + 1) + " cast(s.mon$statement_id as bigint), cast(s.mon$attachment_id as bigint), cast(s.mon$state as integer), "
        + "cast(datediff(millisecond from s.mon$timestamp to current_timestamp) as bigint), "
        + "cast(substring(s.mon$sql_text from 1 for " + Invariant(StatementCap.DisplayCharacters + 1) + ") as varchar(" + Invariant(StatementCap.DisplayCharacters + 1)
        + ") character set utf8) "
        + "from mon$statements s where s.mon$state <> 0 and s.mon$attachment_id <> current_connection "
        + "order by s.mon$timestamp, s.mon$statement_id";

    // The server's own transactions (the garbage collector's) are nobody's to end, and are not listed.
    private static readonly string Transactions =
        "select first " + Invariant(Listed + 1) + " cast(t.mon$transaction_id as bigint), cast(t.mon$attachment_id as bigint), cast(t.mon$state as integer), "
        + "cast(t.mon$isolation_mode as integer), cast(t.mon$read_only as integer), cast(t.mon$oldest_active as bigint), "
        + "cast(datediff(millisecond from t.mon$timestamp to current_timestamp) as bigint) "
        + "from mon$transactions t join mon$attachments a on a.mon$attachment_id = t.mon$attachment_id "
        + "where t.mon$attachment_id <> current_connection and coalesce(a.mon$system_flag, 0) = 0 order by t.mon$transaction_id";

    // The server's own attachments (SuperServer's cache writer and garbage collector) are not listed: when the server started them is how a restart is told from a
    // counter that went on.
    private const string Started = "select cast(min(a.mon$timestamp) as varchar(64)) from mon$attachments a where a.mon$system_flag <> 0";

    // The tables of the application alone: the system tables' reads are the engine's own work.
    private static readonly string Tables =
        "select first " + Invariant(ListedTables + 1) + " trim(trailing from t.mon$table_name), cast(r.mon$record_seq_reads as bigint), cast(r.mon$record_idx_reads as bigint) "
        + "from mon$table_stats t join mon$record_stats r on r.mon$stat_id = t.mon$record_stat_id "
        + "join rdb$relations rel on rel.rdb$relation_name = t.mon$table_name "
        + "where t.mon$stat_group = 0 and coalesce(rel.rdb$system_flag, 0) = 0 and r.mon$record_seq_reads + r.mon$record_idx_reads > 0 "
        + "order by 2 desc, 3 desc, 1";

    private const string Plan =
        "select s.mon$explained_plan, cast(s.mon$attachment_id as bigint) from mon$statements s "
        + "where s.mon$statement_id = @id and s.mon$state <> 0 and s.mon$attachment_id <> current_connection";

    /// <summary>One snapshot of the monitoring tables.</summary>
    /// <param name="session">The read's session.</param>
    /// <param name="readAt">When it is, on this process's clock, for the page.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<FirebirdActivitySnapshot> ReadAsync(FirebirdReadSession session, DateTimeOffset readAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        bool four = session.IsAtLeast(4);

        string wire = four ? "me.mon$wire_encrypted" : "cast(null as boolean)";

        FirebirdRows database = await session.CreateCommand(Gap + (four ? SeesAll4 : SeesAll3) + State + wire + GapFrom)
            .ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        if (!await database.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new FirebirdModuleException("MON$DATABASE answered no row.");
        }

        FirebirdTransactionGap gap = new(database.GetInt64(0), database.GetInt64(1), database.GetInt64(2), database.GetInt64(3));
        long own = database.GetInt64(4);
        long reads = database.GetInt64(5);
        long waits = database.GetInt64(6);
        long conflicts = database.GetInt64(7);
        bool seesAll = database.GetInt32(8) != 0;

        FirebirdDatabaseState state = new(
            Number(database, 9),
            database.GetInt32(10) != 0,
            database.GetInt32(11) != 0,
            database.GetInt32(12));

        FirebirdOwnWire? ownWire = database.IsDBNull(13)
            ? null
            : new FirebirdOwnWire(Text(database, 14), Text(database, 15), database.IsDBNull(16) ? null : database.GetBoolean(16));

        (List<FirebirdActivityConnection> connections, bool moreConnections) = await ConnectionsAsync(session, four, own, cancellationToken).ConfigureAwait(false);
        List<string?> started = await session.CreateCommand(Started).ListAsync(static row => Text(row, 0), cancellationToken).ConfigureAwait(false);

        List<FirebirdActivityTransaction> transactions = await session.CreateCommand(Transactions).ListAsync(
            static row => new FirebirdActivityTransaction(
                row.GetInt64(0),
                row.GetInt64(1),
                row.GetInt32(2) == 1,
                row.GetInt32(3),
                row.GetInt32(4) != 0,
                Number(row, 5),
                Age(row, 6) ?? TimeSpan.Zero),
            cancellationToken).ConfigureAwait(false);

        List<FirebirdActivityStatement> statements = await session.CreateCommand(Statements).ListAsync(
            static row =>
            {
                // Measured before the trim: a cut that ends in blanks is a cut all the same.
                string read = row.IsDBNull(4) ? string.Empty : row.GetString(4);
                (string shown, string? note) = StatementCap.Show(read.Trim(), read.Length > StatementCap.DisplayCharacters, StatementCap.DisplayCharacters);

                return new FirebirdActivityStatement(row.GetInt64(0), row.GetInt64(1), row.GetInt32(2) == 2, Age(row, 3), shown, note);
            },
            cancellationToken).ConfigureAwait(false);

        List<FirebirdTableReads> tables = await session.CreateCommand(Tables).ListAsync(
            static row => new FirebirdTableReads(row.GetString(0), row.GetInt64(1), row.GetInt64(2)),
            cancellationToken).ConfigureAwait(false);

        return new FirebirdActivitySnapshot
        {
            ReadAt = readAt,
            Gap = gap,
            SeesEveryConnection = seesAll,
            State = state,
            OwnWire = ownWire,

            // A server that shares no page cache between connections (Classic, SuperClassic) keeps the database's own counters at zero.
            KeptDatabaseWide = reads > 0,
            RecordReads = reads,
            RecordWaits = waits,
            RecordConflicts = conflicts,
            ServerStarted = started.FirstOrDefault(),
            Connections = connections,
            MoreConnections = moreConnections,
            Transactions = Cut(transactions, Listed, out bool moreTransactions),
            MoreTransactions = moreTransactions,
            Statements = Cut(statements, ListedStatements, out bool moreStatements),
            MoreStatements = moreStatements,
            Tables = Cut(tables, ListedTables, out bool moreTables),
            MoreTables = moreTables,
        };
    }

    /// <summary>
    /// The plan the engine keeps of one running statement of another connection, or <see langword="null" /> when the statement runs no longer (or this login may not see
    /// it), and empty when the server keeps no plan of it.
    /// </summary>
    /// <param name="session">The read's session.</param>
    /// <param name="statementId">The statement.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public static async Task<FirebirdRunningPlan?> PlanAsync(FirebirdReadSession session, long statementId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        FirebirdRows rows = await session.CreateCommand(Plan).AddParameter("@id", statementId).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        return await rows.ReadAsync(cancellationToken).ConfigureAwait(false) ? new FirebirdRunningPlan(rows.GetInt64(1), Text(rows, 0) ?? string.Empty) : null;
    }

    private static async Task<(List<FirebirdActivityConnection> Listed, bool More)> ConnectionsAsync(
        FirebirdReadSession session,
        bool four,
        long own,
        CancellationToken cancellationToken)
    {
        string sql =
            "select first " + Invariant(Listed + 1) + " cast(a.mon$attachment_id as bigint), cast(a.mon$state as integer), "
            + "trim(trailing from a.mon$user), trim(trailing from a.mon$role), a.mon$remote_process, a.mon$remote_host, a.mon$remote_address, a.mon$remote_protocol, "
            + "cast(datediff(millisecond from a.mon$timestamp to current_timestamp) as bigint), "
            + (four ? "a.mon$wire_encrypted, a.mon$wire_crypt_plugin, " : "cast(null as boolean), cast(null as varchar(63)), ")
            + "cast(coalesce(r.mon$record_waits, 0) as bigint), cast(coalesce(r.mon$record_conflicts, 0) as bigint) "
            + "from mon$attachments a left join mon$record_stats r on r.mon$stat_id = a.mon$stat_id and r.mon$stat_group = 1 "
            + "where coalesce(a.mon$system_flag, 0) = 0 order by a.mon$timestamp, a.mon$attachment_id";

        List<FirebirdActivityConnection> listed = await session.CreateCommand(sql).ListAsync(
            rows =>
            {
                long id = rows.GetInt64(0);
                string? role = Text(rows, 3);

                return new FirebirdActivityConnection(
                    id,
                    Text(rows, 2),
                    role is "NONE" ? null : role,
                    Text(rows, 4),
                    Text(rows, 5),
                    Text(rows, 6),
                    Text(rows, 7),
                    Age(rows, 8),
                    rows.GetInt32(1) == 1,
                    rows.IsDBNull(9) ? null : rows.GetBoolean(9),
                    Text(rows, 10),
                    rows.GetInt64(11),
                    rows.GetInt64(12),
                    Own: id == own);
            },
            cancellationToken).ConfigureAwait(false);

        return (Cut(listed, Listed, out bool more), more);
    }

    private static List<T> Cut<T>(List<T> rows, int limit, out bool more)
    {
        more = rows.Count > limit;

        if (more)
        {
            rows.RemoveRange(limit, rows.Count - limit);
        }

        return rows;
    }

    private static string? Text(FirebirdRows row, int ordinal)
    {
        if (row.IsDBNull(ordinal))
        {
            return null;
        }

        string text = row.GetString(ordinal).Trim();
        return text.Length == 0 ? null : text;
    }

    private static string Invariant(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static long Number(FirebirdRows row, int ordinal) => row.IsDBNull(ordinal) ? 0 : row.GetInt64(ordinal);

    // A clock that moved back makes a negative age of something that just started.
    private static TimeSpan? Age(FirebirdRows row, int ordinal) =>
        row.IsDBNull(ordinal) ? null : TimeSpan.FromMilliseconds(Math.Max(0, row.GetInt64(ordinal)));
}
