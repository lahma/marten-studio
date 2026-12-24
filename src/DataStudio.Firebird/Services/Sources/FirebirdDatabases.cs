using System.Data.Common;

using DataStudio.Database.Components.Shared;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Sources;

/// <summary>
/// One Firebird database the studio can read: a source-defined identity, what the host's connection string says (which stays in here: no page, log, audit entry or
/// exception shows the string or the password), and the host's data source when there is one.
/// </summary>
/// <remarks>
/// <b>Read through <see cref="FirebirdReader" /> alone.</b> Unlike a module whose connection is its guard, the guard here is the transaction (D58), so this gives no
/// connection at all: <see cref="IStudioDatabase.CreateConnection" /> throws, and the module's reads go through the reader.
/// </remarks>
internal sealed class FirebirdDatabase : IStudioDatabase, IEquatable<FirebirdDatabase>
{
    /// <param name="identity">The source-defined identity.</param>
    /// <param name="connectionString">The host's connection string.</param>
    /// <param name="dataSource">The host's data source, or <see langword="null" /> for a database a host's source listed.</param>
    public FirebirdDatabase(string identity, string connectionString, DbDataSource? dataSource)
        : this(identity, FirebirdConnectionSettings.Parse(connectionString), dataSource)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        this.connectionString = connectionString;
    }

    // The host's string, kept for the connection page's keyword list alone. A copy with other settings (the console's login) has none.
    private readonly string? connectionString;

    private FirebirdDatabase(string identity, FirebirdConnectionSettings settings, DbDataSource? dataSource)
    {
        ArgumentNullException.ThrowIfNull(identity);

        Identity = identity;
        Settings = settings;
        DataSource = dataSource;
    }

    /// <summary>What the host's connection string says.</summary>
    internal FirebirdConnectionSettings Settings { get; }

    /// <summary>Which database of which server this is: host, port and path or alias, never the user or the password.</summary>
    public string Target => Settings.Host + "/" + Settings.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Settings.Database;

    /// <inheritdoc />
    public string Identity { get; }

    /// <inheritdoc />
    public string Name => Identity;

    /// <inheritdoc />
    /// <remarks>
    /// Empty for the embedded engine, which has no server: the provider ignores a <c>Data Source</c> the string may name. A host that is no name is withheld, as the
    /// connection page does (<see cref="FirebirdConnectionDescription.ShownName" />).
    /// </remarks>
    public string Server =>
        Settings.IsEmbedded ? string.Empty
        : Settings.Port == FirebirdConnectionSettings.DefaultPort ? FirebirdConnectionDescription.ShownName(Settings.Host)
        : FirebirdConnectionDescription.ShownName(Settings.Host) + ":" + Settings.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public DbDataSource? DataSource { get; }

    /// <summary>
    /// The host's connection string by keyword, with no password (<see cref="FirebirdConnectionDescription" />), or <see langword="null" /> where a semicolon is
    /// missing before a password (<see cref="FirebirdConnectionSettings.RunsTogether" />). The string itself does not leave this class.
    /// </summary>
    public IReadOnlyList<ConnectionKeywordRow>? DescribeConnection() =>
        connectionString is null || Settings.RunsTogether ? null : FirebirdConnectionDescription.Describe(connectionString);

    /// <summary>The same database with other settings, for the console's login; it has no data source of the host's.</summary>
    internal FirebirdDatabase WithSettings(FirebirdConnectionSettings settings) => new(Identity, settings, null);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Always: the module never writes, and reads only through its reader.</exception>
    public DbConnection CreateConnection(StudioConnectionUsage usage) =>
        throw new FirebirdModuleException(usage == StudioConnectionUsage.ReadWrite ? FirebirdWords.NeverWrites : FirebirdWords.ReadsThroughItsReader);

    /// <inheritdoc />
    public bool Equals(FirebirdDatabase? other) =>
        other is not null
        && string.Equals(Identity, other.Identity, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Target, other.Target, StringComparison.Ordinal)
        && ReferenceEquals(DataSource, other.DataSource);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as FirebirdDatabase);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Identity);

    /// <summary>Never the connection string.</summary>
    public override string ToString() => "FirebirdDatabase " + Identity;
}
