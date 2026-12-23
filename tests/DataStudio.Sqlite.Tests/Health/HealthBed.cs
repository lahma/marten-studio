using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Health;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Health;

/// <summary>
/// A host with the SQLite module over one file of a test's own, and the report its Health page would draw. The library's version is said to be one with no listed problem
/// unless a test says otherwise, so that a test about another check is not about the bundle the suite happens to run.
/// </summary>
internal sealed class HealthBed : IDisposable
{
    private readonly TempFolder folder = new();

    public HealthBed(string name = "host.db") => Path = folder.File(name);

    public string Path { get; }

    /// <summary>What the library's version is said to be.</summary>
    public string Version { get; set; } = "3.99.0";

    /// <summary>The connection string the host writes; the file's read-write one unless a test says otherwise.</summary>
    public string? ConnectionString { get; set; }

    private string Host => ConnectionString ?? TestDatabase.HostString(Path);

    /// <summary>Runs <paramref name="statements" /> on the host's own connection.</summary>
    public HealthBed Sql(params string[] statements)
    {
        using SqliteConnection connection = new(TestDatabase.HostString(Path));
        connection.Open();

        foreach (string statement in statements)
        {
            TestDatabase.Execute(connection, statement);
        }

        return this;
    }

    public ServiceProvider Build(Action<SqliteOptions>? configure = null, Action<IServiceCollection>? register = null) =>
        SqliteHost.Build(
            options =>
            {
                options.AddDataSource("db", _ => new SqliteTestDataSource(Host));
                configure?.Invoke(options);
            },
            services =>
            {
                services.AddSingleton<IHealthEngine>(provider => new SqliteHealthEngine(
                    provider.GetRequiredService<SqliteHealthRegistry>(),
                    provider.GetRequiredService<IHealthSettings>(),
                    null,
                    _ => Version));
                register?.Invoke(services);
            });

    /// <summary>The report of one sweep of the database, as a signed-in visitor with no restriction is shown it.</summary>
    public async Task<HealthReport> ReportAsync(Action<SqliteOptions>? configure = null, Action<IServiceCollection>? register = null)
    {
        using ServiceProvider host = Build(configure, register);
        using IServiceScope scope = host.CreateScope();

        StudioState state = scope.ServiceProvider.GetRequiredService<StudioState>();
        await state.EnsureInitializedAsync();

        return await scope.ServiceProvider.GetRequiredService<IHealthService>()
            .GetReportAsync(state.ActiveScope!, HealthReportRequest.Regular, TestContext.Current.CancellationToken);
    }

    public void Dispose() => folder.Dispose();
}

/// <summary>Reading a report.</summary>
internal static class HealthReports
{
    public static IReadOnlyList<HealthReportFinding> Of(this HealthReport report, string code) => [.. report.Findings.Where(x => x.Code == code)];

    public static HealthCheckStatus Status(this HealthReport report, string code) => report.Checks.Single(x => x.Code == code);
}
