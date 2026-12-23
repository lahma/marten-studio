using System.Reflection;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Sqlite.Internal;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Sqlite.Tests.Conventions;

/// <summary><c>AddSqlite</c>'s startup guard, held to the contract of every module that shares the check.</summary>
public sealed class SqliteVersionGuardTests : ModuleVersionGuardContract<SqliteGuardedModule>;

/// <summary>The Sqlite module, as <see cref="ModuleVersionGuardContract{TModule}" /> reads it.</summary>
public sealed class SqliteGuardedModule : IGuardedModule
{
    public static string PackageName => "DataStudio.Sqlite";

    public static (string Name, string Bringer)[] Required =>
    [
        ("DataStudio", "DataStudio.Sqlite"),
        ("DataStudio.Database.Core", "DataStudio.Sqlite"),
        ("DataStudio.Database", "DataStudio.Sqlite"),
    ];

    public static Assembly ModuleAssembly => typeof(SqliteOptions).Assembly;

    public static Type Guard => typeof(SqliteVersionGuard);

    public static MethodInfo Add =>
        typeof(SqliteDataStudioBuilderExtensions).GetMethod(nameof(SqliteDataStudioBuilderExtensions.AddSqlite), [typeof(DataStudioBuilder), typeof(Action<SqliteOptions>)])!;

    public static MethodInfo AddServices =>
        typeof(SqliteDataStudioBuilderExtensions).GetMethod("AddSqliteServices", BindingFlags.NonPublic | BindingFlags.Static)!;

    public static void Ensure() => SqliteVersionGuard.Ensure();

    public static void Register(IServiceCollection services) => services.AddDataStudio().AddSqlite();

    public static void Ensure(Assembly guarded, Func<string, Assembly> load) => SqliteVersionGuard.Ensure(guarded, load);
}
