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
    private readonly bool uri;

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
        (file, inMemory, uri) = FileOf(connectionString);
        directory = file.Length == 0 ? string.Empty : Path.GetDirectoryName(file) ?? string.Empty;
    }

    /// <summary>
    /// The database's file as the host named it (<c>Data Source</c>, without a <c>file:</c> URI's scheme and query), or empty. Shown, never read: the overview
    /// asks the file system for its size and nothing else (D33's rule for a path).
    /// </summary>
    public string FilePath => file;

    /// <summary>Whether the host named a memory database, which has no file.</summary>
    public bool IsInMemory => inMemory;

    /// <summary>Whether the <c>Data Source</c> is a <c>file:</c> URI: Microsoft.Data.Sqlite applies its <c>DataDirectory</c> rule to a plain path only.</summary>
    internal bool IsUri => uri;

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

    /// <summary>
    /// The file a connection string names, as SQLite opens it, and whether it is a memory database or a <c>file:</c> URI. A plain <c>Data Source</c> is the path as the host wrote it. A URI is parsed by
    /// SQLite's own rules (https://www.sqlite.org/uri.html): an authority that is empty or <c>localhost</c> (any other is no file at all), the path ending at the first <c>?</c> or <c>#</c>, <c>%HH</c> decoded as
    /// bytes of UTF-8, and, on Windows, the <c>/</c> before a drive letter (<c>file:///C:/x</c>) dropped. A string that is not a connection string, or has a value that is not of its keyword's type
    /// (<c>Pooling=maybe</c>), names no file: it is never an exception here.
    /// </summary>
    private static (string File, bool InMemory, bool IsUri) FileOf(string connectionString)
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnectionStringBuilder builder = new(connectionString);
            string source = builder.DataSource ?? string.Empty;
            bool isUri = source.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
            bool memory = builder.Mode == Microsoft.Data.Sqlite.SqliteOpenMode.Memory
                || string.Equals(source, ":memory:", StringComparison.OrdinalIgnoreCase)
                || (isUri && (source.Contains("mode=memory", StringComparison.OrdinalIgnoreCase) || source.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase)));

            return isUri ? (PathOfUri(source), memory, true) : (source, memory, false);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            return (string.Empty, false, false);
        }
    }

    /// <summary>The path of a <c>file:</c> URI as SQLite resolves it; empty for an authority that is neither empty nor <c>localhost</c>.</summary>
    private static string PathOfUri(string source)
    {
        string rest = source["file:".Length..];

        int end = rest.IndexOfAny(['?', '#']);
        rest = end >= 0 ? rest[..end] : rest;

        if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            int slash = rest.IndexOf('/', 2);
            string authority = slash >= 0 ? rest[2..slash] : rest[2..];

            // SQLite accepts the authority "localhost" in lowercase only (sqlite3ParseUri); anything else names no file it would open.
            if (authority.Length > 0 && !string.Equals(authority, "localhost", StringComparison.Ordinal))
            {
                return string.Empty;
            }

            rest = slash >= 0 ? rest[slash..] : string.Empty;
        }

        string path = Decode(rest);

        // winFullPathname: a '/' before a drive letter and a colon is not part of the path.
        return OperatingSystem.IsWindows() && path.Length >= 3 && path[0] == '/' && char.IsAsciiLetter(path[1]) && path[2] == ':' ? path[1..] : path;
    }

    /// <summary>Decodes <c>%HH</c> as SQLite does: two hex digits make a byte, anything else stays as written; the bytes are UTF-8.</summary>
    private static string Decode(string text)
    {
        if (!text.Contains('%', StringComparison.Ordinal))
        {
            return text;
        }

        System.Text.StringBuilder decoded = new(text.Length);
        List<byte> pending = [];

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && i + 2 < text.Length && Uri.IsHexDigit(text[i + 1]) && Uri.IsHexDigit(text[i + 2]))
            {
                pending.Add(Convert.ToByte(text.Substring(i + 1, 2), 16));
                i += 2;
                continue;
            }

            if (pending.Count > 0)
            {
                decoded.Append(System.Text.Encoding.UTF8.GetString([.. pending]));
                pending.Clear();
            }

            decoded.Append(text[i]);
        }

        if (pending.Count > 0)
        {
            decoded.Append(System.Text.Encoding.UTF8.GetString([.. pending]));
        }

        return decoded.ToString();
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
