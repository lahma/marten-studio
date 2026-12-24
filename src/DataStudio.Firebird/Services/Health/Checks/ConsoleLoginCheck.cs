using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>What F12 reads: the host's configuration alone.</summary>
/// <param name="ConsoleOn">Whether the SQL console runs statements.</param>
/// <param name="OwnLogin">Whether the host gave the console a data source of its own.</param>
internal sealed record FirebirdConsoleLoginFacts(bool ConsoleOn, bool OwnLogin);

/// <summary>F12: the SQL console runs with the application's own login, which may do what the application may.</summary>
[FirebirdHealthCheck("F12", HealthCostTier.InProcess, "The console runs with the application's login")]
internal sealed class ConsoleLoginCheck : FirebirdHealthCheck<FirebirdConsoleLoginFacts>
{
    /// <inheritdoc />
    public override Task<FirebirdConsoleLoginFacts> GatherAsync(FirebirdHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        FirebirdOptions options = context.Services.GetRequiredService<IOptions<FirebirdOptions>>().Value;

        IDatabaseSettings studio = context.Services.GetRequiredService<IDatabaseSettings>();

        return Task.FromResult(new FirebirdConsoleLoginFacts(
            !studio.ReadOnly && studio.IsConfigured(StudioCapability.RunSql), options.ConsoleDataSource is not null));
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(FirebirdConsoleLoginFacts facts, FirebirdHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (!facts.ConsoleOn || facts.OwnLogin)
        {
            return new HealthVerdict([], null);
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "F12",
            Severity = HealthSeverity.Warning,
            Title = "The SQL console runs with the application's login",
            WhyItMatters =
                "A statement typed in the console runs in a read-only transaction and is checked before it runs, but what an external routine or EXECUTE STATEMENT "
                + "does is not judged. A login that may only select is the limit Firebird itself keeps.",
            Evidence = [new HealthEvidence("ConsoleDataSource", "not set")],
            Remedy = new HealthRemedy(
                "options.ConsoleDataSource = services => services.GetRequiredKeyedService<DbDataSource>(\"console\");",
                "Register a data source on the same server whose login may only SELECT what the console should read; only its user, password and role are used."),
            Reference = FirebirdReferences.Security,
        });
    }
}
