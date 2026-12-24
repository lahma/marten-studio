using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Firebird.Internal;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Firebird.Tests.Conventions;

/// <summary><c>AddFirebird</c>'s startup guard, held to the contract of every module that shares the check.</summary>
public sealed class FirebirdVersionGuardTests : ModuleVersionGuardContract<FirebirdGuardedModule>;

/// <summary>The Firebird module, as <see cref="ModuleVersionGuardContract{TModule}" /> reads it.</summary>
public sealed class FirebirdGuardedModule : IGuardedModule
{
    public static string PackageName => "DataStudio.Firebird";

    public static (string Name, string Bringer)[] Required =>
    [
        ("DataStudio", "DataStudio.Firebird"),
        ("DataStudio.Database.Core", "DataStudio.Firebird"),
        ("DataStudio.Database", "DataStudio.Firebird"),
    ];

    public static Assembly ModuleAssembly => typeof(FirebirdOptions).Assembly;

    public static Type Guard => typeof(FirebirdVersionGuard);

    public static MethodInfo Add =>
        typeof(FirebirdDataStudioBuilderExtensions).GetMethod(nameof(FirebirdDataStudioBuilderExtensions.AddFirebird), [typeof(DataStudioBuilder), typeof(Action<FirebirdOptions>)])!;

    public static MethodInfo AddServices =>
        typeof(FirebirdDataStudioBuilderExtensions).GetMethod("AddFirebirdServices", BindingFlags.NonPublic | BindingFlags.Static)!;

    public static void Ensure() => FirebirdVersionGuard.Ensure();

    public static void Register(IServiceCollection services) => services.AddDataStudio().AddFirebird();

    public static void Ensure(Assembly guarded, Func<string, Assembly> load) => FirebirdVersionGuard.Ensure(guarded, load);
}
