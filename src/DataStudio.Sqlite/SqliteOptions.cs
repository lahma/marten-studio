using System.Data.Common;

using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Sqlite;

/// <summary>
/// The SQLite module's options: which of the application's SQLite databases the studio lists, and how long it lets any one read run.
/// </summary>
/// <remarks>
/// There is no connection string anywhere here, but in the database source a host supplies: the studio reads through its own read-only connection
/// to the databases the application already names. The module's other options (policies, <c>ReadOnly</c>, capabilities, page sizes) arrive with its registration.
/// </remarks>
public sealed class SqliteOptions
{
    private readonly List<SqliteSourceDefinition> dataSources = [];
    private readonly List<SqliteSourceDefinition> databaseSources = [];

    /// <summary>
    /// Whether the application's unkeyed <see cref="DbDataSource" />, when its connections are SQLite connections, is listed as the source named <c>default</c>.
    /// The last unkeyed registration decides, because it is the one the container resolves, and only a singleton is listed. A default data source that is not SQLite's
    /// is not listed, and that is not an error.
    /// </summary>
    public bool IncludeDefaultDataSource { get; set; } = true;

    /// <summary>The longest any one read may run before the studio interrupts it.</summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Lists one more of the application's own SQLite databases under <paramref name="name" />. Listed after <c>default</c>, in the order added.
    /// </summary>
    /// <remarks>
    /// The factory is called once, when the source is first used, with the application's root service provider, and its result is kept for the life of the process. It must
    /// return the application's own instance: the studio never disposes it, and never reads through one of its connections. A data source the container registers
    /// as scoped or transient is refused, and the source is then unavailable, saying why.
    /// </remarks>
    /// <param name="name">
    /// The source's key, as the URL carries it: a letter or digit, then up to 63 letters, digits, <c>.</c>, <c>_</c> or <c>-</c>; unique, ignoring case, across every
    /// source; and not <c>default</c>.
    /// </param>
    /// <param name="resolve">Returns the application's own data source, whose connections are SQLite connections.</param>
    /// <returns>These options, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="name" /> is null, empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="resolve" /> is null.</exception>
    public SqliteOptions AddDataSource(string name, Func<IServiceProvider, DbDataSource> resolve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(resolve);

        dataSources.Add(SqliteSourceDefinition.ForDataSource(name, resolve));
        return this;
    }

    /// <summary>
    /// Lists a host-supplied set of SQLite databases under <paramref name="name" />: a file per tenant, say. Listed after the data sources, in the order added. The factory is
    /// called once, with the application's root service provider, and its result is kept for the process; as for <see cref="AddDataSource" />, a database source the
    /// container registers as scoped or transient is refused.
    /// </summary>
    /// <param name="name">The source's key, as for <see cref="AddDataSource" />.</param>
    /// <param name="resolve">Returns the application's own source, usually from the container.</param>
    /// <returns>These options, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="name" /> is null, empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="resolve" /> is null.</exception>
    public SqliteOptions AddDatabaseSource(string name, Func<IServiceProvider, ISqliteDatabaseSource> resolve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(resolve);

        databaseSources.Add(SqliteSourceDefinition.ForDatabaseSource(name, resolve));
        return this;
    }

    /// <summary>Every source named by <see cref="AddDataSource" />, in call order.</summary>
    internal IReadOnlyList<SqliteSourceDefinition> DataSources => dataSources;

    /// <summary>Every source named by <see cref="AddDatabaseSource" />, in call order.</summary>
    internal IReadOnlyList<SqliteSourceDefinition> DatabaseSources => databaseSources;
}
