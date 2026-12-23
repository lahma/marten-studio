using DataStudio.Database.Services.Health;

namespace DataStudio.Postgres.Services.Health;

/// <summary>
/// The static metadata of one health check, on the check's own class - which is all it takes to add one.
/// </summary>
/// <remarks>
/// <see cref="HealthCheckRegistry" /> finds every concrete <see cref="IHealthCheck" /> in the studio's assembly and reads this off it, so a
/// check is added by adding its class. What every module's attribute carries is on <see cref="HealthCheckAttributeBase" />.
/// </remarks>
/// <param name="code">
/// The code: the area's letter (<c>D</c>aemon, <c>E</c>vents, <c>T</c>ables, <c>C</c>onnections,
/// <c>R</c>eplication, <c>S</c>erver, configuration <c>K</c>) and two digits. Unique across the studio.
/// </param>
/// <param name="area">The area, which must be the one the code's letter names.</param>
/// <param name="tier">What it costs, and so when it runs.</param>
/// <param name="title">
/// What it looks for, as a short phrase. It is also the docs heading: <c>## {code} {title}</c> in the area's
/// file under <c>docs/health/</c>.
/// </param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
internal sealed class HealthCheckAttribute(string code, HealthArea area, HealthCostTier tier, string title) : HealthCheckAttributeBase(code, tier, title)
{
    /// <summary>The area.</summary>
    public HealthArea Area { get; } = area;

    /// <inheritdoc />
    public override HealthAreaInfo AreaInfo => PostgresHealthAreas.Of(Area);
}

/// <summary>
/// The base every check of the Postgres family derives from: <see cref="HealthCheck{TFacts,TContext,TEvaluation}" /> closed over the context
/// and the evaluation a Postgres sweep makes.
/// </summary>
/// <typeparam name="TFacts">What the gatherer reads and the evaluator judges.</typeparam>
internal abstract class HealthCheck<TFacts> : HealthCheck<TFacts, HealthCheckContext, HealthEvaluation>
    where TFacts : notnull;
