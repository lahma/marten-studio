using Microsoft.Extensions.Options;

using Marten.Storage;

using Npgsql;

using DataStudio.Marten.Internal.Sql;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Query;

namespace DataStudio.Marten.Services.Query;

/// <summary>
/// The Marten module's <see cref="IPlanInsightContributor" /> (1.0-P3C): P26 to P28, judged against the document tables the store in the
/// visitor's scope declares (<see cref="MartenPlanInsights" />).
/// </summary>
/// <remarks>
/// <para>
/// <b>The store is learned the way any scope is.</b> The scope on screen goes through <see cref="StudioScopeResolver" />, whose
/// order is authorization first, so a store the visitor may not have answers as one that does not exist - and then the insights
/// are simply not judged, with no word about the store. It is asked for the database as a whole (<c>TenantId = null</c>): what a
/// store declares is the Configuration page's information, not one tenant's.
/// </para>
/// <para>
/// <b>What the store declares is read from the options and the mappings</b>, touching nothing that ensures storage (hard rule 14):
/// <see cref="MartenPlanTables" />. A plan that reads no table named like a Marten document table is not even resolved.
/// </para>
/// <para>
/// <b>One catalog read, for a plan this studio planned itself, and only then.</b> A plain plan the view says was planned here
/// (<see cref="PlanInsightContext.PlannedHere" />: Query's Mode A and LINQ mode, the console's Explain, the Statements drill-in,
/// What if?) whose sequential scans P26 would judge and the facts do not cover has the <c>reltuples</c> row estimate of those
/// document tables read (<see cref="PlanTableEstimateQueries" />): one statement over <c>pg_namespace</c> and <c>pg_class</c> on the
/// Documents page's read connection, which locks nothing it names, under a five-second bound. It opens no Marten session, runs no LINQ
/// and makes no storage-ensuring call (hard rules 14 and 15), and it is not audited, as the Collections rail's estimates are not. The
/// scope was asked with <c>TenantId = null</c>, so a visitor who may see the database as a whole is told nothing the Collections rail
/// does not show already. A failed read loses only the estimates: the tables stay, and P26 says it had no estimate. A pasted plan, an
/// analyzed plan and a plan the facts cover read nothing.
/// </para>
/// </remarks>
internal sealed class MartenPlanInsightContributor : IPlanInsightContributor
{
    private readonly StudioScopeResolver resolver;
    private readonly IOptions<MartenOptions> options;

    public MartenPlanInsightContributor(StudioScopeResolver resolver, IOptions<MartenOptions> options)
    {
        this.resolver = resolver;
        this.options = options;
    }

    /// <inheritdoc />
    public IReadOnlyList<PlanInsightInfo> Insights => MartenPlanInsights.All;

    /// <inheritdoc />
    public async ValueTask<PlanContribution> ContributeAsync(QueryPlan plan, PlanInsightContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);

        if (!MartenPlanInsights.ReadsDocumentTables(plan))
        {
            return PlanContribution.None;
        }

        IReadOnlyList<MartenPlanTable>? tables = null;
        IReadOnlyList<MartenTableEstimate>? estimates = null;

        if (context.Scope is { } scope)
        {
            try
            {
                ResolvedScope resolved = await resolver.ResolveAsync(scope with { TenantId = null }, capability: null, cancellationToken).ConfigureAwait(false);
                tables = MartenPlanTables.Read(resolved.Store, options.Value.IsDocumentTypeVisible);

                if (context.PlannedHere && !plan.Analyzed && MartenPlanInsights.EstimatesWanted(plan, context.Facts, tables) is { Count: > 0 } wanted)
                {
                    estimates = await ReadEstimatesAsync(resolved, wanted, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Refused, not found, will not build, or a mapping that will not read: the insights are not judged, and say no more.
                tables = null;
            }
        }

        return MartenPlanInsights.Evaluate(plan, context.Facts, tables, estimates);
    }

    /// <summary>The row estimates of <paramref name="wanted" />, or <see langword="null" /> when the read fails: only the estimates are lost.</summary>
    private static async Task<IReadOnlyList<MartenTableEstimate>?> ReadEstimatesAsync(ResolvedScope resolved, IReadOnlyList<MartenPlanTable> wanted, CancellationToken cancellationToken)
    {
        try
        {
            await using NpgsqlConnection connection = MartenSourceDatabase.CreateConnection(resolved.Database, ConnectionUsage.Read);
            await connection.OpenStudioAsync(cancellationToken).ConfigureAwait(false);

            return await PlanTableEstimateQueries.ReadAsync(connection, [.. wanted.Select(static x => (x.Schema, x.Table))], cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
