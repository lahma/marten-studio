using DataStudio.Database.Services.Health;
using DataStudio.Marten.Internal.Sql;
using DataStudio.Marten.Services.Projections;
using DataStudio.Postgres.Services.Health;

namespace DataStudio.Marten.Services.Health.Checks;

/// <summary>One projection's parked identities, as D11 read them.</summary>
/// <param name="Projection">The projection's name (<c>mt_parked_identities.projection_name</c>).</param>
/// <param name="Count">How many identities it has parked, over every tenant.</param>
/// <param name="Oldest">When the oldest of them was parked, in server time.</param>
internal sealed record ParkedProjectionFact(string Projection, long Count, DateTimeOffset? Oldest);

/// <summary>What D11 read.</summary>
/// <param name="Projections">Each projection with at least one identity parked, by name; empty where the table is not there.</param>
internal sealed record ParkedIdentitiesFacts(IReadOnlyList<ParkedProjectionFact> Projections)
{
    /// <summary>What each projection writes, so a finding naming one carries its types (and is dropped if one is hidden).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Type>> PublishedTypes { get; init; } =
        new Dictionary<string, IReadOnlyList<Type>>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// D11: a projection has parked identities - it runs on, and some of its streams are no longer projected.
/// </summary>
/// <remarks>
/// <para>
/// <b>Marten 10 parks rather than skips or pauses</b> (<c>Projections.Errors.ApplyErrors</c> and <c>SerializationErrors</c> are <c>Park</c> by default): the failing identity is
/// recorded in <c>mt_parked_identities</c> and the projection keeps running, so the projection reads as healthy while whatever it builds for that identity goes stale. D05 sees a
/// shard that failed or paused, not this. A warning for each projection that has any, with the count and when the oldest was parked.
/// </para>
/// <para>
/// <b>Counted in the database:</b> every tenant's, for each projection's current version only (an older version's leftover rows are not that projection's), because the sweep is the database's and not a visitor's. The list the finding links to is the visitor's own scope. Read raw, from
/// the table the shared catalog read found (<see cref="EventStoreRelations.ParkedIdentities" />); under a database that has no such table (migrated before Marten 10, with no migration since)
/// it finds nothing and says nothing, and the studio never creates it (hard rule 14). Read only: nothing here replays or discards an identity.
/// </para>
/// </remarks>
[HealthCheck("D11", HealthArea.Daemon, HealthCostTier.Catalog, "Identities parked")]
internal sealed class ParkedIdentitiesCheck : HealthCheck<ParkedIdentitiesFacts>
{
    /// <summary>The parked identities page, where the list is.</summary>
    internal static string ParkedRoute => EventLinks.ParkedIdentitiesRoute;

    /// <inheritdoc />
    public override async Task<ParkedIdentitiesFacts> GatherAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        EventStoreRelations shape = await EventHealth.ShapeAsync(context, cancellationToken).ConfigureAwait(false);

        IReadOnlyDictionary<string, IReadOnlyList<Type>> published = DaemonCheckConfiguration.PublishedTypesOf(context.Store);

        if (shape.ParkedIdentities is null)
        {
            // An expected state, not a fault: nothing is parked in a table that is not there.
            return new ParkedIdentitiesFacts([]) { PublishedTypes = published };
        }

        IReadOnlyList<ParkedProjectionFact> rows = await context.Sql
            .QueryAsync(
                HealthDaemonQueries.ParkedByProjection(shape.Schema, ParkedIdentityDataService.CurrentVersionsOf(context.Store)),
                static reader => new ParkedProjectionFact(
                    reader.GetString(0),
                    reader.GetInt64(1),
                    reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2)),
                cancellationToken)
            .ConfigureAwait(false);

        return new ParkedIdentitiesFacts(rows) { PublishedTypes = published };
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(ParkedIdentitiesFacts facts, HealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(evaluation);

        if (facts.Projections.Count == 0)
        {
            return HealthVerdict.Quiet("No projection has an identity parked.");
        }

        List<HealthFinding> findings = [];

        foreach (ParkedProjectionFact fact in facts.Projections.OrderBy(static x => x.Projection, StringComparer.Ordinal))
        {
            List<HealthEvidence> evidence = [new("Parked now", DaemonCheckConfiguration.Number(fact.Count))];

            if (fact.Oldest is { } oldest)
            {
                evidence.Add(new HealthEvidence("Oldest parked", EventHealth.Time(oldest)));
            }

            findings.Add(new HealthFinding
            {
                Code = "D11",
                Severity = HealthSeverity.Warning,
                Subject = fact.Projection,
                Title = DaemonCheckConfiguration.Number(fact.Count) + (fact.Count == 1 ? " identity" : " identities") + " parked for " + fact.Projection,
                WhyItMatters =
                    "Marten 10 parks an identity an async projection failed on and keeps the projection running, so " + fact.Projection + " reads as healthy while whatever it builds for "
                    + "each parked identity - a stream's aggregate, a slice's document - stops being updated. Marten retries a parked identity as the store is configured to; "
                    + "until it is replayed or discarded the identity is stale. The parked identities page lists each with its exception.",
                Evidence = evidence,
                Link = new HealthLink(
                    "Open its parked identities",
                    ParkedRoute,
                    [new KeyValuePair<string, string?>("projection", fact.Projection)]),
                Caveat =
                    "Counted across every tenant of this database; the page lists the tenant the scope names. This check reads mt_parked_identities and changes nothing: "
                    + "replaying or discarding an identity is Marten's.",
                Remedy = null,
                DocumentTypes = [.. facts.PublishedTypes.GetValueOrDefault(fact.Projection) ?? []],
            });
        }

        return new HealthVerdict(findings);
    }
}
