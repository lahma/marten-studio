using System.Globalization;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>What F01 reads.</summary>
/// <param name="Snapshot">The monitoring tables, as a login that sees every connection reads them.</param>
/// <param name="Monitoring">Whether the Monitoring page is there to link to.</param>
internal sealed record FirebirdCleanupFacts(FirebirdActivitySnapshot Snapshot, bool Monitoring);

/// <summary>
/// F01: the oldest snapshot is far behind, so the server cannot clean up the row versions written since, and it has stayed so. Either the transaction that holds
/// it has been open for long, or the snapshot itself has not moved for long (<see cref="FirebirdHealthWatch" />): a transaction that commits and keeps its context
/// goes on under a new number with its old snapshot, so its own age says nothing.
/// </summary>
[FirebirdHealthCheck("F01", HealthCostTier.Catalog, "Cleanup held back by an old transaction", Reads = HealthCheckAttributeBase.ReadsActivity)]
internal sealed class CleanupHeldBackCheck : FirebirdHealthCheck<FirebirdCleanupFacts>
{
    /// <summary>
    /// The least transactions cleanup waits behind: the server's default sweep interval, below which the versions that pile up are what it expects to clean up
    /// itself. A database with a larger interval takes that.
    /// </summary>
    internal const long MinimumBehind = 20_000;

    /// <summary>This many times the threshold is worse: the versions read and written past have piled up for long.</summary>
    internal const long WorseFactor = 10;

    /// <inheritdoc />
    public override async Task<FirebirdCleanupFacts> GatherAsync(FirebirdHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        FirebirdActivitySnapshot snapshot = await context.EveryConnectionAsync().ConfigureAwait(false);

        IDatabaseSettings studio = context.Services.GetRequiredService<IDatabaseSettings>();

        return new FirebirdCleanupFacts(snapshot, !studio.ReadOnly && studio.IsConfigured(StudioCapability.ViewDatabaseActivity));
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(FirebirdCleanupFacts facts, FirebirdHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        FirebirdActivitySnapshot snapshot = facts.Snapshot;
        Dictionary<long, FirebirdActivityConnection> connections = snapshot.Connections.ToDictionary(static x => x.Id);

        FirebirdActivityTransaction? holder = FirebirdActivityAnalysis.Holder(snapshot);

        long sweepInterval = snapshot.State?.SweepInterval ?? 0;
        long threshold = Math.Max(MinimumBehind, sweepInterval);
        long waiting = snapshot.Gap.Waiting;
        TimeSpan unchanged = evaluation.Now - FirebirdHealthWatch.SnapshotSince(evaluation.History, snapshot.Gap.OldestSnapshot, evaluation.Now);

        bool openLong = holder is not null && holder.Age > FirebirdActivityAnalysis.LongHeld;
        bool unmoved = unchanged > FirebirdActivityAnalysis.LongHeld;

        if (waiting <= threshold || !(openLong || unmoved))
        {
            return HealthVerdict.Quiet(FirebirdWords.HealthCleanupWaits(waiting, threshold, (int) FirebirdActivityAnalysis.LongHeld.TotalMinutes));
        }

        List<HealthEvidence> evidence =
        [
            new("Oldest snapshot", Number(snapshot.Gap.OldestSnapshot)),
            new("Next transaction", Number(snapshot.Gap.NextTransaction)),
            new("Transactions cleanup waits behind", Number(waiting)),
            new("Threshold", Number(threshold)),
        ];

        if (unmoved)
        {
            evidence.Add(new HealthEvidence("Oldest snapshot unchanged for", Age(unchanged)));
        }

        if (holder is null)
        {
            evidence.Add(new HealthEvidence("Held by", FirebirdActivityAnalysis.HeldByStudio(snapshot) ? FirebirdWords.GapHolderStudio
                : snapshot.MoreTransactions ? FirebirdWords.GapHolderCut
                : "No open transaction the server lists explains it."));
        }
        else
        {
            evidence.Add(new HealthEvidence("Held by connection", Number(holder.ConnectionId), HealthGate.Activity));
            evidence.Add(new HealthEvidence("Open for", Age(holder.Age), HealthGate.Activity));

            if (connections.TryGetValue(holder.ConnectionId, out FirebirdActivityConnection? connection))
            {
                Add("User", connection.User);
                Add("Program", connection.Program);
                Add("Address", connection.Address ?? connection.Host);
            }
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "F01",
            Severity = waiting > threshold * WorseFactor ? HealthSeverity.Critical : HealthSeverity.Warning,
            Title = "An old transaction holds cleanup back",
            WhyItMatters =
                "Firebird keeps every row version that the oldest snapshot still in use could need. While that snapshot stays, the versions written since pile up: "
                + "reads go past them one by one, pages fill, and the database grows until it moves on and something reads the rows again.",
            Evidence = evidence,
            Remedy = HealthRemedy.ForRepair(
                FirebirdHealthQueries.OldTransactions,
                "Commit or roll back in the program that holds it, and give its transactions an end; a commit that retains the transaction keeps its snapshot. As a "
                + "last resort, deleting the connection's row from MON$ATTACHMENTS ends it and rolls its work back."),
            Link = facts.Monitoring ? new HealthLink("Open Monitoring", FirebirdRoutes.Monitoring) : null,
            Reference = FirebirdReferences.Sweep,
        });

        void Add(string label, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                evidence.Add(new HealthEvidence(label, value, HealthGate.Activity));
            }
        }
    }

    private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Age(TimeSpan age) =>
        age < TimeSpan.FromHours(1)
            ? Math.Floor(age.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min"
            : age.TotalHours.ToString("0.#", CultureInfo.InvariantCulture) + " h";
}
