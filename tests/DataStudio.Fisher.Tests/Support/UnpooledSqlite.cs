using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Support;

/// <summary>
/// The connection string a test hands to Fisher, to the SQLite module's sources or to a connection of its own: the file, and <c>Pooling=False</c>. A connection that closes when its use ends leaves no pool
/// holding the file, so a folder is deleted without clearing one - and no test has to clear every pool of the process, which closes the pooled connections of other tests' files in the middle of their proofs
/// (a store whose last connection closes checkpoints and deletes its <c>-wal</c>). This is the tests' own setting: production keeps pooling.
/// </summary>
internal static class UnpooledSqlite
{
    /// <summary>The connection string for <paramref name="path" />, as a host writes one but with no pool.</summary>
    /// <param name="path">The file's path.</param>
    public static string For(string path) => new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
}
