using Fisher;

using Microsoft.Data.Sqlite;

namespace DataStudio.Fisher.Tests.Sql;

/// <summary>A store built over the same file with other options, to declare tables the file does not have: building a store opens nothing.</summary>
internal sealed class DocumentStoreScope : IAsyncDisposable
{
    private DocumentStoreScope(DocumentStore store) => Store = store;

    public DocumentStore Store { get; }

    public static DocumentStoreScope Declaring(FisherStoreFile file, bool withGhost = false, bool withExtraDuplicate = false) =>
        new(DocumentStore.For(o => FisherStoreFile.Configure(o, file.FilePath, tenanted: false, withExtraDuplicate, withGhost)));

    /// <summary>The module-test store declaration over any path: building it opens nothing and creates no file.</summary>
    public static DocumentStoreScope Over(string path, bool withGhost = false, bool withExtraDuplicate = false) =>
        new(DocumentStore.For(o => FisherStoreFile.Configure(o, path, tenanted: false, withExtraDuplicate, withGhost)));

    public async ValueTask DisposeAsync() => await Store.DisposeAsync();
}

/// <summary>A writing connection of the test's own, for rows only the daemon writes (progression, dead letters) and for the witness of <c>PRAGMA data_version</c>.</summary>
internal sealed class SqliteConnectionScope : IAsyncDisposable
{
    private readonly SqliteConnection connection;

    public SqliteConnectionScope(string connectionString)
    {
        // Unpooled whatever the caller wrote: the connection closes with the scope, and no pool outlives it to hold the file.
        connection = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { Pooling = false }.ToString());
        connection.Open();
    }

    public void Execute(string statement)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = statement;
        command.ExecuteNonQuery();
    }

    public long Scalar(string statement)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = statement;

        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public ValueTask DisposeAsync()
    {
        connection.Dispose();

        return ValueTask.CompletedTask;
    }
}
