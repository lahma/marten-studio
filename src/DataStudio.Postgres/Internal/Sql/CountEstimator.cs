using Npgsql;
using DataStudio.Database.Services.Database;

using NpgsqlTypes;

namespace DataStudio.Postgres.Internal.Sql;

/// <summary>
/// Counts documents the cheap way first (D8).
/// </summary>
/// <remarks>
/// <para>
/// An exact <c>count(*)</c> on a ten-million-row collection is a sequential scan, and a dashboard that
/// does one per collection per refresh is a denial of service against the database it is meant to help
/// you understand. So the first question is always <c>pg_class.reltuples</c>, which is free.
/// </para>
/// <para>
/// Two cases make the estimate useless and are the reason <see cref="ExactCountThreshold"/> exists.
/// Postgres reports <c>-1</c> for a table that has never been vacuumed or analysed — a freshly seeded
/// collection, which is exactly what a new user is looking at — and an estimate of "about 12" is worse
/// than the truth on a table where the truth costs nothing. Below the threshold the estimator therefore
/// pays for <c>count(*)</c>; above it the estimate stands and says so, and <em>asking</em> for the exact
/// number does not override it — a button that starts a ten-minute sequential scan is the denial of
/// service D8 exists to prevent, whoever pressed it.
/// </para>
/// <para>
/// A table with no estimate at all is settled by <see cref="AboveThresholdSql"/> rather than by counting
/// it: "does this hold more than N rows" is bounded by N, where "how many rows does this hold" is bounded
/// by the table. That probe is what keeps a rail full of freshly bulk-loaded collections from being
/// twenty-five sequential scans.
/// </para>
/// <para>
/// Not partial: the count a Marten document list narrows by tenant and soft delete is the Marten module's, written as
/// extension members (<c>DocumentCountEstimator</c>) because a partial type cannot span the two assemblies.
/// </para>
/// </remarks>
internal sealed class CountEstimator
{
    /// <summary>
    /// The estimate query. <c>to_regclass</c> returns null rather than throwing for a table that is not
    /// there, which is what turns "the table is gone" into <see cref="DocumentCount.Unavailable"/> instead
    /// of an exception on a dashboard tile.
    /// </summary>
    /// <remarks>
    /// Both numbers, because either alone is a trap. <c>reltuples</c> is <c>-1</c> until the first
    /// <c>ANALYZE</c>, and <c>relpages</c> is what is left to go on when it is — see
    /// <see cref="MaxSpeculativePages"/>. It costs nothing to read the second: it is in the same
    /// <c>pg_class</c> row as the first.
    /// </remarks>
    internal const string EstimateSql =
        """
        select c.reltuples::bigint, c.relpages::bigint
        from pg_catalog.pg_class c
        where c.oid = to_regclass(@qualified)
        """;

    /// <summary>
    /// How many 8 KB heap pages a never-analysed table may occupy before a speculative count is declined.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Four thousand and ninety-six pages is thirty-two megabytes, which a sequential scan reads in well
    /// under a second and which no realistic demo or test database exceeds while still having never been
    /// analysed.
    /// </para>
    /// <para>
    /// It guards what <see cref="AboveThresholdSql"/> cannot see. <see cref="ExactCountThreshold"/> is a
    /// number of rows, and a collection of very large documents can be several gigabytes of heap while
    /// holding far fewer rows than the threshold — so the probe would say "small enough" and the
    /// <c>count(*)</c> behind it would read the lot. <c>relpages</c> costs nothing to consult: it is in
    /// the same <c>pg_class</c> row the estimate already came from.
    /// </para>
    /// <para>
    /// It is a guard against a large number and never evidence of a small one: <c>relpages</c> is also
    /// <c>0</c> on a table nobody has vacuumed, which is the same table this branch is about. Where it
    /// says nothing, the probe decides.
    /// </para>
    /// </remarks>
    internal const long MaxSpeculativePages = 4_096;

    /// <summary>
    /// The probe that answers "does this table hold more than <see cref="ExactCountThreshold"/> rows?"
    /// without counting them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>offset @threshold limit 1</c> stops as soon as it has thrown away that many rows, so the work is
    /// bounded by <c>min(threshold, table)</c>: on a collection of ten million rows this reads a hundred
    /// thousand and stops, where the <c>count(*)</c> it is standing in front of would read all ten
    /// million. That is the whole point — the question the threshold asks is cheap to answer even when the
    /// answer it is protecting is not.
    /// </para>
    /// <para>
    /// <b>The bound is the threshold or the table, whichever is smaller — which is not the same as "the
    /// threshold".</b> A table holding fewer rows than the threshold is read in full, because reading it
    /// in full is the only way to find out that it does not have enough rows. On a collection of few rows
    /// and a very large heap that is a whole sequential scan, and then the <c>count(*)</c> behind it is a
    /// second one. <see cref="MaxSpeculativePages"/> is what declines that case before the probe is asked,
    /// and every caller that would count speculatively consults it first.
    /// </para>
    /// <para>
    /// Deliberately whole-table, with no tenant and no soft-delete predicate. The threshold is compared
    /// against <c>reltuples</c>, which describes the whole table and nothing narrower, so the probe has to
    /// ask the same question or the two disagree about which collection is "big". A predicated probe would
    /// also lose the bound: finding a hundred thousand rows of one rare tenant can mean scanning the whole
    /// table, which is the cost this exists to avoid paying.
    /// </para>
    /// </remarks>
    internal static string AboveThresholdSql(string schema, string table) =>
        "select 1 from " + SqlIdentifier.Qualify(schema, table) + " offset @threshold limit 1";

    /// <summary>
    /// Rows above which an exact count is declined. Wired from the studio's <c>ExactCountThreshold</c> option
    /// by every caller in the studio.
    /// </summary>
    public long ExactCountThreshold { get; init; } = 10_000;

    /// <summary>How long either query may take. An exact count runs under this and nothing longer.</summary>
    public int CommandTimeoutSeconds { get; init; } = 30;

    /// <summary>
    /// Whether an exact <c>count(*)</c> of this table may run, given the cheap answer already in hand.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One rule, used by all three places that would otherwise each have their own: the rail's automatic
    /// upgrade for a never-analysed table, the list header, and the "=" button. An estimate above the
    /// threshold declines without touching the table at all; an estimate that does not exist — Postgres
    /// reports <c>reltuples = -1</c> until the first <c>ANALYZE</c>, which is every freshly bulk-loaded
    /// collection — is settled by <see cref="AboveThresholdSql"/> instead, because "no estimate" must not
    /// mean "scan it and find out".
    /// </para>
    /// <para>
    /// A threshold of zero therefore declines everything except an empty table, and that is the honest
    /// reading of the option rather than an edge case to special-case.
    /// </para>
    /// </remarks>
    /// <param name="connection">An open connection.</param>
    /// <param name="schema">The table's schema.</param>
    /// <param name="table">The table.</param>
    /// <param name="estimate">What <see cref="EstimateAsync"/> said.</param>
    /// <param name="cancellationToken">The usual.</param>
    public async Task<bool> MayCountExactlyAsync(
        NpgsqlConnection connection,
        string schema,
        string table,
        DocumentCount estimate,
        CancellationToken cancellationToken = default)
    {
        if (estimate.IsUnknown)
        {
            return !await IsAboveThresholdAsync(connection, schema, table, cancellationToken).ConfigureAwait(false);
        }

        // A table that could not be reached at all is not counted either; there is nothing to count.
        return !estimate.IsUnavailable && estimate.Value <= ExactCountThreshold;
    }

    /// <summary>Whether the table holds more than <see cref="ExactCountThreshold"/> rows.</summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="schema">The table's schema.</param>
    /// <param name="table">The table.</param>
    /// <param name="cancellationToken">The usual.</param>
    public async Task<bool> IsAboveThresholdAsync(
        NpgsqlConnection connection,
        string schema,
        string table,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using var command = new NpgsqlCommand(AboveThresholdSql(schema, table), connection)
        {
            CommandTimeout = CommandTimeoutSeconds,
        };

        command.Parameters.Add(new NpgsqlParameter("threshold", NpgsqlDbType.Bigint)
        {
            Value = Math.Max(ExactCountThreshold, 0),
        });

        // A row came back, so there is a row at position threshold + 1: more than the threshold allows.
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not (null or DBNull);
    }

    /// <summary>The <c>reltuples</c> estimate alone.</summary>
    public async Task<DocumentCount> EstimateAsync(
        NpgsqlConnection connection,
        string schema,
        string table,
        CancellationToken cancellationToken = default) =>
        (await EstimateWithPagesAsync(connection, schema, table, cancellationToken).ConfigureAwait(false)).Count;

    /// <summary>
    /// The <c>reltuples</c> estimate and the <c>relpages</c> it was read beside, in one round trip.
    /// </summary>
    /// <remarks>
    /// The pages are only ever interesting when the count is <see cref="DocumentCount.Unknown"/>: they are
    /// what <see cref="MaxSpeculativePages"/> is compared against, so that a caller about to pay for a
    /// speculative <c>count(*)</c> can decline a table whose heap is already enormous. They cost nothing —
    /// both numbers live in the same <c>pg_class</c> row.
    /// </remarks>
    /// <param name="connection">An open connection.</param>
    /// <param name="schema">The table's schema.</param>
    /// <param name="table">The table.</param>
    /// <param name="cancellationToken">The usual.</param>
    /// <returns>The estimate, and how many 8 KB pages the heap occupied when it was last measured.</returns>
    public async Task<(DocumentCount Count, long Pages)> EstimateWithPagesAsync(
        NpgsqlConnection connection,
        string schema,
        string table,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using var command = new NpgsqlCommand(EstimateSql, connection) { CommandTimeout = CommandTimeoutSeconds };

        command.Parameters.Add(new NpgsqlParameter("qualified", NpgsqlDbType.Text)
        {
            Value = SqlIdentifier.Qualify(schema, table),
        });

        await using NpgsqlDataReader reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return (DocumentCount.Unavailable, 0);
        }

        var rows = reader.IsDBNull(0) ? -1L : reader.GetInt64(0);
        var pages = reader.IsDBNull(1) ? 0L : reader.GetInt64(1);

        // -1 is Postgres for "never analysed", not for "minus one row" and not for "empty". Reporting it as
        // an estimate of zero is the studio saying "~0 documents" about a collection it has not looked at.
        return (rows < 0 ? DocumentCount.Unknown : DocumentCount.Estimate(rows), pages);
    }

    /// <summary>Why a never-analysed table with a big heap gets no number at all.</summary>
    /// <remarks>
    /// One sentence rather than one per caller: the rail, the list header and the Overview's event tiles
    /// all decline the same case on the same evidence, and three hand-written versions of this would
    /// drift. It says <c>ANALYZE</c> because that is the thing a person can do about it.
    /// </remarks>
    internal const string LargeHeapNote =
        "Estimate only: Postgres has never analysed this collection, and its table is already too large " +
        "for the studio to count it speculatively. Ask for the exact count, or run ANALYZE.";

    /// <summary>
    /// The cheap answer, upgraded to an exact whole-table <c>count(*)</c> only when both bounds allow it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For a table the studio has no document description for — the event store's own
    /// <c>mt_events</c> and <c>mt_streams</c>, or a relation in the database browser — where "whole table" is the
    /// only question there is. A caller that has a scope to narrow by wants the scoped <c>CountExactAsync</c>
    /// overload the Marten module adds for a document table instead, because a count under a list that shows fewer
    /// rows than it is a count of a different question.
    /// </para>
    /// <para>
    /// An estimate is the answer whenever there is one (D8). Only a table Postgres has never analysed is
    /// worth paying anything for, and then only when <see cref="MaxSpeculativePages"/> says the heap is
    /// small and <see cref="AboveThresholdSql"/> says the row count is: a freshly seeded store is exactly
    /// the one whose tiles would otherwise read "unknown" until autovacuum first runs.
    /// </para>
    /// </remarks>
    /// <param name="connection">An open connection.</param>
    /// <param name="schema">The table's schema.</param>
    /// <param name="table">The table.</param>
    /// <param name="exactCountOption">The caller's option that sets the threshold, as its registration spells it, for the sentence of a declined count.</param>
    /// <param name="cancellationToken">The usual.</param>
    public async Task<DocumentCount> EstimateOrCountAsync(
        NpgsqlConnection connection,
        string schema,
        string table,
        string exactCountOption,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(exactCountOption);

        (DocumentCount estimate, var pages) = await EstimateWithPagesAsync(connection, schema, table, cancellationToken)
            .ConfigureAwait(false);

        if (!estimate.IsUnknown)
        {
            return estimate;
        }

        if (pages > MaxSpeculativePages)
        {
            return DocumentCount.RefusedExact(DocumentCount.Unknown, 0, LargeHeapNote);
        }

        return await MayCountExactlyAsync(connection, schema, table, estimate, cancellationToken).ConfigureAwait(false)
            ? await CountExactAsync(connection, schema, table, cancellationToken).ConfigureAwait(false)
            : DocumentCount.RefusedExact(DocumentCount.Unknown, ExactCountThreshold, DocumentCount.RefusedAboveNote(ExactCountThreshold, exactCountOption));
    }

    /// <summary>The whole table's exact <c>count(*)</c>, for a table that has no scope to narrow by.</summary>
    /// <remarks>
    /// The event store's tables are the only ones that reach this: they carry no <c>tenant_id</c> and no
    /// <c>mt_deleted</c>, so there is nothing for the scoped overload to add and no
    /// document description to describe them with.
    /// </remarks>
    /// <param name="connection">An open connection.</param>
    /// <param name="schema">The table's schema.</param>
    /// <param name="table">The table.</param>
    /// <param name="cancellationToken">The usual.</param>
    public async Task<DocumentCount> CountExactAsync(
        NpgsqlConnection connection,
        string schema,
        string table,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using var command = new NpgsqlCommand(
            "select count(*) from " + SqlIdentifier.Qualify(schema, table),
            connection)
        {
            CommandTimeout = CommandTimeoutSeconds,
        };

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);

        return result is null or DBNull
            ? DocumentCount.Unavailable
            : DocumentCount.Exact(Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture));
    }
}
