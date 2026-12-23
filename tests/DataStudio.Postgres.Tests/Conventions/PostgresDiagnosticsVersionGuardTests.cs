using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Marten.Tests.Conventions;
using DataStudio.Postgres.Internal;

namespace DataStudio.Postgres.Tests.Conventions;

/// <summary>
/// <c>AddPostgres</c>'s startup guard, held to the contract of every package that shares the check. A missing or older engine never reaches it: the runtime loads the engine to compile
/// <c>AddPostgres</c> itself and fails in the loader, naming it.
/// </summary>
public sealed class PostgresDiagnosticsVersionGuardTests : ModuleVersionGuardContract<PostgresGuardedModule>
{
    /// <summary>Anti-vacuity, for the package the guard is about first: the registration does name the engine, which the public method and the guard must not.</summary>
    [Fact]
    public void The_scan_finds_engine_members_where_they_are_meant_to_be()
    {
        GuardIl.Named(PostgresGuardedModule.AddServices, static type => type.Assembly == typeof(PostgresDiagnosticsOptions).Assembly)
            .Should().NotBeEmpty("AddPostgresServices registers the engine's seams");
    }
}

/// <summary>The Postgres module, as <see cref="ModuleVersionGuardContract{TModule}" /> reads it.</summary>
public sealed class PostgresGuardedModule : IGuardedModule
{
    public static string PackageName => "DataStudio.Postgres";

    public static (string Name, string Bringer)[] Required =>
    [
        ("DataStudio.Postgres.Diagnostics", "DataStudio.Postgres"),
        ("DataStudio", "DataStudio.Postgres"),
        ("DataStudio.Database.Core", "DataStudio.Postgres"),
        ("DataStudio.Database", "DataStudio.Postgres"),
    ];

    public static Assembly ModuleAssembly => typeof(PostgresOptions).Assembly;

    public static Type Guard => typeof(PostgresDiagnosticsVersionGuard);

    public static MethodInfo Add =>
        typeof(PostgresDataStudioBuilderExtensions).GetMethod(nameof(PostgresDataStudioBuilderExtensions.AddPostgres), [typeof(DataStudioBuilder), typeof(Action<PostgresOptions>)])!;

    public static MethodInfo AddServices => typeof(PostgresDataStudioBuilderExtensions).GetMethod("AddPostgresServices", GuardIl.Declared)!;

    public static void Ensure() => PostgresDiagnosticsVersionGuard.Ensure();

    public static void Register(IServiceCollection services) => services.AddDataStudio().AddPostgres();

    public static void Ensure(Assembly guarded, Func<string, Assembly> load) => PostgresDiagnosticsVersionGuard.Ensure(guarded, load);
}
