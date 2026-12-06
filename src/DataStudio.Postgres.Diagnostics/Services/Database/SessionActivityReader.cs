using DataStudio.Database.Services.Health;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services.Live;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Settings;

using Npgsql;

namespace DataStudio.Postgres.Services.Database;

/// <summary>Reads one snapshot of a database's sessions, locks and prepared transactions.</summary>
/// <remarks>An interface so a component or service test can hand the page a snapshot without Postgres (D12).</remarks>
internal interface ISessionActivityReader
{
    /// <summary>Reads the snapshot. Throws what the database throws.</summary>
    /// <param name="resolved">The database, resolved by a visitor the store policy passed for it as a whole.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<SessionSnapshot> ReadAsync(ResolvedSource resolved, CancellationToken cancellationToken);
}

/// <summary>
/// The real reader: the statements from <see cref="HealthConnectionQueries" /> - the sessions, the locks, the prepared
/// transactions, the lock table's blocking graph and, on PostgreSQL 19, <c>pg_stat_lock</c> - the connections by
/// application and the whole server's connections by holder (issue #20), on one connection, each in the health advisor's
/// read-only transaction.
/// </summary>
/// <remarks>
/// It runs through the advisor's own <see cref="HealthSqlRunner" /> rather than a session of its own, so the
/// guard is the same one the checks have: <c>SET TRANSACTION READ ONLY</c>, <c>statement_timeout</c> (the
/// studio's <c>QueryTimeout</c>, never more than fifteen seconds), <c>lock_timeout</c>, <c>search_path</c> pinned
/// to <c>pg_catalog</c>, <c>SqlConsoleRole</c> when one is set - which is the role whose
/// <c>pg_read_all_stats</c> membership decides what it sees - a row cap, and every statement recorded for Show
/// SQL.
/// </remarks>
internal sealed class SessionActivityReader : ISessionActivityReader
{
    private readonly IDiagnosticsSettings settings;
    private readonly TimeProvider timeProvider;

    public SessionActivityReader(IDiagnosticsSettings settings, TimeProvider? timeProvider = null)
    {
        this.settings = settings;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<SessionSnapshot> ReadAsync(ResolvedSource resolved, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        TimeSpan timeout = settings.QueryTimeout < HealthSweeper.MaxStatementTimeout ? settings.QueryTimeout : HealthSweeper.MaxStatementTimeout;

        await using HealthConnection connection = new(resolved.Target);
        HealthSqlRunner sql = new(connection, new ReadOnlySqlOptions { StatementTimeout = timeout, Role = settings.SqlConsoleRole }, observer: null);

        DateTimeOffset readAt = timeProvider.GetUtcNow();

        IReadOnlyList<(SessionVisibility Visibility, SessionRow? Row, long Total)> sessions = await sql
            .QueryAsync(HealthConnectionQueries.SessionSnapshot(), MapSession, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<(LockRow Row, long Total)> locks = await sql
            .QueryAsync(HealthConnectionQueries.LockSnapshot(), MapLock, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<(int MaxPrepared, PreparedRow? Row)> prepared = await sql
            .QueryAsync(HealthConnectionQueries.PreparedTransactions(), SessionReads.Prepared, cancellationToken)
            .ConfigureAwait(false);

        // Issue #8 G9: by application, over every session the role may see rather than the capped list above.
        IReadOnlyList<ApplicationRow> applications = await sql
            .QueryAsync(ConnectionsByApplicationQueries.Read(), MapApplication, cancellationToken)
            .ConfigureAwait(false);

        // Issue #20: the whole server's connections by holder - the one read of this snapshot that is not about this database.
        IReadOnlyList<HolderRow> holders = await sql
            .QueryAsync(HealthConnectionQueries.ServerHolders(), MapHolder, cancellationToken)
            .ConfigureAwait(false);

        // X3: Blocking's tree - the waiting sessions and who blocks them, from the same one read of the lock table a sweep makes.
        LockTableRead blocking = LockTableRead.Fold(
            await sql.QueryAsync(HealthConnectionQueries.LockTable(), LockTableRead.Map, cancellationToken).ConfigureAwait(false),
            readAt);

        // PostgreSQL 19's per-lock-type counters, asked only of a server that has the view.
        IReadOnlyList<LockStatisticsRow>? statistics = Server.PostgresFeatures.Has(Server.PostgresFeature.PgStatLock, blocking.ServerVersion)
            ? await LockStatisticsAsync(sql, cancellationToken).ConfigureAwait(false)
            : null;

        // PostgreSQL 18's per-backend I/O, in one statement for every session just read, and not asked of an older server.
        IReadOnlyDictionary<int, SessionBackendIo>? backendIo = Server.PostgresFeatures.Has(Server.PostgresFeature.BackendIo, blocking.ServerVersion)
            ? await BackendIoAsync(sql, [.. sessions.Where(static x => x.Row is not null).Select(static x => x.Row!.ProcessId)], cancellationToken)
                .ConfigureAwait(false)
            : null;

        return new SessionSnapshot(
            readAt,
            sessions.Count > 0 ? sessions[0].Visibility : SessionVisibility.Everything,
            sessions.Count > 0 ? sessions[0].Total : 0,
            [.. sessions.Where(static x => x.Row is not null).Select(static x => x.Row!)],
            locks.Count > 0 ? locks[0].Total : 0,
            [.. locks.Select(static x => x.Row)],
            prepared.Count > 0 ? prepared[0].MaxPrepared : 0,
            [.. prepared.Where(static x => x.Row is not null).Select(static x => x.Row!)],
            Labelled(sql.Statements))
        {
            Connections = Connections(applications),
            Holders = Holders(holders),
            Blocking = blocking,
            LockStatistics = statistics,
            BackendIo = backendIo,
        };
    }

    /// <summary>
    /// The sessions' <c>pg_stat_get_backend_io</c>, or an empty answer when there are no sessions (no statement is run for
    /// none). A refusal that is the server's - the function revoked on a platform - is the same empty answer, not a failed
    /// page: the sessions are the page, the I/O one column of it.
    /// </summary>
    private static async Task<IReadOnlyDictionary<int, SessionBackendIo>> BackendIoAsync(
        HealthSqlRunner sql,
        IReadOnlyCollection<int> processIds,
        CancellationToken cancellationToken)
    {
        if (processIds.Count == 0)
        {
            return new Dictionary<int, SessionBackendIo>();
        }

        try
        {
            IReadOnlyList<(int ProcessId, SessionBackendIo Io)> rows = await sql
                .QueryAsync(HealthConnectionQueries.BackendIo(processIds), MapBackendIo, cancellationToken)
                .ConfigureAwait(false);

            return rows.ToDictionary(static x => x.ProcessId, static x => x.Io);
        }
        catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.UndefinedFunction or PostgresErrorCodes.InsufficientPrivilege)
        {
            return new Dictionary<int, SessionBackendIo>();
        }
    }

    /// <summary>One row of <see cref="HealthConnectionQueries.BackendIo" />.</summary>
    internal static (int ProcessId, SessionBackendIo Io) MapBackendIo(NpgsqlDataReader reader) => (
        reader.GetInt32(0),
        new SessionBackendIo(
            reader.IsDBNull(1) ? 0 : reader.GetInt64(1),
            reader.IsDBNull(2) ? 0d : reader.GetDouble(2),
            reader.IsDBNull(3) ? 0d : reader.GetDouble(3),
            reader.IsDBNull(4) ? 0 : reader.GetInt64(4),
            reader.IsDBNull(5) ? 0d : reader.GetDouble(5),
            reader.IsDBNull(6) ? 0d : reader.GetDouble(6),
            reader.IsDBNull(7) ? 0 : reader.GetInt64(7),
            reader.IsDBNull(8) ? 0 : reader.GetInt64(8),
            reader.IsDBNull(9) ? 0 : reader.GetInt64(9)));

    /// <summary>
    /// What each statement of the snapshot reads, in words, keyed by the text its builder writes: the Sessions page draws a
    /// "Show SQL" per statement, on both tabs, and five that all said "Show SQL" told nobody which was which (0.6's UI sweep).
    /// A statement not listed here keeps no label, and its disclosure says "Show SQL" as before.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [HealthConnectionQueries.SessionSnapshot().Sql] = "the sessions",
        [HealthConnectionQueries.LockSnapshot().Sql] = "the locks",
        [HealthConnectionQueries.PreparedTransactions().Sql] = "prepared transactions",
        [ConnectionsByApplicationQueries.Read().Sql] = "connections by application",
        [HealthConnectionQueries.ServerHolders().Sql] = "the server's connections by holder",
        [HealthConnectionQueries.LockTable().Sql] = "who blocks whom",
        [HealthConnectionQueries.LockStatistics().Sql] = "lock waits by type",
        [HealthConnectionQueries.BackendIo([]).Sql] = "each session's I/O",
    };

    /// <summary>The statements the snapshot ran, each named by what it reads where <see cref="Labels" /> knows it.</summary>
    internal static IReadOnlyList<HealthStatement> Labelled(IReadOnlyList<HealthStatement> statements)
    {
        ArgumentNullException.ThrowIfNull(statements);

        return [.. statements.Select(static x => x.Label is null && Labels.TryGetValue(x.Sql, out string? label) ? x with { Label = label } : x)];
    }

    /// <summary>
    /// <c>pg_stat_lock</c>, or <see langword="null" /> when the server refuses it for a reason that is the server's - a release
    /// candidate whose view is not the one the gate expected, a platform that revokes it - so the section is absent rather than
    /// the page failed. Anything else is the page's failure, as any statement's is.
    /// </summary>
    private static async Task<IReadOnlyList<LockStatisticsRow>?> LockStatisticsAsync(HealthSqlRunner sql, CancellationToken cancellationToken)
    {
        try
        {
            return await sql.QueryAsync(HealthConnectionQueries.LockStatistics(), MapLockStatistics, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn
                                                  or PostgresErrorCodes.InsufficientPrivilege)
        {
            return null;
        }
    }

    /// <summary>One row of <see cref="HealthConnectionQueries.LockStatistics" />.</summary>
    internal static LockStatisticsRow MapLockStatistics(NpgsqlDataReader reader) => new(
        reader.GetString(0),
        reader.IsDBNull(1) ? 0 : reader.GetInt64(1),
        reader.IsDBNull(2) ? 0d : reader.GetDouble(2),
        reader.IsDBNull(3) ? 0 : reader.GetInt64(3),
        SessionReads.Value<DateTimeOffset>(reader, 4));

    /// <summary>One row of <see cref="ConnectionsByApplicationQueries.Read" />: the budget, and a total or an application.</summary>
    internal sealed record ApplicationRow(
        bool CanReadAllStats,
        int MaxConnections,
        int Reserved,
        long ServerConnections,
        bool IsTotal,
        SessionApplicationCounts? Counts,
        long ApplicationCount);

    /// <summary>One row of <see cref="ConnectionsByApplicationQueries.Read" />.</summary>
    internal static ApplicationRow MapApplication(NpgsqlDataReader reader) => new(
        reader.GetBoolean(0),
        reader.GetInt32(1),
        reader.GetInt32(2),
        reader.GetInt64(3),
        !reader.IsDBNull(4) && reader.GetBoolean(4),
        reader.IsDBNull(6)
            ? null
            : new SessionApplicationCounts(
                reader.IsDBNull(4) || reader.GetBoolean(4) ? null : SessionReads.Text(reader, 5) ?? string.Empty,
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetInt64(8),
                reader.GetInt64(9),
                reader.GetInt64(10),
                reader.GetInt64(11),
                SessionReads.Seconds(reader, 12)),
        reader.IsDBNull(13) ? 0 : reader.GetInt64(13));

    /// <summary>The rows as one reading, or <see langword="null" /> when the statement answered nothing at all.</summary>
    internal static SessionConnections? Connections(IReadOnlyList<ApplicationRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        if (rows.Count == 0)
        {
            return null;
        }

        ApplicationRow first = rows[0];
        SessionApplicationCounts total = rows.FirstOrDefault(static x => x.IsTotal)?.Counts
            ?? new SessionApplicationCounts(null, 0, 0, 0, 0, 0, 0, null);

        return new SessionConnections(
            first.CanReadAllStats,
            first.MaxConnections,
            first.Reserved,
            first.ServerConnections,
            total,
            [.. rows.Where(static x => !x.IsTotal && x.Counts is not null).Select(static x => x.Counts!)],
            first.ApplicationCount);
    }

    /// <summary>One row of <see cref="HealthConnectionQueries.ServerHolders" />: the connection settings, and a group of sessions.</summary>
    internal sealed record HolderRow(
        bool CanReadAllStats,
        int MaxConnections,
        int SuperuserReserved,
        int Reserved,
        int ServerVersion,
        long ServerConnections,
        long GroupCount,
        SessionHolderGroup? Group);

    /// <summary>One row of <see cref="HealthConnectionQueries.ServerHolders" />.</summary>
    internal static HolderRow MapHolder(NpgsqlDataReader reader) => new(
        reader.GetBoolean(0),
        reader.GetInt32(1),
        reader.GetInt32(2),
        reader.GetInt32(3),
        reader.GetInt32(4),
        reader.GetInt64(5),
        reader.IsDBNull(6) ? 0 : reader.GetInt64(6),
        reader.IsDBNull(7)
            ? null
            : new SessionHolderGroup(
                SessionReads.Text(reader, 7) ?? string.Empty,
                SessionReads.Text(reader, 8) ?? string.Empty,
                SessionReads.Text(reader, 9) ?? string.Empty,
                SessionReads.Text(reader, 10),
                !reader.IsDBNull(11) && reader.GetBoolean(11),
                reader.GetInt64(12),
                reader.GetInt64(13),
                reader.GetInt64(14),
                reader.GetInt64(15),
                reader.GetInt64(16),
                SessionReads.Seconds(reader, 17),
                SessionReads.Seconds(reader, 18),
                !reader.IsDBNull(19) && reader.GetBoolean(19)));

    /// <summary>The rows as one reading, or <see langword="null" /> when the statement answered nothing at all.</summary>
    internal static SessionServerHolders? Holders(IReadOnlyList<HolderRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        if (rows.Count == 0)
        {
            return null;
        }

        HolderRow first = rows[0];

        return new SessionServerHolders(
            first.CanReadAllStats,
            first.MaxConnections,
            first.SuperuserReserved,
            first.Reserved,
            first.ServerVersion,
            first.ServerConnections,
            first.GroupCount,
            [.. rows.Where(static x => x.Group is not null).Select(static x => x.Group!)]);
    }

    /// <summary>The most bytes one character takes in any server encoding Postgres supports (UTF-8's four).</summary>
    internal const int MaxCharacterBytes = 4;

    /// <summary>One row of <see cref="HealthConnectionQueries.SessionSnapshot" />.</summary>
    internal static (SessionVisibility Visibility, SessionRow? Row, long Total) MapSession(NpgsqlDataReader reader)
    {
        SessionVisibility visibility = new(reader.GetBoolean(0), reader.GetInt64(1));

        if (reader.IsDBNull(3))
        {
            return (visibility, null, 0);
        }

        int? trackSize = SessionReads.Value<int>(reader, 2);
        int? bytes = SessionReads.Value<int>(reader, 21);
        int? characters = SessionReads.Value<int>(reader, 22);

        // Postgres keeps at most track_activity_query_size - 1 bytes, and cuts on a character boundary
        // (pg_mbcliplen), so a cut text in a multibyte encoding can stop up to three bytes short of that - a UTF-8
        // character is at most four. The read then keeps MaxQueryCharacters of what Postgres kept.
        bool truncated = (trackSize is { } size && bytes is { } length && length >= size - MaxCharacterBytes)
            || characters > HealthConnectionQueries.MaxQueryCharacters;

        SessionRow row = new(
            reader.GetInt32(3),
            SessionReads.Text(reader, 4),
            SessionReads.Text(reader, 5),
            SessionReads.Text(reader, 6),
            SessionReads.Value<DateTimeOffset>(reader, 7),
            SessionReads.Value<DateTimeOffset>(reader, 8),
            SessionReads.Value<DateTimeOffset>(reader, 9),
            SessionReads.Text(reader, 11),
            SessionReads.Text(reader, 12),
            SessionReads.Text(reader, 13),
            !reader.IsDBNull(14) && reader.GetBoolean(14),
            !reader.IsDBNull(15) && reader.GetBoolean(15),
            SessionReads.Seconds(reader, 16),
            SessionReads.Seconds(reader, 17),
            SessionReads.Seconds(reader, 18),
            SessionReads.Pids(reader, 19),
            SessionReads.Text(reader, 20),
            truncated);

        return (visibility, row, reader.GetInt64(23));
    }

    /// <summary>One row of <see cref="HealthConnectionQueries.LockSnapshot" />.</summary>
    internal static (LockRow Row, long Total) MapLock(NpgsqlDataReader reader) => (
        new LockRow(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetBoolean(3),
            SessionReads.Locked(reader, 4),
            SessionReads.Value<long>(reader, 8),
            SessionReads.Seconds(reader, 9)),
        reader.GetInt64(10));
}

/// <summary>
/// One snapshot per database every few seconds, however many visitors or clicks ask - the floor that keeps
/// Refresh from becoming a poll of the process array.
/// </summary>
/// <remarks>
/// <para>
/// A single-flight <see cref="StudioSnapshotCache" /> keyed by store and database (D10). Its time to live is
/// <see cref="MinimumAge" />: the Sessions page asks once per <c>HealthInterval</c> and on Refresh, and two
/// visitors - or one visitor clicking twice - within that floor share one read.
/// </para>
/// <para>
/// <b>Authorization comes before this, not inside it</b>, as for the health sweep: a key is the database and
/// nothing else, so the caller resolves the scope - the store policy, for the database as a whole - first, and
/// what a visitor is shown of a snapshot is decided afterwards.
/// </para>
/// </remarks>
internal sealed class SessionActivitySnapshots
{
    /// <summary>The youngest a snapshot is read again.</summary>
    public static readonly TimeSpan MinimumAge = TimeSpan.FromSeconds(10);

    private readonly ISessionActivityReader reader;
    private readonly StudioSnapshotCache cache;
    private int reads;

    public SessionActivitySnapshots(ISessionActivityReader reader, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(reader);

        this.reader = reader;
        cache = new StudioSnapshotCache(timeProvider ?? TimeProvider.System, MinimumAge);
    }

    /// <summary>How many snapshots have actually been read, for a test.</summary>
    internal int ReadCount => Volatile.Read(ref reads);

    /// <summary>The database's snapshot: a recent one, or a new one shared with everybody who asks while it runs.</summary>
    public Task<SessionSnapshot> GetAsync(ResolvedSource resolved, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        string key = resolved.Source.Key + "|" + resolved.Target.Identity;

        return cache.GetAsync(key, token => ReadAsync(resolved, token), cancellationToken);
    }

    /// <summary>
    /// Whether <see cref="GetAsync" /> would be answered without a new read: a snapshot younger than the floor, or one being
    /// read (the diagnostics API's question before it spends a fresh read, API design §3.4).
    /// </summary>
    /// <param name="resolved">The database.</param>
    public bool IsCached(ResolvedSource resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        return cache.Holds(resolved.Source.Key + "|" + resolved.Target.Identity);
    }

    private Task<SessionSnapshot> ReadAsync(ResolvedSource resolved, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref reads);
        return reader.ReadAsync(resolved, cancellationToken);
    }
}

/// <summary>Column readers the session statements share, for the checks and the page alike.</summary>
internal static class SessionReads
{
    /// <summary>A nullable value column.</summary>
    public static T? Value<T>(NpgsqlDataReader reader, int ordinal)
        where T : struct =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);

    /// <summary>A nullable text column.</summary>
    public static string? Text(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    /// <summary>A nullable number of seconds, as a duration never below zero.</summary>
    public static TimeSpan? Seconds(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : TimeSpan.FromSeconds(Math.Max(0d, reader.GetDouble(ordinal)));

    /// <summary>A nullable <c>int4[]</c> of process ids, as a list never <see langword="null" />.</summary>
    public static IReadOnlyList<int> Pids(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? [] : reader.GetFieldValue<int[]>(ordinal);

    /// <summary>
    /// A locked relation's owner, from four columns starting at <paramref name="ordinal" />: its schema, name,
    /// <c>relkind</c> and the part locked - or <see langword="null" /> when the lock is on no relation, or the read
    /// could not resolve one.
    /// </summary>
    public static LockedRelation? Locked(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) || reader.IsDBNull(ordinal + 1)
            ? null
            : new LockedRelation(
                reader.GetString(ordinal),
                reader.GetString(ordinal + 1),
                Text(reader, ordinal + 2) ?? string.Empty,
                LockedRelation.PartOf(Text(reader, ordinal + 3)));

    /// <summary>The visibility columns every session statement starts with.</summary>
    public static SessionVisibility Visibility(NpgsqlDataReader reader) => new(reader.GetBoolean(0), reader.GetInt64(1));

    /// <summary>One row of <see cref="HealthConnectionQueries.PreparedTransactions" />.</summary>
    public static (int MaxPrepared, PreparedRow? Row) Prepared(NpgsqlDataReader reader) => (
        reader.GetInt32(0),
        reader.IsDBNull(1)
            ? null
            : new PreparedRow(
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3),
                TimeSpan.FromSeconds(Math.Max(0d, reader.GetDouble(4))),
                reader.GetString(5)));
}
