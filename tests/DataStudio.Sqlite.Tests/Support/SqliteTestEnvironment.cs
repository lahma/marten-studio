using System.Runtime.CompilerServices;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>
/// The suite's native SQLite: the module references <c>Microsoft.Data.Sqlite.Core</c> and no bundle (a bundle would replace the host's own SQLite), so a host supplies
/// one. This project is the host, and initializes SQLitePCLRaw's e_sqlite3 provider before the first test.
/// </summary>
internal static class SqliteTestEnvironment
{
    [ModuleInitializer]
    internal static void InitializeTheProvider() => SQLitePCL.Batteries_V2.Init();
}
