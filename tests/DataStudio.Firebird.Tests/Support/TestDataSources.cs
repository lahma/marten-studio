using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Tests.Support;

/// <summary>A data source that is not Firebird's: its connections are the framework's nothing.</summary>
internal sealed class OtherDataSource : DbDataSource
{
    /// <inheritdoc />
    public override string ConnectionString => "Server=other";

    /// <inheritdoc />
    protected override DbConnection CreateDbConnection() => new NotFirebird();

    private sealed class NotFirebird : DbConnection
    {
        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;

        public override string Database => string.Empty;

        public override string DataSource => string.Empty;

        public override string ServerVersion => string.Empty;

        public override ConnectionState State => ConnectionState.Closed;

        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

        public override void Close()
        {
        }

        public override void Open() => throw new NotSupportedException();

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }
}

/// <summary>A Firebird data source as a host builds one, which counts what it is asked for. Creating a connection opens nothing.</summary>
internal sealed class CountingFirebirdDataSource : DbDataSource
{
    private int created;

    public CountingFirebirdDataSource(string connectionString) => ConnectionString = connectionString;

    /// <summary>How many connection objects were created; none of them was opened by the module's source code.</summary>
    public int Created => created;

    /// <inheritdoc />
    public override string ConnectionString { get; }

    /// <inheritdoc />
    protected override DbConnection CreateDbConnection()
    {
        Interlocked.Increment(ref created);
        return new FbConnection(ConnectionString);
    }
}
