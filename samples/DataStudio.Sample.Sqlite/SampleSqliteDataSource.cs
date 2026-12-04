using System.Data.Common;

using Microsoft.Data.Sqlite;

namespace DataStudio.Sample.Sqlite;

/// <summary>
/// The application's own data source over a SQLite connection string: what a host registers when it wants one place to open its database from. Data Studio finds the unkeyed one by itself and
/// lists it as the source <c>default</c>; it reads the connection string for its own read-only connection and never opens one of this data source's.
/// </summary>
/// <param name="connectionString">The application's connection string.</param>
internal sealed class SampleSqliteDataSource(string connectionString) : DbDataSource
{
    /// <inheritdoc />
    public override string ConnectionString { get; } = connectionString;

    /// <inheritdoc />
    protected override DbConnection CreateDbConnection() => new SqliteConnection(ConnectionString);
}
