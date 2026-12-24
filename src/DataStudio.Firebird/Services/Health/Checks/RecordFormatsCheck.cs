using System.Globalization;

using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>F03: a table that has been altered so often that few of the 255 record formats a table may have are left.</summary>
[FirebirdHealthCheck("F03", HealthCostTier.Catalog, "Table near the limit of 255 record formats")]
internal sealed class RecordFormatsCheck : FirebirdHealthCheck<IReadOnlyList<FirebirdRecordFormatRow>>
{
    /// <summary>The limit of Firebird's: the 256th change of a table is refused.</summary>
    internal const int Limit = 255;

    /// <summary>Where a few releases of migrations still fit under the limit, and there is time to plan the backup and restore that starts it again.</summary>
    internal const int WarningFormat = 200;

    /// <summary>Where one busy migration can use up what is left.</summary>
    internal const int CriticalFormat = 240;

    /// <inheritdoc />
    public override Task<IReadOnlyList<FirebirdRecordFormatRow>> GatherAsync(FirebirdHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.ReadAsync<IReadOnlyList<FirebirdRecordFormatRow>>(
            static async (session, token) => await FirebirdHealthQueries.ReadRecordFormatsAsync(session, WarningFormat, token).ConfigureAwait(false),
            cancellationToken);
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(IReadOnlyList<FirebirdRecordFormatRow> facts, FirebirdHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        return new HealthVerdict(
        [
            .. facts.Where(static x => x.Format >= WarningFormat).Select(static table => new HealthFinding
            {
                Code = "F03",
                Severity = table.Format >= CriticalFormat ? HealthSeverity.Critical : HealthSeverity.Warning,
                Title = "Table " + table.Table + " is near its limit of record formats",
                WhyItMatters =
                    "Every ALTER TABLE that changes a table's columns makes a new record format, and a table has at most 255. At the limit Firebird refuses the "
                    + "next change, so a deployment that alters the table fails, until the database is backed up and restored.",
                Subject = table.Table,
                Link = FirebirdHealthLinks.Table(table.Table),
                Evidence =
                [
                    new HealthEvidence("Table", table.Table),
                    new HealthEvidence(
                        "Record formats used", table.Format.ToString(CultureInfo.InvariantCulture) + " of " + Limit.ToString(CultureInfo.InvariantCulture)),
                ],
                Remedy = HealthRemedy.ForRepair(
                    "gbak -backup <database> <backup file>\ngbak -create <backup file> <new database>",
                    "Stop the application before the backup: what is written after the backup starts is not in it. Then back up, restore it under a new name, check the "
                    + "new database and point the application at it. Every table starts again at one format."),
                Reference = FirebirdReferences.RecordFormats,
            }),
        ], null);
    }
}
