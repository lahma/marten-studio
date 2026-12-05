using DataStudio.Marten.Internal.Sql;
using DataStudio.Postgres.Services.Health;

using Npgsql;

namespace DataStudio.Marten.Services.Health.Checks;

/// <summary>Reads the high-water mark's facts through the health sweep's SQL: the half of the kit's <see cref="HighWaterReading" /> only the Postgres engine can answer.</summary>
internal static class MartenHighWaterReading
{
    extension(HighWaterReading)
    {
        /// <summary>
        /// Reads it - once per sweep, whichever daemon check asks first, so D01, D02 and D03 judge one snapshot. The shape must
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
}
