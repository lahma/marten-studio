using Microsoft.Data.Sqlite;

namespace DataStudio.Sample.Sqlite;

/// <summary>
/// A named shared-cache memory database, as an application keeps for a cache: it lives as long as one connection of the application's own is open, so this keeps one, seeds one table in it
/// and closes it when the host stops. Data Studio reads it through the shared cache - the case the Connection page warns about.
/// </summary>
internal sealed class SampleMemoryDatabase : IDisposable
{
    private readonly SqliteConnection keeper;

    public SampleMemoryDatabase()
    {
        string connectionString = "Data Source=data-studio-sample-cache;Mode=Memory;Cache=Shared;Pooling=False";

        keeper = new SqliteConnection(connectionString);
        keeper.Open();
        DemoDatabase.WriteCache(keeper);

        DataSource = new SampleSqliteDataSource(connectionString);
    }

    /// <summary>The application's data source over the memory database.</summary>
    public SampleSqliteDataSource DataSource { get; }

    /// <inheritdoc />
    public void Dispose() => keeper.Dispose();
}
