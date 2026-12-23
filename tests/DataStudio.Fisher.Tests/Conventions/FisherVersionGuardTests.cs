using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Fisher.Internal;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Fisher.Tests.Conventions;

/// <summary><c>AddFisher</c>'s startup guard, held to the contract of every module that shares the check.</summary>
public sealed class FisherVersionGuardTests : ModuleVersionGuardContract<FisherGuardedModule>;

/// <summary>The Fisher module, as <see cref="ModuleVersionGuardContract{TModule}" /> reads it.</summary>
public sealed class FisherGuardedModule : IGuardedModule
{
    public static string PackageName => "DataStudio.Fisher";

    public static (string Name, string Bringer)[] Required =>
    [
        ("DataStudio.Sqlite", "DataStudio.Fisher"),
        ("DataStudio", "DataStudio.Fisher"),
        ("DataStudio.Database.Core", "DataStudio.Fisher"),
        ("DataStudio.Database", "DataStudio.Fisher"),
        ("DataStudio.JasperFx", "DataStudio.Fisher"),
    ];

    public static Assembly ModuleAssembly => typeof(FisherOptions).Assembly;

    public static Type Guard => typeof(FisherVersionGuard);

    public static MethodInfo Add =>
        typeof(FisherDataStudioBuilderExtensions).GetMethod(nameof(FisherDataStudioBuilderExtensions.AddFisher), [typeof(DataStudioBuilder), typeof(Action<FisherOptions>)])!;

    public static MethodInfo AddServices =>
        typeof(FisherDataStudioBuilderExtensions).GetMethod("AddFisherServices", BindingFlags.NonPublic | BindingFlags.Static)!;

    public static void Ensure() => FisherVersionGuard.Ensure();

    public static void Register(IServiceCollection services) => services.AddDataStudio().AddFisher();

    public static void Ensure(Assembly guarded, Func<string, Assembly> load) => FisherVersionGuard.Ensure(guarded, load);
}
