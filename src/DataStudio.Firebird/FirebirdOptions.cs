using System.Data.Common;

using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Internal.Sql;

namespace DataStudio.Firebird;

/// <summary>
/// The Firebird module's options: which of the application's Firebird databases the studio lists, who may reach them, what the studio may read beyond their structure,
/// which login its SQL console runs as, and how long it lets any one read run.
/// </summary>
/// <remarks>
/// There is no connection string anywhere here, but in the database source a host supplies: the studio reads through connections of its own to the databases the
/// application already names. Every capability is off by default (D4).
/// </remarks>
public sealed class FirebirdOptions
{
    private readonly List<StudioSourceDefinition<DbDataSource, IFirebirdDatabaseSource>> dataSources = [];
    private readonly List<StudioSourceDefinition<DbDataSource, IFirebirdDatabaseSource>> databaseSources = [];

    /// <summary>
    /// Whether the application's unkeyed <see cref="DbDataSource" />, when its connections are Firebird connections, is listed as the source named <c>default</c>.
    /// The last unkeyed registration decides, because it is the one the container resolves, and only a singleton is listed. A default data source that is not Firebird's
    /// is not listed, and that is not an error.
    /// </summary>
    public bool IncludeDefaultDataSource { get; set; } = true;

    /// <summary>
    /// How often the Health page's checks are run again while the page or the Overview is open, never more often than the shell refreshes: between fifteen seconds
    /// and one hour.
    /// </summary>
    public TimeSpan HealthInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>The longest any one read may run before the studio ends it: between one second and ten minutes.</summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The authorization policy asked, with a <see cref="FirebirdResource" /> naming the source and database as the resource, before anything of a source or database is
    /// listed or read. <see langword="null" /> asks none, and the shell's own policy still decides who reaches the studio at all.
    /// </summary>
    public string? SourceAuthorizationPolicy { get; set; }

    /// <summary>
    /// The authorization policy asked, with the capability named on the <see cref="FirebirdResource" />, for every read authorized like a write. <see langword="null" />
    /// falls back to <see cref="SourceAuthorizationPolicy" />.
    /// </summary>
    public string? WriteAuthorizationPolicy { get; set; }

    /// <summary>Turns every capability of this module off, whatever <see cref="Capabilities" /> says; the shell's own <c>ReadOnly</c> turns off every module's.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>What the studio may read beyond the structure of the databases: every capability off by default.</summary>
    public FirebirdCapabilities Capabilities { get; set; } = new();

    /// <summary>
    /// A data source whose <b>user, password and role</b> the SQL console and its plans run as, against the database each source names: a login that may only select is
    /// the strongest limit on what a typed statement can reach. Nothing else of it is used. It must name the same server (host and port) as the source, or the console of
    /// that source is refused, so that a password never travels to a server it was not meant for. <see langword="null" /> runs the console as the source's own login.
    /// </summary>
    /// <remarks>
    /// The factory is called when the console first needs it, and its result is kept for the life of the process. The provider it is handed is the application's root one,
    /// which, as for <c>AddDataSource</c>, resolves a data source only when the container registers it as a singleton. The studio never opens one of its connections and
    /// never disposes it. The browser never uses it.
    /// </remarks>
    public Func<IServiceProvider, DbDataSource>? ConsoleDataSource { get; set; }

    /// <summary>
    /// The character set the bytes of <c>CHARACTER SET NONE</c> columns are read as, by its Firebird name (<c>WIN1252</c>): a value is shown, and a filter and a key are
    /// compared, as text of that set. <see langword="null" />, the default, takes the set the host's own connection string names, and UTF8 where it names none or
    /// <c>NONE</c>. A value whose bytes are no text of the set is shown as bytes.
    /// </summary>
    /// <remarks>Nothing is registered with .NET's encodings, so the host is not changed. A search with <c>~</c> folds the case of ASCII letters alone.</remarks>
    public string? NoneCharacterSet { get; set; }

    /// <summary>The page size a grid opens with: between 1 and <see cref="MaxPageSize" />.</summary>
    public int DefaultPageSize { get; set; } = 50;

    /// <summary>The largest page size a visitor may ask for: between 1 and 5000.</summary>
    public int MaxPageSize { get; set; } = 500;

    /// <summary>The largest value, in bytes, rendered inline before it is offered on demand: between 1 and 64 MiB.</summary>
    public int MaxInlineValueBytes { get; set; } = 512 * 1024;

    /// <summary>The most rows the SQL console returns: between 1 and 10000.</summary>
    public int MaxSqlConsoleRows { get; set; } = 500;

    /// <summary>Above this many rows a count is refused, and the page says that there are more: never negative.</summary>
    public long ExactCountThreshold { get; set; } = 100_000;

    /// <summary>
    /// Lists one more of the application's own Firebird databases under <paramref name="name" />. Listed after <c>default</c>, in the order added.
    /// </summary>
    /// <remarks>
    /// The factory is called once, when the source is first used, with the application's root service provider, and its result is kept for the life of the process. It must
    /// return the application's own instance: the studio never disposes it, and never reads through one of its connections. A data source the container registers
    /// as scoped or transient is refused, and the source is then unavailable, saying why. The Firebird provider has no data source type of its own:
    /// <c>FirebirdClientFactory.Instance.CreateDataSource(connectionString)</c> makes one.
    /// </remarks>
    /// <param name="name">
    /// The source's key, as the URL carries it: a letter or digit, then up to 63 letters, digits, <c>.</c>, <c>_</c> or <c>-</c>; unique, ignoring case, across every
    /// source; and not <c>default</c>.
    /// </param>
    /// <param name="resolve">Returns the application's own data source, whose connections are Firebird connections.</param>
    /// <returns>These options, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="name" /> is null, empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="resolve" /> is null.</exception>
    public FirebirdOptions AddDataSource(string name, Func<IServiceProvider, DbDataSource> resolve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(resolve);

        dataSources.Add(StudioSourceDefinition<DbDataSource, IFirebirdDatabaseSource>.ForDataSource(name, resolve));
        return this;
    }

    /// <summary>
    /// Lists a host-supplied set of Firebird databases under <paramref name="name" />: a database per tenant, say. Listed after the data sources, in the order added. The
    /// factory is called once, with the application's root service provider, and its result is kept for the process; as for <see cref="AddDataSource" />, a database
    /// source the container registers as scoped or transient is refused.
    /// </summary>
    /// <param name="name">The source's key, as for <see cref="AddDataSource" />.</param>
    /// <param name="resolve">Returns the application's own source, usually from the container.</param>
    /// <returns>These options, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="name" /> is null, empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="resolve" /> is null.</exception>
    public FirebirdOptions AddDatabaseSource(string name, Func<IServiceProvider, IFirebirdDatabaseSource> resolve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(resolve);

        databaseSources.Add(StudioSourceDefinition<DbDataSource, IFirebirdDatabaseSource>.ForDatabaseSource(name, resolve));
        return this;
    }

    /// <summary>
    /// Lists one Firebird database file under <paramref name="name" />, opened without a server: Firebird's embedded engine is loaded into this application's process. It
    /// is listed with the sources of <see cref="AddDataSource" />, and read under the same guard as a server's database. The login is <c>SYSDBA</c>, whose password
    /// the embedded engine does not check, so the capabilities and the write policy are what limit who reads what.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Use a copy.</b> While the engine has a file open no other process can open it, and Firebird writes to a file's header even when it only reads it. A file the
    /// engine finds damaged can leave the database unusable to every connection of this process, the application's own included, until all of them are closed.
    /// </para>
    /// <para>
    /// <b>The engine is the host's to bring</b>: the module ships no native code. It must be of the file's generation (Firebird 3.0 reads on-disk structure 12.x, 4.0
    /// reads 13.0, and 5.0 reads 13.0 and 13.1) and built for the process's bitness. <b>One client library serves the whole process</b>: the studio reads through the
    /// first it loaded, and refuses a file that names another. Nothing is opened or loaded before a visitor reaches the source.
    /// </para>
    /// <para>
    /// A failure of the engine ends the application, so the SQL console refuses what it cannot judge for such a file whatever <see cref="ConsoleDataSource" /> gives.
    /// </para>
    /// </remarks>
    /// <param name="name">The source's key, as for <see cref="AddDataSource" />.</param>
    /// <param name="path">The database file's full path, as this application reaches it.</param>
    /// <param name="clientLibrary">
    /// The engine's client library (<c>fbclient.dll</c>, <c>libfbclient.so</c>), by path or by name; <see langword="null" /> for the provider's default name,
    /// <c>fbembed</c>, which Firebird 3.0 and later do not use for it.
    /// </param>
    /// <returns>These options, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="name" /> or <paramref name="path" /> is null, empty or whitespace, or <paramref name="clientLibrary" /> is empty or whitespace.
    /// </exception>
    public FirebirdOptions AddDatabaseFile(string name, string path, string? clientLibrary = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (clientLibrary is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(clientLibrary);
        }

        return AddDataSource(name, _ => FirebirdEmbedded.DataSource(path, clientLibrary));
    }

    /// <summary>Every source named by <see cref="AddDataSource" />, in call order.</summary>
    internal IReadOnlyList<StudioSourceDefinition<DbDataSource, IFirebirdDatabaseSource>> DataSources => dataSources;

    /// <summary>Every source named by <see cref="AddDatabaseSource" />, in call order.</summary>
    internal IReadOnlyList<StudioSourceDefinition<DbDataSource, IFirebirdDatabaseSource>> DatabaseSources => databaseSources;
}
