using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Sources;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Health;

/// <summary>
/// A host with the Firebird module whose monitoring snapshot is a test's own, so that the checks that read it can be judged without a server. The source asks for the
/// embedded engine of a client library that is not there, which the reader finds before it connects, so that a check that reads the catalog says at once that it could not.
/// </summary>
internal static class HealthBed
{
    public const string ConnectionString =
        "Data Source=db1;Database=/data/orders.fdb;User=app;Password=apppw;ServerType=Embedded;Client Library=/no/such/engine/fbclient";

    public static ServiceProvider Build(
        FirebirdActivitySnapshot snapshot,
        Action<FirebirdOptions>? configure = null,
        Action<IServiceCollection>? register = null) =>
        FirebirdHost.Build(
            options =>
            {
                options.AddDataSource("db", static _ => new CountingFirebirdDataSource(ConnectionString));
                configure?.Invoke(options);
            },
            services =>
            {
                services.AddSingleton<IFirebirdActivitySnapshots>(new Snapshots(snapshot));
                register?.Invoke(services);
            });

    /// <summary>The report of one sweep of the database, as a signed-in visitor is shown it.</summary>
    public static async Task<HealthReport> ReportAsync(ServiceProvider host)
    {
        using IServiceScope scope = host.CreateScope();
        StudioState state = scope.ServiceProvider.GetRequiredService<StudioState>();
        await state.EnsureInitializedAsync();

        return await scope.ServiceProvider.GetRequiredService<IHealthService>()
            .GetReportAsync(state.ActiveScope!, HealthReportRequest.Regular, TestContext.Current.CancellationToken);
    }

    /// <summary>A snapshot a test sets, read as the monitoring page's own is.</summary>
    public sealed class Snapshots(FirebirdActivitySnapshot snapshot) : IFirebirdActivitySnapshots
    {
        public FirebirdActivitySnapshot Snapshot { get; set; } = snapshot;

        public Task<FirebirdActivitySnapshot> GetAsync(string sourceKey, FirebirdDatabase database, CancellationToken cancellationToken) => Task.FromResult(Snapshot);

        public Task<FirebirdRunningPlan?> PlanAsync(FirebirdDatabase database, long statementId, CancellationToken cancellationToken) => Task.FromResult<FirebirdRunningPlan?>(null);
    }
}

/// <summary>Reading a report.</summary>
internal static class HealthReports
{
    public static IReadOnlyList<HealthReportFinding> Of(this HealthReport report, string code) => [.. report.Findings.Where(x => x.Code == code)];

    public static HealthCheckStatus Status(this HealthReport report, string code) => report.Checks.Single(x => x.Code == code);
}
