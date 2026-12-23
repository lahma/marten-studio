using DataStudio.Database.Services.Health;
using DataStudio.Database.Services.Settings;

namespace DataStudio.Sqlite.Services.Health;

/// <summary>The one area of the SQLite module's checks: letter <c>L</c>, described in <c>docs/health/sqlite.md</c>.</summary>
internal static class SqliteHealthAreas
{
    /// <summary>The area.</summary>
    public static HealthAreaInfo Sqlite { get; } = new('L', "SQLite", "sqlite.md", 0)
    {
        Name = "SQLite",
        DocsRoot = HealthDocs.RootOf(typeof(SqliteHealthAreas)),
    };

    /// <summary>The table the registry reads its code letters, areas and docs addresses from.</summary>
    public static HealthAreaTable Table { get; } = new(Sqlite);
}

/// <summary>The metadata of a SQLite health check.</summary>
/// <param name="code">The code: <c>L</c> and two digits.</param>
/// <param name="tier">What it costs.</param>
/// <param name="title">What it looks for, which is also its docs heading.</param>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class SqliteHealthCheckAttribute(string code, HealthCostTier tier, string title) : HealthCheckAttributeBase(code, tier, title)
{
    /// <inheritdoc />
    public override HealthAreaInfo AreaInfo => SqliteHealthAreas.Sqlite;
}

/// <summary>The SQLite module's checks, found in the assemblies its descriptor names.</summary>
internal sealed class SqliteHealthRegistry : HealthRegistry
{
    /// <summary>The registry of the module <paramref name="descriptor" /> describes.</summary>
    /// <param name="descriptor">The module's descriptor.</param>
    public SqliteHealthRegistry(DiagnosticsDescriptor descriptor)
        : base(SqliteHealthAreas.Table, DiscoverAll(Entries(descriptor)), NoStudioRuntime.Instance)
    {
    }

    private static IEnumerable<StudioHealthCheckAssembly> Entries(DiagnosticsDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return descriptor.HealthCheckAssemblies;
    }
}
