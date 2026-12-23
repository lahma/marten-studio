using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Postgres.Internal;

namespace DataStudio.Postgres.Tests.Conventions;

/// <summary>
/// The Postgres engine's startup guard over the database core, held to the contract of every package that shares the check, and what only the engine needs: a host reaches it through the module
/// or alone (<c>AddPostgresDiagnostics()</c>, the health check, the connection history), so each entry point calls the guard first.
/// </summary>
public sealed class DatabaseCoreVersionGuardTests : ModuleVersionGuardContract<EngineGuardedPackage>
{
    /// <summary>Each public entry point of the engine calls the guard before any other call, and names no core type or member itself.</summary>
    [Fact]
    public void Every_entry_point_of_the_engine_calls_the_guard_first()
    {
        (MethodInfo entry, MethodInfo body)[] entryPoints = [.. EntryPoints()];

        entryPoints.Should().HaveCount(4, "AddPostgresDiagnostics (services and health checks) and the connection history's sampler and reader");

        MethodInfo ensure = typeof(DatabaseCoreVersionGuard).GetMethod(nameof(DatabaseCoreVersionGuard.Ensure), Type.EmptyTypes)!;

        foreach ((MethodInfo entry, MethodInfo body) in entryPoints)
        {
            GuardIl.CallsIn(entry).First().Should().Be(ensure, $"{entry.DeclaringType!.Name}.{entry.Name} must call the guard before anything else");
            GuardIl.CallsIn(entry).Should().Contain(body, $"{entry.Name} hands over to its body only after the guard");
            GuardIl.Named(entry, static type => type.Assembly == typeof(StudioScope).Assembly).Should().BeEmpty($"{entry.Name} names no core member itself: that is the body's");
            body.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining).Should().BeTrue(
                $"{body.Name} must be compiled on its own: inlined, its tokens would be resolved with its caller's");
        }
    }

    /// <summary>The four public methods and, for each, the <c>NoInlining</c> method that holds its body.</summary>
    private static IEnumerable<(MethodInfo Entry, MethodInfo Body)> EntryPoints()
    {
        Type services = typeof(PostgresDiagnosticsServiceCollectionExtensions);
        Type health = typeof(PostgresDiagnosticsHealthChecksBuilderExtensions);
        Type history = typeof(PostgresConnectionHistoryServiceCollectionExtensions);

        yield return (services.GetMethod(nameof(PostgresDiagnosticsServiceCollectionExtensions.AddPostgresDiagnostics))!, services.GetMethod("AddPostgresDiagnosticsServices", GuardIl.Declared)!);
        yield return (health.GetMethod(nameof(PostgresDiagnosticsHealthChecksBuilderExtensions.AddPostgresDiagnostics))!, health.GetMethod("AddPostgresDiagnosticsHealthCheck", GuardIl.Declared)!);
        yield return (history.GetMethod(nameof(PostgresConnectionHistoryServiceCollectionExtensions.AddPostgresConnectionHistory))!, history.GetMethod("AddConnectionHistoryServices", GuardIl.Declared)!);
        yield return (history.GetMethod(nameof(PostgresConnectionHistoryServiceCollectionExtensions.AddPostgresConnectionHistoryReader))!, history.GetMethod("AddConnectionHistoryReaderServices", GuardIl.Declared)!);
    }
}

/// <summary>The Postgres engine, as <see cref="ModuleVersionGuardContract{TModule}" /> reads it.</summary>
public sealed class EngineGuardedPackage : IGuardedModule
{
    public static string PackageName => "DataStudio.Postgres.Diagnostics";

    public static (string Name, string Bringer)[] Required =>
    [
        ("DataStudio.Database.Core", "DataStudio.Postgres.Diagnostics"),
    ];

    public static Assembly ModuleAssembly => typeof(PostgresDiagnosticsOptions).Assembly;

    public static Type Guard => typeof(DatabaseCoreVersionGuard);

    public static MethodInfo Add =>
        typeof(PostgresDiagnosticsServiceCollectionExtensions).GetMethod(nameof(PostgresDiagnosticsServiceCollectionExtensions.AddPostgresDiagnostics))!;

    public static MethodInfo AddServices => typeof(PostgresDiagnosticsServiceCollectionExtensions).GetMethod("AddPostgresDiagnosticsServices", GuardIl.Declared)!;

    public static void Ensure() => DatabaseCoreVersionGuard.Ensure();

    public static void Register(IServiceCollection services)
    {
        services.AddPostgresDiagnostics();
        new ServiceCollection().AddHealthChecks().AddPostgresDiagnostics();
        new ServiceCollection().AddPostgresConnectionHistory();
        new ServiceCollection().AddPostgresConnectionHistoryReader();
    }

    public static void Ensure(Assembly guarded, Func<string, Assembly> load) => DatabaseCoreVersionGuard.Ensure(guarded, load);
}
