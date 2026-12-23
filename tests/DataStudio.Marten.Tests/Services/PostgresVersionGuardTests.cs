using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

using DataStudio.Marten.Internal;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Postgres.Services.Settings;

namespace DataStudio.Marten.Tests.Services;

/// <summary>
/// <c>AddMarten</c>'s startup guard, held to the contract of every package that shares the check, and what only the Marten module has: the second public entry point,
/// <c>AddMartenDiagnostics</c> on the health checks builder.
/// </summary>
/// <remarks>The end-to-end half, a real host whose central pin drops the Postgres module, was run by PS-6 against packed nupkgs.</remarks>
public sealed class PostgresVersionGuardTests : ModuleVersionGuardContract<MartenGuardedModule>
{
    [Fact]
    public void The_health_checks_public_method_names_no_checked_package_and_hands_over_to_a_method_never_inlined()
    {
        GuardIl.Named(AddMartenDiagnosticsHealthCheck, IsStudio).Should().BeEmpty("it calls the guard before anything that names a package");
        HealthCheckServices.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining).Should().BeTrue();
    }

    /// <summary>Anti-vacuity: the scan does see the Postgres module, and the store kit (P301-F1), in the methods that are meant to name them.</summary>
    [Fact]
    public void The_scan_finds_Postgres_members_where_they_are_meant_to_be()
    {
        GuardIl.Named(MartenGuardedModule.AddServices, IsStudio).Should().Contain(static x => x.Contains(nameof(StudioCoreRegistration), StringComparison.Ordinal));
        GuardIl.Named(MartenGuardedModule.AddServices, IsStudio).Should().Contain(static x => x.Contains(nameof(DataStudio.StoreKit.Services.StoreKitRegistration), StringComparison.Ordinal));
        GuardIl.Named(HealthCheckServices, IsStudio).Should().Contain(static x => x.Contains("HealthExportRunner", StringComparison.Ordinal));
    }

    private static MethodInfo AddMartenDiagnosticsHealthCheck =>
        typeof(MartenHealthChecksBuilderExtensions).GetMethod(
            nameof(MartenHealthChecksBuilderExtensions.AddMartenDiagnostics),
            [typeof(IHealthChecksBuilder), typeof(string), typeof(HealthStatus?), typeof(IEnumerable<string>), typeof(TimeSpan?)])!;

    private static MethodInfo HealthCheckServices => typeof(MartenHealthChecksBuilderExtensions).GetMethod("AddMartenDiagnosticsHealthCheck", GuardIl.Declared)!;

    /// <summary>A type of a package the module checks, the shell's included: <c>AddMartenDiagnostics</c> takes the health checks builder, so nothing of one is its to name.</summary>
    private static bool IsStudio(Type type) =>
        !type.IsGenericParameter && type.Assembly.GetName().Name is { } assembly && MartenGuardedModule.Required.Any(x => x.Name == assembly);
}

/// <summary>The Marten module, as <see cref="ModuleVersionGuardContract{TModule}" /> reads it.</summary>
public sealed class MartenGuardedModule : IGuardedModule
{
    public static string PackageName => "DataStudio.Marten";

    public static (string Name, string Bringer)[] Required =>
    [
        ("DataStudio.Postgres", "DataStudio.Marten"),
        ("DataStudio.Postgres.Diagnostics", "DataStudio.Postgres"),
        ("DataStudio", "DataStudio.Postgres"),
        ("DataStudio.Database.Core", "DataStudio.Postgres"),
        ("DataStudio.Database", "DataStudio.Postgres"),
        ("DataStudio.JasperFx", "DataStudio.Marten"),
    ];

    public static Assembly ModuleAssembly => typeof(MartenOptions).Assembly;

    public static Type Guard => typeof(PostgresVersionGuard);

    public static MethodInfo Add =>
        typeof(MartenDataStudioBuilderExtensions).GetMethod(nameof(MartenDataStudioBuilderExtensions.AddMarten), [typeof(DataStudioBuilder), typeof(Action<MartenOptions>)])!;

    public static MethodInfo AddServices => typeof(MartenDataStudioBuilderExtensions).GetMethod("AddMartenServices", GuardIl.Declared)!;

    public static void Ensure() => PostgresVersionGuard.Ensure();

    public static void Register(IServiceCollection services)
    {
        services.AddDataStudio().AddMarten();
        new ServiceCollection().AddHealthChecks().AddMartenDiagnostics();
    }

    public static void Ensure(Assembly guarded, Func<string, Assembly> load) => PostgresVersionGuard.Ensure(guarded, load);
}
