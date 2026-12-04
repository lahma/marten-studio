using System.Data.Common;

using DataStudio.Database.Services.Sources;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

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
    private readonly string file;
    private readonly bool inMemory;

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
        (file, inMemory) = FileOf(connectionString);
        directory = file.Length == 0 ? string.Empty : Path.GetDirectoryName(file) ?? string.Empty;
    }

    /// <summary>
    /// The database's file as the host named it (<c>Data Source</c>, without a <c>file:</c> URI's scheme and query), or empty. Shown, never read: the overview
    /// asks the file system for its size and nothing else (D33's rule for a path).
    /// </summary>
    public string FilePath => file;

    /// <summary>Whether the host named a memory database, which has no file.</summary>
    public bool IsInMemory => inMemory;

    /// <summary>
    /// The host's connection string, parsed, for the Connection page to describe keyword by keyword (D33's rule: the page shows the settings, never the string, and a password only as set).
    /// The builder is the caller's own copy; the string itself never leaves this class.
    /// </summary>
    /// <exception cref="ArgumentException">The string is not a connection string.</exception>
    internal Microsoft.Data.Sqlite.SqliteConnectionStringBuilder ParseSettings() => new(connectionString);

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
            : throw new InvalidOperationException(SqliteWords.NeverWrites);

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

    private static (string File, bool InMemory) FileOf(string connectionString)
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnectionStringBuilder builder = new(connectionString);
            string source = builder.DataSource ?? string.Empty;
            bool uri = source.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
            bool memory = builder.Mode == Microsoft.Data.Sqlite.SqliteOpenMode.Memory
                || string.Equals(source, ":memory:", StringComparison.OrdinalIgnoreCase)
                || (uri && (source.Contains("mode=memory", StringComparison.OrdinalIgnoreCase) || source.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase)));

            if (uri)
            {
                source = source["file:".Length..];
                int query = source.IndexOf('?', StringComparison.Ordinal);
                source = query >= 0 ? source[..query] : source;
            }

            return (source, memory);
        }
        catch (ArgumentException)
        {
            return (string.Empty, false);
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
        throw new InvalidOperationException(SqliteWords.ListedNotOpened(Identity, SourceKey));
}
