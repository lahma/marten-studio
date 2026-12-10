using Npgsql;

namespace DataStudio.Postgres.Internal.Sql;

/// <summary>
/// The health runner's preamble: what each health statement's read-only transaction pins for itself before the statement
/// runs (<c>HealthCheckContext</c>) - <c>search_path</c>, <c>DateStyle</c> and <c>jit</c> - in one round trip and with no parameter at all.
/// </summary>
/// <remarks>
/// <para>
/// <b><c>search_path</c> is pinned to <c>pg_catalog</c></b>, as every catalog read pins it
/// (<see cref="DatabaseCatalogQueries.PinSearchPathSql" />), so every name Postgres deparses comes back qualified.
/// </para>
/// <para>
/// <b><c>DateStyle</c> is pinned to <c>ISO</c></b> (INT-W1), so a date or a time Postgres writes as text is written in ISO
/// whatever the server, the database or the role defaults to. T20 needs it: it reads each range partition's bounds as the
/// text <c>pg_get_expr(relpartbound, 0)</c> deparses in the session's style, and <see cref="PartitionBoundText" /> reads a
/// time bound only in ISO, because under <c>SQL</c>, <c>Postgres</c> or <c>German</c> a <c>timestamptz</c> bound carries a zone
/// abbreviation rather than an offset. Only the output style is set: the field order (<c>MDY</c>, <c>DMY</c>) stays the
/// session's, and no health statement reads a date from text. Nothing else a sweep reads depends on it - every other date or
/// time comes back as a typed value, which <c>DateStyle</c> does not touch, and no settings read asks for <c>DateStyle</c>
/// (<c>ServerSettingsCatalog</c>) - so the pin changes T20's input and nothing else.
/// </para>
/// <para>
/// <b><c>jit</c> is pinned to <c>off</c></b> (JIT-1). The big catalog statements' cost estimates (about 660,000 on a database
/// with 2,000 partitions) are far above <c>jit_above_cost</c>, so a server with JIT available - stock since PostgreSQL 12, and the
/// official image and the PGDG packages ship <c>llvmjit</c> - compiled them to machine code on every sweep: measured on 18.7
/// with 2,000 partitions and 300 tables, the index read took 1.6 to 3.9 s with JIT and 0.17 to 0.3 s without, the table read 3.9
/// to 7.4 s against 0.3 to 0.9 s, about 90% of it LLVM compilation. It changes no result, only how the server executes the
/// studio's own reads. Where JIT is not available the setting is harmless. <b>The pin is conditional</b> (REVIEW-JIT-1): it is
/// set only where the session's <c>jit</c> is <c>on</c>, because a <c>set_config</c> that changes nothing would still turn
/// <c>pg_settings.source</c> to <c>session</c> and hide where a server's <c>off</c> came from - <c>configuration file</c> after
/// <c>ALTER SYSTEM SET jit = off</c>, say - from the Server page. Where it is already <c>off</c> nothing is set, and a read of
/// the setting is the real one. Where it is set, a read that reports <c>jit</c> to a visitor must not read it inside this
/// transaction: <c>setting</c> and <c>current_setting</c> answer <c>off</c> there, so such a read takes <c>reset_val</c>
/// (<see cref="ServerPostureQueries.StudioSetSettings" />, which tells the two cases apart by <c>source = 'session'</c>).
/// </para>
/// <para>
/// All of them are local to the transaction, which the read-only session always rolls back, so nothing outlives the statement on the
/// pooled connection. The SQL console and the Plan page, which run a visitor's own statement, never run this preamble: their
/// <c>EXPLAIN</c> shows the server's real JIT behaviour.
/// </para>
/// </remarks>
internal static class HealthSessionQueries
{
    /// <summary>
    /// Pins <c>search_path</c> to <c>pg_catalog</c>, <c>DateStyle</c> to ISO and, where it is <c>on</c>, <c>jit</c> to <c>off</c> for the
    /// rest of the transaction. A constant.
    /// </summary>
    internal const string PinSessionSql =
        """
        select pg_catalog.set_config('search_path', 'pg_catalog', true),
               pg_catalog.set_config('datestyle', 'ISO', true),
               case when pg_catalog.current_setting('jit') = 'on' then pg_catalog.set_config('jit', 'off', true) end
        """;

    /// <summary>Runs <see cref="PinSessionSql" />. Run first in every health statement's transaction.</summary>
    /// <param name="connection">The open connection.</param>
    /// <param name="transaction">The read-only transaction.</param>
    /// <param name="commandTimeoutSeconds">The client-side timeout.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    public static async Task PinSessionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int commandTimeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using NpgsqlCommand command = new(PinSessionSql, connection, transaction) { CommandTimeout = commandTimeoutSeconds };
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
