using System.Diagnostics.CodeAnalysis;
using System.Data;
using System.Data.Common;

using Microsoft.Data.Sqlite;

namespace DataStudio.Sqlite.Tests.Support;

/// <summary>A host's own <see cref="DbDataSource" /> over SQLite, as an application writes one: it counts how many connections were asked of it.</summary>
internal sealed class SqliteTestDataSource(string connectionString) : DbDataSource
{
    private int created;

    public override string ConnectionString { get; } = connectionString;

    /// <summary>How many times <see cref="DbDataSource.CreateConnection" /> was asked of it.</summary>
    public int Created => Volatile.Read(ref created);

    protected override DbConnection CreateDbConnection()
    {
        Interlocked.Increment(ref created);
        return new SqliteConnection(ConnectionString);
    }
}

/// <summary>A host's <see cref="DbDataSource" /> whose connections are not SQLite's.</summary>
internal sealed class OtherDataSource : DbDataSource
{
    public override string ConnectionString => "Host=elsewhere";

    protected override DbConnection CreateDbConnection() => new OtherConnection();
}

/// <summary>A connection that is not SQLite's and connects to nothing.</summary>
internal sealed class OtherConnection : DbConnection
{
    [AllowNull]
    public override string ConnectionString { get; set; } = string.Empty;

    public override string Database => string.Empty;

    public override string DataSource => string.Empty;

    public override string ServerVersion => "0";

    public override ConnectionState State => ConnectionState.Closed;

    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    public override void Close()
    {
    }

    public override void Open() => throw new NotSupportedException();

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

    protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
}

/// <summary>A host's list of databases: names it was given, and the connection strings of the databases that exist.</summary>
internal sealed class TestDatabaseSource(IReadOnlyDictionary<string, string> databases) : ISqliteDatabaseSource
{
    public int Lists { get; private set; }

    public async IAsyncEnumerable<string> ListAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Lists++;
        foreach (string name in databases.Keys)
        {
            yield return name;
        }

        await Task.CompletedTask;
    }

    public ValueTask<string?> GetConnectionStringAsync(string name, CancellationToken cancellationToken) =>
        ValueTask.FromResult(databases.TryGetValue(name, out string? connectionString) ? connectionString : null);
}
