using Fisher;
using Fisher.Storage;

using JasperFx.MultiTenancy;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Sqlite.Internal.Sql;
using DataStudio.Sqlite.Services.Sources;

namespace DataStudio.Fisher.Services;

/// <summary>How a Fisher store spreads its data over files.</summary>
internal enum FisherTenancyKind
{
    /// <summary>One file; a tenant, if the store has any, is a value in its rows (conjoined) or nothing at all.</summary>
    Single,

    /// <summary>A file per tenant, or a pool of files with tenants co-located in them, named when the store was configured.</summary>
    Separate,

    /// <summary>Tenants - and so files - that come and go while the process runs, from a tenant source.</summary>
    Dynamic,

    /// <summary>A tenancy of the application's own, which the studio does not ask to list its files.</summary>
    Other,
}

/// <summary>How completely a store's tenants were listed.</summary>
internal enum FisherTenantListing
{
    /// <summary>Every file the tenancy or its source names is here.</summary>
    Complete,

    /// <summary>The store's tenants are in a registry whose file, or tenants table, does not exist yet: nothing was created to find out.</summary>
    RegistryNotCreated,

    /// <summary>The registry was given to Fisher as a data source, or under a name the studio cannot read: no connection string to read it with.</summary>
    RegistryNotReadable,

    /// <summary>The registry could not be read this time (it was locked, or malformed).</summary>
    RegistryReadFailed,

    /// <summary>The store's tenants come from a source of the application's own, which the studio does not ask: only what it answers for the default tenant without asking anything is here.</summary>
    SourceNotListed,
}

/// <summary>
/// One database file of a store, as the studio knows it: what names it, which tenants Fisher places in it, whether it exists, and a <see cref="SqliteDatabase" /> to read it through - the
/// SQLite module's own, over the studio's guarded read connection (D52), never a Fisher connection.
/// </summary>
internal sealed class FisherFile
{
    /// <param name="identity">The identity the studio scopes by: stable, never a connection string.</param>
    /// <param name="connectionString">The store's connection string for the file: a secret that stays in here.</param>
    /// <param name="tenantIds">The tenants the tenancy places in this file, in ordinal order; none for a store whose tenants are rows.</param>
    /// <param name="isShared">Whether several tenants share the file.</param>
    /// <param name="isDisabled">Whether the registry has every tenant of the file suspended.</param>
    /// <param name="tenantListComplete">
    /// Whether <paramref name="tenantIds" /> is every tenant that shares the file. <see langword="false" /> for a file of a dynamic listing that is not <see cref="FisherTenantListing.Complete" /> (a source or registry the
    /// studio could not list whole: only the default tenant's file is named, from memory) and for one whose registry was read in part (the cut falls before the rows are grouped by file, so a tenant past it may share
    /// this file and be missing from it), for a file another listed file may be a second spelling of (they share a <see cref="FisherFileKey" />), and for one a tenant that moved is still written to. A file that
    /// says <see langword="false" /> is never "exclusively one tenant's".
    /// </param>
    /// <param name="fixedDatabase">The Fisher database of the file, for a store whose tenancy holds its databases from construction; <see langword="null" /> for a runtime tenant's file.</param>
    /// <param name="fileKey">The file's <see cref="FisherFileKey" />, when the caller has computed it already (a listing computes each once); worked out from the connection string when <see langword="null" />.</param>
    public FisherFile(string identity, string connectionString, IReadOnlyList<string> tenantIds, bool isShared, bool isDisabled, bool tenantListComplete, FisherDatabase? fixedDatabase = null, string? fileKey = null)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(connectionString);
        ArgumentNullException.ThrowIfNull(tenantIds);

        Identity = identity;
        FixedDatabase = fixedDatabase;
        TenantIds = tenantIds;
        IsShared = isShared;
        IsDisabled = isDisabled;
        TenantListComplete = tenantListComplete;
        Key = fileKey ?? FisherFileKey.Of(connectionString);
        Database = new SqliteDatabase(identity, connectionString, null);
    }

    /// <summary>The file's <see cref="FisherFileKey" />: equal (by <see cref="FisherFileKey.Comparer" />) for two spellings of one path.</summary>
    public string Key { get; }

    /// <summary>The identity the studio scopes by.</summary>
    public string Identity { get; }

    /// <summary>The tenants the tenancy places in this file.</summary>
    public IReadOnlyList<string> TenantIds { get; }

    /// <summary>Whether several tenants share the file.</summary>
    public bool IsShared { get; }

    /// <summary>Whether every tenant of the file is suspended in the registry.</summary>
    public bool IsDisabled { get; }

    /// <summary>
    /// Whether <see cref="TenantIds" /> is every tenant that shares the file. <see langword="false" /> where the listing could not name them all (a dynamic listing that is not complete, or a registry read in part), so
    /// that no one may conclude from the list that the file holds one tenant only.
    /// </summary>
    public bool TenantListComplete { get; }

    /// <summary>The database the SQLite pages read: the one object a scope on this file resolves to.</summary>
    public SqliteDatabase Database { get; }

    /// <summary>The file's name without its directory: how the studio names a file in a sentence or a log line, never its path.</summary>
    public string FileName => Database.FileName;

    /// <summary>
    /// Whether the file exists now. A memory database has no file to be missing and counts as existing; a store with no file name at all does not.
    /// </summary>
    public bool Exists => Database.IsInMemory || Database.FileExists;

    /// <summary>
    /// The Fisher database of this file when the store's tenancy holds its databases from the day it was built (one file, or the files named at configuration): the list the tenancy already
    /// held, so that finding it registers nothing. <see langword="null" /> for a runtime tenant's file, whose database Fisher builds when it is asked for.
    /// </summary>
    public FisherDatabase? FixedDatabase { get; }

    /// <summary>Never the connection string.</summary>
    public override string ToString() => "FisherFile " + Identity;
}

/// <summary>What listing a store's files found.</summary>
/// <param name="Kind">How the store spreads its data.</param>
/// <param name="Files">The files, the default tenant's first where there is one.</param>
/// <param name="State">How completely they were listed.</param>
/// <param name="IsTruncated">Whether there are more files than the studio lists.</param>
internal sealed record FisherTenancyListing(FisherTenancyKind Kind, IReadOnlyList<FisherFile> Files, FisherTenantListing State, bool IsTruncated);

/// <summary>
/// Lists a Fisher store's files and their tenants <em>without registering or migrating anything</em>, and finds the tenants that are rows (hard rule 4 and 5's neighbour: nothing here writes).
/// </summary>
/// <remarks>
/// <para>
/// <b>What it calls.</b> A store with one file is read through its tenancy's list of databases; a store with named tenants through that list and its shared files; a dynamic one through its
/// tenant source - a directory's or an in-memory source's listing of what it already holds, and a <em>registry</em> (the tenants table of a SQLite file) <b>by reading that table on the
/// studio's own read connection</b>, never through Fisher's source, whose listing creates the registry file and its table and writes the seed rows. It never calls what registers a tenant
/// with a dynamic tenancy (resolving a database for a tenant, the default database of the tenancy, or its refresh), and never opens a connection of Fisher's.
/// </para>
/// <para>
/// <b>A file a source names but that does not exist</b> - the default tenant's, a tenant nothing has written to - is listed and marked not created, and is never opened. The default tenant is
/// named by asking the source for it, which answers from memory without I/O.
/// </para>
/// <para>
/// A connection string is a secret: it stays in <see cref="FisherFile" />, and a file is named by its file name, its store and its tenant.
/// </para>
/// </remarks>
internal sealed class FisherTenancyReader
{
    /// <summary>The most files one listing returns.</summary>
    internal const int MaxFiles = 1000;

    private readonly IOptions<FisherOptions> options;
    private readonly ILogger<FisherTenancyReader> logger;
    private readonly TimeProvider timeProvider;

    /// <param name="options">The module's options: the budget of a read is <see cref="FisherOptions.QueryTimeout" />.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="timeProvider">The clock of a read's budget; the system's when <see langword="null" />.</param>
    public FisherTenancyReader(IOptions<FisherOptions> options, ILogger<FisherTenancyReader> logger, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        this.options = options;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Whether the store keeps rows per tenant: its event store is conjoined, or a document type registered so far is. Read from the store's configuration; no I/O.
    /// </summary>
    /// <param name="store">The store.</param>
    public static bool KeepsRowsPerTenant(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        StoreOptions storeOptions = store.Options;

        return storeOptions.Events.TenancyStyle == TenancyStyle.Conjoined
            || storeOptions.Schema.AllMappings().Any(static x => x.TenancyStyle == TenancyStyle.Conjoined);
    }

    /// <summary>How the store spreads its data, from its tenancy's type. No I/O.</summary>
    /// <param name="store">The store.</param>
    public static FisherTenancyKind KindOf(IDocumentStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return store.Tenancy switch
        {
            DefaultTenancy => FisherTenancyKind.Single,
            SeparateDatabaseTenancy => FisherTenancyKind.Separate,
            DynamicTenancy => FisherTenancyKind.Dynamic,
            _ => FisherTenancyKind.Other,
        };
    }

    /// <summary>Lists the store's files.</summary>
    /// <param name="storeKey">The store's key, for a log line.</param>
    /// <param name="store">The store.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    public async ValueTask<FisherTenancyListing> ListAsync(string storeKey, IDocumentStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storeKey);
        ArgumentNullException.ThrowIfNull(store);

        switch (store.Tenancy)
        {
            case DefaultTenancy or SeparateDatabaseTenancy:
                // The two tenancies that hold their databases from the day the store was built: this is a list, not a lookup, and registers nothing.
                ITenancy fixedTenancy = store.Tenancy;
                bool single = fixedTenancy is DefaultTenancy;
                HashSet<string> shared = new(fixedTenancy.SharedFiles().Select(static x => x.ConnectionString), StringComparer.Ordinal);
                IReadOnlyList<FisherDatabase> databases = fixedTenancy.AllDatabases();

                // Fisher up to 2.0.0-rc.5 groups its files by the connection string's text, and from rc.6 by the file (fisher#726: its key folds case on Windows only), so a fixed tenancy no longer builds two databases for one file spelled two ways on Windows or Linux. This stays, fail closed, for a path the two keys compare differently (macOS, whose file system ignores case where Fisher's key does not) and for any later Fisher that groups by something finer. There one file spelled two ways is two databases of its own, each listing only its own tenants: neither list is the file's. Two listed
                // files with one key are both "not whole", and both stay listed (each holds the Fisher database it was built from).
                string[] keys = [.. databases.Select(static x => FisherFileKey.Of(x.ConnectionString))];
                HashSet<string> sharedKeys = KeysOfSeveralFiles(keys);

                return new FisherTenancyListing(
                    single ? FisherTenancyKind.Single : FisherTenancyKind.Separate,
                    [.. databases.Select((x, i) => FileOf(x, single ? SingleIdentity(x) : x.Identifier, shared.Contains(x.ConnectionString), keys[i], !sharedKeys.Contains(keys[i])))],
                    FisherTenantListing.Complete,
                    IsTruncated: false);

            case DynamicTenancy dynamic:
                return await ListDynamicAsync(storeKey, dynamic, cancellationToken).ConfigureAwait(false);

            default:
                return new FisherTenancyListing(FisherTenancyKind.Other, [], FisherTenantListing.SourceNotListed, IsTruncated: false);
        }
    }

    /// <summary>
    /// The tenants of <paramref name="file" /> that are values of a tenant column, by the file's own columns, bounded at <see cref="TenantList.MaxListedTenants" />. A file that does not exist
    /// is not opened and answers <see cref="TenantList.Unavailable" />; one that cannot be read answers <see cref="TenantList.Failed" /> (#215: a failure is not "no tenanted table"), logged as event 9801 at its level.
    /// </summary>
    /// <param name="storeKey">The store's key.</param>
    /// <param name="store">The store.</param>
    /// <param name="file">The file.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async ValueTask<TenantList> DiscoverRowTenantsAsync(string storeKey, IDocumentStore store, FisherFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storeKey);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(file);

        if (!file.Exists)
        {
            return TenantList.Unavailable;
        }

        string schemaName = store.Options.DatabaseSchemaName;

        try
        {
            return await Runner().RunAsync(file.Database, connection => FisherTenantQueries.Discover(connection, schemaName), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            string type = exception.GetType().Name;
            logger.TenantIdsUnreadable(storeKey, file.Identity, type);
            return TenantList.Failed;
        }
    }

    private async ValueTask<FisherTenancyListing> ListDynamicAsync(string storeKey, DynamicTenancy tenancy, CancellationToken cancellationToken)
    {
        ITenantSource source = tenancy.Source;
        List<TenantRegistration> registrations = [];
        FisherTenantListing state = FisherTenantListing.Complete;
        bool truncated = false;

        switch (source)
        {
            case DirectoryTenantSource or InMemoryTenantSource:
                // What these two already hold: the directory's files that exist, the tenants registered by hand. Neither writes.
                registrations.AddRange(await source.AllAsync(cancellationToken).ConfigureAwait(false));
                break;

            case MasterTableTenantSource registry:
                // Never AllAsync(): it creates the registry file and its table and writes the seed rows. The table is read on the studio's own connection.
                (state, IReadOnlyList<FisherRegistryRow> rows, truncated) = await ReadRegistryAsync(storeKey, registry, cancellationToken).ConfigureAwait(false);
                registrations.AddRange(rows.Select(static x => new TenantRegistration(x.TenantId, x.ConnectionString, !x.Disabled)));
                break;

            default:
                state = FisherTenantListing.SourceNotListed;
                break;
        }

        // The registry's cut falls before the rows are grouped by file: a tenant past it may share a listed file and be missing from it. A listing that is not complete names only the default tenant's file.
        bool tenantListComplete = state == FisherTenantListing.Complete && !truncated;

        // The default tenant, which a source answers for from memory (its own contract: a lookup with no I/O), so that its file shows as not created when nothing has made it.
        string defaultTenant = JasperFx.StorageConstants.DefaultTenantId;
        if (!registrations.Any(x => string.Equals(x.TenantId, defaultTenant, StringComparison.OrdinalIgnoreCase))
            && TryFindDefault(source, defaultTenant) is { } found)
        {
            registrations.Add(found);
        }

        // Each connection string's key, worked out once for the whole listing.
        Dictionary<string, string> keys = new(StringComparer.Ordinal);
        string KeyOf(string connectionString)
        {
            if (!keys.TryGetValue(connectionString, out string? key))
            {
                keys[connectionString] = key = FisherFileKey.Of(connectionString);
            }

            return key;
        }

        // Where Fisher is already writing a tenant that the listing places elsewhere (or no longer lists): the databases this process has resolved, which the tenancy answers from memory, with no I/O and
        // nothing registered. A tenant that moved (or was dropped) is still written to the file it was resolved to, whatever the source says now, so that file's list is not the file's.
        HashSet<string> writtenToElsewhere = MovedFrom(tenancy, registrations, KeyOf);

        // One file per connection string, as Fisher builds a database per file in a pool of shared ones, and each read through its own string: two spellings of one path are two listed files, never merged (a
        // wrong key must never send a read to another file). Files that share a key are both "not whole", as in the static listing.
        List<IGrouping<string, TenantRegistration>> groups = [.. registrations.Where(static x => !string.IsNullOrEmpty(x.ConnectionString)).GroupBy(static x => x.ConnectionString, StringComparer.Ordinal)];
        HashSet<string> sharedKeys = KeysOfSeveralFiles(groups.Select(x => KeyOf(x.Key)));
        List<FisherFile> files = [];

        foreach (IGrouping<string, TenantRegistration> group in groups)
        {
            string key = KeyOf(group.Key);
            string[] tenants = [.. group.Select(static x => x.TenantId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            files.Add(new FisherFile(
                string.Join('+', tenants),
                group.Key,
                tenants,
                isShared: tenants.Length > 1,
                isDisabled: group.All(static x => !x.IsActive),
                tenantListComplete && !writtenToElsewhere.Contains(key) && !sharedKeys.Contains(key),
                fileKey: key));
        }

        // The default tenant's file first - it is the one a scope with no database resolves to - then by identity.
        files.Sort((left, right) =>
        {
            bool leftDefault = left.TenantIds.Contains(defaultTenant, StringComparer.Ordinal);
            bool rightDefault = right.TenantIds.Contains(defaultTenant, StringComparer.Ordinal);

            return leftDefault != rightDefault
                ? (leftDefault ? -1 : 1)
                : string.Compare(left.Identity, right.Identity, StringComparison.OrdinalIgnoreCase);
        });

        if (files.Count > MaxFiles)
        {
            files.RemoveRange(MaxFiles, files.Count - MaxFiles);
            truncated = true;
        }

        return new FisherTenancyListing(FisherTenancyKind.Dynamic, files, state, truncated);
    }

    /// <summary>
    /// The keys of the files Fisher writes a tenant to that the listing places that tenant elsewhere than: for each database the tenancy has resolved so far (<c>AllDatabases()</c>, which answers from its
    /// cache and resolves, registers and opens nothing), the key of its connection string when the listing puts its tenant under another key, or does not list the tenant at all.
    /// </summary>
    /// <param name="tenancy">The store's dynamic tenancy.</param>
    /// <param name="registrations">What the listing placed.</param>
    /// <param name="keyOf">The listing's memoized <see cref="FisherFileKey.Of" />.</param>
    private static HashSet<string> MovedFrom(DynamicTenancy tenancy, List<TenantRegistration> registrations, Func<string, string> keyOf)
    {
        Dictionary<string, string> listedAt = new(StringComparer.OrdinalIgnoreCase);

        foreach (TenantRegistration registration in registrations.Where(static x => !string.IsNullOrEmpty(x.ConnectionString)))
        {
            listedAt.TryAdd(registration.TenantId, keyOf(registration.ConnectionString));
        }

        HashSet<string> keys = new(FisherFileKey.Comparer);

        foreach (FisherDatabase cached in tenancy.AllDatabases())
        {
            string cachedKey = keyOf(cached.ConnectionString);

            // Copied first: Fisher 2.0.0 (GH-737) appends to a published database's list, under its own lock, when a second tenant of the file registers.
            string[] tenants = [.. cached.TenantIds];

            foreach (string tenantId in tenants)
            {
                if (!listedAt.TryGetValue(tenantId, out string? listedKey) || !FisherFileKey.Comparer.Equals(listedKey, cachedKey))
                {
                    keys.Add(cachedKey);
                }
            }
        }

        return keys;
    }

    private async ValueTask<(FisherTenantListing State, IReadOnlyList<FisherRegistryRow> Rows, bool Truncated)> ReadRegistryAsync(
        string storeKey,
        MasterTableTenantSource registry,
        CancellationToken cancellationToken)
    {
        string? connectionString = registry.Options.ConnectionString;
        string? schemaName = registry.Options.SchemaName;

        // The studio builds the table's name itself and quotes it through the SQLite module; Fisher's own is read only to be sure the two are the same table.
        if (string.IsNullOrWhiteSpace(connectionString)
            || !FisherRegistryQueries.IsRegistryTable(schemaName, registry.QualifiedTableName))
        {
            return (FisherTenantListing.RegistryNotReadable, [], false);
        }

        SqliteDatabase file = new("registry", connectionString, null);
        if (file.IsInMemory)
        {
            return (FisherTenantListing.RegistryNotReadable, [], false);
        }

        // Missing: say so, and make nothing - not the file, not its directory.
        if (!file.FileExists)
        {
            return (FisherTenantListing.RegistryNotCreated, [], false);
        }

        try
        {
            FisherRegistryRead read = await Runner().RunAsync(connectionString, connection => FisherRegistryQueries.Read(connection, schemaName), cancellationToken).ConfigureAwait(false);

            return read.TableExists
                ? (FisherTenantListing.Complete, read.Rows, read.IsTruncated)
                : (FisherTenantListing.RegistryNotCreated, [], false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            string type = exception.GetType().Name;
            logger.TenantRegistryUnreadable(storeKey, type);
            return (FisherTenantListing.RegistryReadFailed, [], false);
        }
    }

    private static TenantRegistration? TryFindDefault(ITenantSource source, string defaultTenant)
    {
        try
        {
            return source.TryFind(defaultTenant, out TenantRegistration? registration) && !string.IsNullOrEmpty(registration?.ConnectionString) ? registration : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A source that cannot answer for the default tenant lists none of it.
            return null;
        }
    }

    private static FisherFile FileOf(FisherDatabase database, string identity, bool shared, string key, bool oneOfItsKey) =>
        new(identity, database.ConnectionString, [.. database.TenantIds.Order(StringComparer.Ordinal)], shared, isDisabled: false, tenantListComplete: oneOfItsKey, fixedDatabase: database, fileKey: key);

    /// <summary>The keys that more than one listed file has: the one rule, for both listings, by which files that may be spellings of one path are not "whole".</summary>
    /// <param name="keys">The key of each listed file.</param>
    private static HashSet<string> KeysOfSeveralFiles(IEnumerable<string> keys)
    {
        HashSet<string> seen = new(FisherFileKey.Comparer);
        HashSet<string> several = new(FisherFileKey.Comparer);

        foreach (string key in keys)
        {
            if (!seen.Add(key))
            {
                several.Add(key);
            }
        }

        return several;
    }

    /// <summary>A store's only file is named by its file name, which is stable and what a person recognizes; a store with no file name at all is <c>Fisher</c>, as Fisher calls it.</summary>
    private static string SingleIdentity(FisherDatabase database)
    {
        SqliteDatabase probe = new(database.Identifier, database.ConnectionString, null);
        string name = probe.FileName;

        return name.Length == 0 ? database.Identifier : name;
    }

    private SqliteStatementRunner Runner() => new(options.Value.QueryTimeout, timeProvider);
}
