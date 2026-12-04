using System.Data.Common;

using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;

namespace DataStudio.Sqlite.Services.Sources;

/// <summary>
/// One SQLite database the studio can read: a source-defined identity, the host's connection string (which stays in here: no page, log, audit entry or exception shows it), and
/// the host's data source when there is one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Never a connection of the host's.</b> <see cref="CreateConnection" /> builds a new guarded <see cref="SqliteReadConnection" /> from the host's connection string
/// (D52); the data source is the host's, kept only to say which pool it is, and never disposed here.
/// </para>
/// <para>
/// <see cref="Name" /> is the identity, and <see cref="Server" /> is the file's directory as the host wrote it: a path is shown and a file is never read (D33's rule).
/// </para>
/// </remarks>
internal sealed class SqliteDatabase : IStudioDatabase, IEquatable<SqliteDatabase>
{
    private readonly string connectionString;
    private readonly string directory;

    /// <param name="identity">The source-defined identity.</param>
    /// <param name="connectionString">The host's connection string.</param>
    /// <param name="dataSource">The host's data source, or <see langword="null" /> for a database a host's source listed.</param>
    public SqliteDatabase(string identity, string connectionString, DbDataSource? dataSource)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(connectionString);

        Identity = identity;
        DataSource = dataSource;
        this.connectionString = connectionString;
        directory = DirectoryOf(connectionString);
    }

    /// <inheritdoc />
    public string Identity { get; }

    /// <inheritdoc />
    public string Name => Identity;

    /// <inheritdoc />
    public string Server => directory;

    /// <inheritdoc />
    public DbDataSource? DataSource { get; }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">For <see cref="StudioConnectionUsage.ReadWrite" />: the SQLite module never writes.</exception>
    public SqliteReadConnection CreateConnection(StudioConnectionUsage usage) =>
        usage == StudioConnectionUsage.Read
            ? SqliteReadConnection.Create(connectionString)
            : throw new InvalidOperationException("The SQLite module never writes.");

    /// <inheritdoc />
    DbConnection IStudioDatabase.CreateConnection(StudioConnectionUsage usage) => CreateConnection(usage);

    /// <inheritdoc />
    public bool Equals(SqliteDatabase? other) =>
        other is not null
        && string.Equals(Identity, other.Identity, StringComparison.OrdinalIgnoreCase)
        && string.Equals(connectionString, other.connectionString, StringComparison.Ordinal)
        && ReferenceEquals(DataSource, other.DataSource);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SqliteDatabase);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Identity);

    /// <summary>Never the connection string.</summary>
    public override string ToString() => "SqliteDatabase " + Identity;

    private static string DirectoryOf(string connectionString)
    {
        try
        {
            string source = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString).DataSource ?? string.Empty;

            if (source.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                source = source["file:".Length..];
                int query = source.IndexOf('?', StringComparison.Ordinal);
                source = query >= 0 ? source[..query] : source;
            }

            return Path.GetDirectoryName(source) ?? string.Empty;
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }
}

/// <summary>
/// A database a host's <see cref="ISqliteDatabaseSource" /> listed, before anybody opened it: a name and nothing more, because listing five hundred files must not open one.
/// </summary>
/// <param name="SourceKey">The source that listed it.</param>
/// <param name="Identity">The name the host listed it under.</param>
internal sealed record HostListedDatabase(string SourceKey, string Identity) : IStudioDatabase
{
    /// <inheritdoc />
    public string Name => Identity;

    /// <inheritdoc />
    /// <remarks>Unknown until the host hands over the connection string.</remarks>
    public string Server => string.Empty;

    /// <inheritdoc />
    public DbDataSource? DataSource => null;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Always: a listed database is opened through the source, never here.</exception>
    public DbConnection CreateConnection(StudioConnectionUsage usage) =>
        throw new InvalidOperationException(
            "The database '" + Identity + "' of source '" + SourceKey + "' has been listed, not opened: resolve the scope first.");
}
