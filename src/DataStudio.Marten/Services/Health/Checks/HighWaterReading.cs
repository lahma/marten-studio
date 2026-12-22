using DataStudio.Marten.Internal.Sql;
using DataStudio.Postgres.Services.Health;

using Npgsql;

namespace DataStudio.Marten.Services.Health.Checks;

/// <summary>The high-water reading: one snapshot of the mark, its bookkeeping and the sequence.</summary>
/// <param name="ServerNow">The server's <c>transaction_timestamp()</c> - every age below is measured against it.</param>
/// <param name="HighestSequence">The sequence's handed-out ceiling (0 for a sequence nothing drew from).</param>
/// <param name="Mark">The store-global high-water mark, or <see langword="null" /> before the daemon ever wrote one.</param>
/// <param name="MarkUpdated">The mark row's <c>last_updated</c>.</param>
/// <param name="StuckMark">The stuck-gap row's mark.</param>
/// <param name="StuckSince">When the daemon first saw that mark pinned.</param>
/// <param name="FenceMark">The allocation fence's sequence.</param>
/// <param name="FenceUpdated">When the fence was last restamped - while caught up, every high-water poll.</param>
/// <param name="LatestWrite">The newest <c>last_updated</c> of any progression row.</param>
/// <param name="NextCommitted">The first committed sequence above the mark, or <see langword="null" /> for none.</param>
internal sealed record HighWaterReading(
    DateTimeOffset ServerNow,
    long HighestSequence,
    long? Mark,
    DateTimeOffset? MarkUpdated,
    long? StuckMark,
    DateTimeOffset? StuckSince,
    long? FenceMark,
    DateTimeOffset? FenceUpdated,
    DateTimeOffset? LatestWrite,
    long? NextCommitted)
{
    /// <summary>
    /// The highest number the sequence has handed out, as Marten itself reads it (#5091's <c>AllocatedSequenceHigh</c>):
    /// <c>last_value</c> once called, <c>last_value - 1</c> before - so a sequence restarted at <c>n</c> reads
    /// <c>n - 1</c>, and the next append takes <c>AllocatedHigh + 1</c>. <see langword="null" /> for a reading that
    /// predates it. D09's.
    /// </summary>
    public long? AllocatedHigh { get; init; }

    /// <summary>
    /// The highest committed <c>seq_id</c> in <c>mt_events</c>, or <see langword="null" /> for an empty table (or a reading
    /// that predates it). D09's.
    /// </summary>
    public long? HighestCommitted { get; init; }

    /// <summary>
    /// The sequence's raw <c>last_value</c> - Marten's <c>HighestSequence</c>, which <c>TryCorrectProgressInDatabaseAsync</c>
    /// compares the mark with and moves progression to - or <see langword="null" /> for a reading that predates it. D09's.
    /// </summary>
    public long? SequenceLastValue { get; init; }

    /// <summary>
    /// Whether the stuck-gap row describes the mark as it is now. Marten upserts it only when the mark differs and
    /// never deletes it (V9.39.0, V9.50.2), so a row whose mark is behind the mark's own row is an old pin, long gone.
    /// </summary>
    public bool StuckRowIsCurrent => Mark is { } mark && StuckMark == mark && StuckSince is not null;

    /// <summary>
    /// Whether the numbers just above the mark were handed out and are not committed: the next committed event is
    /// further on, or there is none and the sequence has handed out more.
    /// </summary>
    public bool GapAboveMark => Mark is { } mark
        && HighestSequence > mark
        && (NextCommitted is null || NextCommitted > mark + 1);

    /// <summary>
    /// The mark is pinned behind a gap, as Marten itself recorded it - whether or not anything committed waits above
    /// it. What D02 stands down on and what the Explain asks about; D01 asks the narrower
    /// <see cref="IsHoldingCommittedEvents" />.
    /// </summary>
    public bool IsPinnedBehindGap => StuckRowIsCurrent && GapAboveMark;

    /// <summary>
    /// The pin is holding something back: a committed event is waiting above the gap. With nothing committed above it,
    /// the numbers are handed out and not committed - a long append on an idle store, a rolled-back append, a tail gap
    /// Marten's legacy skipping never skips - and nothing is late because of it. Marten records that pin too
    /// (<c>GapDetector</c> returns the mark itself and <c>trackStuckGap</c> upserts <c>HighWaterStuckGap</c>, V9.39.0
    /// and V9.50.2), so the stuck-gap row alone is not a delay.
    /// </summary>
    public bool IsHoldingCommittedEvents => IsPinnedBehindGap && NextCommitted is not null;

    /// <summary>How long the mark has been pinned, in server time, when it is.</summary>
    public TimeSpan? PinnedFor => IsPinnedBehindGap && StuckSince is { } since ? ServerNow - since : null;

    /// <summary>The gap's range: from just above the mark to just below the next committed event (or the ceiling).</summary>
    public (long From, long To)? GapRange => IsPinnedBehindGap && Mark is { } mark
        ? (mark + 1, NextCommitted is { } next ? next - 1 : HighestSequence)
        : null;

    /// <summary>How long ago anything at all was written to the progression table, in server time.</summary>
    public TimeSpan? SinceLatestWrite => LatestWrite is { } latest ? ServerNow - latest : null;

    /// <summary>How long ago the mark's row was written.</summary>
    public TimeSpan? SinceMarkUpdated => MarkUpdated is { } updated ? ServerNow - updated : null;

    /// <summary>
    /// Reads it - once per sweep, whichever daemon check asks first, so D01, D02 and D09 judge one snapshot. The shape must
    /// have <see cref="EventStoreRelations.HasHighWater" />.
    /// </summary>
    public static Task<HighWaterReading> ReadAsync(HealthCheckContext context, string eventSchema, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        return context.Shared("daemon.high-water:" + eventSchema, async token =>
        {
            IReadOnlyList<HighWaterReading> rows = await context.Sql.QueryAsync(
                    HealthDaemonQueries.HighWater(eventSchema),
                    static reader => new HighWaterReading(
                        reader.GetFieldValue<DateTimeOffset>(0),
                        reader.IsDBNull(1) ? 0 : reader.GetInt64(1),
                        NullableLong(reader, 2),
                        NullableTime(reader, 3),
                        NullableLong(reader, 4),
                        NullableTime(reader, 5),
                        NullableLong(reader, 6),
                        NullableTime(reader, 7),
                        NullableTime(reader, 8),
                        NullableLong(reader, 9))
                    {
                        AllocatedHigh = NullableLong(reader, 10),
                        HighestCommitted = NullableLong(reader, 11),
                        SequenceLastValue = NullableLong(reader, 12),
                    },
                    token)
                .ConfigureAwait(false);

            return rows.Count == 1
                ? rows[0]
                : throw new InvalidOperationException(
                    "The high-water statement returns exactly one row; it returned "
                    + rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        });
    }

    internal static long? NullableLong(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    internal static DateTimeOffset? NullableTime(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);
}
