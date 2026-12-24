using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>F11: a trigger of the application that is switched off, whose work is silently not done.</summary>
[FirebirdHealthCheck("F11", HealthCostTier.Catalog, "Disabled trigger")]
internal sealed class DisabledTriggerCheck : FirebirdHealthCheck<IReadOnlyList<FirebirdDisabledTriggerRow>>
{
    /// <inheritdoc />
    public override Task<IReadOnlyList<FirebirdDisabledTriggerRow>> GatherAsync(FirebirdHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.ReadAsync<IReadOnlyList<FirebirdDisabledTriggerRow>>(
            static async (session, token) => await FirebirdHealthQueries.ReadDisabledTriggersAsync(session, token).ConfigureAwait(false),
            cancellationToken);
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(IReadOnlyList<FirebirdDisabledTriggerRow> facts, FirebirdHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        return new HealthVerdict(
        [
            .. facts.Select(static trigger => new HealthFinding
            {
                Code = "F11",
                Severity = HealthSeverity.Info,
                Title = "Trigger " + trigger.Name + " is switched off",
                WhyItMatters =
                    "An inactive trigger never runs: what it kept up to date, checked or numbered is silently left undone, and rows written meanwhile stay that way "
                    + "when it is switched on again.",
                Subject = trigger.Name,
                Link = trigger.Table is { } table ? FirebirdHealthLinks.Table(table, DatabaseObjectTab.Triggers) : FirebirdHealthLinks.Trigger(trigger.Name),
                Evidence =
                [
                    new HealthEvidence("Trigger", trigger.Name),
                    new HealthEvidence("Of", trigger.Table ?? "the database"),
                ],
                Remedy = FirebirdHealthQueries.ActivateTrigger(trigger.Name) is { } sql
                    ? HealthRemedy.ForMigration(sql, "Check what it would have done to the rows written while it was off. Drop it instead where nothing wants it.")
                    : null,
                Reference = FirebirdReferences.AlterTrigger,
            }),
        ], null);
    }
}
