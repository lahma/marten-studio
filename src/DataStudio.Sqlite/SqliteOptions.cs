using System.Data.Common;

using DataStudio.Database.Services.Sources;

namespace DataStudio.Sqlite;

/// <summary>
/// The SQLite module's options: which of the application's SQLite databases the studio lists, who may reach them, what the studio may read beyond their structure and
/// storage, and how long it lets any one read run.
/// </summary>
/// <remarks>
/// There is no connection string anywhere here, but in the database source a host supplies: the studio reads through its own read-only connection
/// to the databases the application already names. Every capability is off by default (D4).
/// </remarks>
public sealed class SqliteOptions
{
    private readonly List<StudioSourceDefinition<DbDataSource, ISqliteDatabaseSource>> dataSources = [];
    private readonly List<StudioSourceDefinition<DbDataSource, ISqliteDatabaseSource>> databaseSources = [];

    /// <summary>
    /// Whether the application's unkeyed <see cref="DbDataSource" />, when its connections are SQLite connections, is listed as the source named <c>default</c>.
    /// The last unkeyed registration decides, because it is the one the container resolves, and only a singleton is listed. A default data source that is not SQLite's
    /// is not listed, and that is not an error.
    /// </summary>
    public bool IncludeDefaultDataSource { get; set; } = true;

    /// <summary>
    /// How long a sweep of the health checks is shared before another is run: the Health page asks again while it is open, never more often than the shell refreshes, and
    /// the Overview asks when it opens and on Refresh. Between fifteen seconds and one hour.
    /// </summary>
    public TimeSpan HealthInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>The longest any one read may run before the studio interrupts it: between one second and ten minutes.</summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The authorization policy asked, with a <see cref="SqliteResource" /> naming the source and database as the resource, before anything of a source or database is listed or
    /// read. <see langword="null" /> asks none, and the shell's own policy still decides who reaches the studio at all.
    /// </summary>
    public string? SourceAuthorizationPolicy { get; set; }

    /// <summary>
    /// The authorization policy asked, with the capability named on the <see cref="SqliteResource" />, for every read authorized like a write. <see langword="null" /> falls back to
    /// <see cref="SourceAuthorizationPolicy" />.
    /// </summary>
    public string? WriteAuthorizationPolicy { get; set; }

    /// <summary>Turns every capability of this module off, whatever <see cref="Capabilities" /> says; the shell's own <c>ReadOnly</c> turns off every module's.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>What the studio may read beyond the structure and storage of the databases: every capability off by default.</summary>
    public SqliteCapabilities Capabilities { get; set; } = new();

    /// <summary>The page size a grid opens with: between 1 and <see cref="MaxPageSize" />.</summary>
    public int DefaultPageSize { get; set; } = 50;

    /// <summary>The largest page size a visitor may ask for: between 1 and 5000.</summary>
    public int MaxPageSize { get; set; } = 500;

    /// <summary>The largest value, in bytes, rendered inline before it is offered on demand: between 1 and 64 MiB.</summary>
    public int MaxInlineValueBytes { get; set; } = 512 * 1024;

    /// <summary>The most rows the SQL console returns: between 1 and 10000.</summary>
    public int MaxSqlConsoleRows { get; set; } = 500;

    /// <summary>Above this many rows a count is refused, and the page says that there are more; SQLite keeps no estimate, so a count below it is exact. Never negative.</summary>
    public long ExactCountThreshold { get; set; } = 100_000;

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

        dataSources.Add(StudioSourceDefinition<DbDataSource, ISqliteDatabaseSource>.ForDataSource(name, resolve));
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

        databaseSources.Add(StudioSourceDefinition<DbDataSource, ISqliteDatabaseSource>.ForDatabaseSource(name, resolve));
        return this;
    }

    /// <summary>Every source named by <see cref="AddDataSource" />, in call order.</summary>
    internal IReadOnlyList<StudioSourceDefinition<DbDataSource, ISqliteDatabaseSource>> DataSources => dataSources;

    /// <summary>Every source named by <see cref="AddDatabaseSource" />, in call order.</summary>
    internal IReadOnlyList<StudioSourceDefinition<DbDataSource, ISqliteDatabaseSource>> DatabaseSources => databaseSources;
}
