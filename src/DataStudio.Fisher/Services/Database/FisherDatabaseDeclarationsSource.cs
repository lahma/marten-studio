using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

using Fisher;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Fisher.Services.Database;

/// <summary>
/// The Fisher module's <see cref="IDatabaseDeclarationsSource" />: every registered store's declarations, read from each store's options by <see cref="FisherStoreShapeReader" />
/// (<c>BuildFeatureSchemas()</c>: names, columns, keys, indexes and foreign keys, never the file's names alone), and nobody's say-so about another store.
/// </summary>
/// <remarks>
/// <para>
/// <b>The store the browsed file belongs to comes first.</b> Its declarations win, so its own <c>fi_events</c> are its own whichever other store declares the same name; another store is consulted only
/// when it could really have put tables in this file, which is when its table prefix (its schema name) is not the browsed store's. Two stores with one prefix cannot share a file without sharing
/// their tables, so the second keeps its own files.
/// </para>
/// <para>
/// <b>Fail closed, file by file.</b> A store that will not build, or whose declarations throw, is a store whose tables would all read as the application's - rows included. So the browsed store's failure
/// is a failure of the classification of its files, named after the store (its key is in the visitor's own scope already), the exception's type said and never its words. Another store's failure is
/// no failure of this file's: it is not consulted, or, when only its declarations are unreadable, its prefix still keeps what it names out of a raw read.
/// </para>
/// <para>
/// <b>Nothing connects.</b> Only options are read: no file is opened, no tenant registered and no table created (D54, hard rule 14's neighbour). The own schemas are the settings' <c>BrowsableSchemas</c>
/// (<c>main</c>), so both reads answer the same schemas whichever file a scope resolved to.
/// </para>
/// <para>
/// <b>Remembered only while it is still true.</b> Fisher learns document types lazily, as other stores do: the count of mappings a store holds is the fingerprint a remembered read is checked
/// against on every call. Scoped: the memory is the circuit's.
/// </para>
/// <para>
/// <b>Another store's identity is never shown.</b> A second store in the same file (a different schema name) owns its tables, so they are classified as its and never read raw; this source answers
/// for it that the visitor may neither see its key nor read its rows, without asking a policy, and says so in a sentence of its own (<see cref="FisherWords.OtherStoreTable" />), never that a policy
/// refused. A host that wants a visitor to read another store's flat tables here is a later, deliberate decision.
/// </para>
/// </remarks>
internal sealed class FisherDatabaseDeclarationsSource : IDatabaseDeclarationsSource
{
    private readonly FisherStoreRegistry registry;
    private readonly IServiceProvider provider;
    private readonly IDatabaseSettings settings;

    private readonly ConcurrentDictionary<string, (string Fingerprint, DatabaseDeclarations Declarations)> remembered = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="registry">The stores the application registered.</param>
    /// <param name="provider">What the stores are resolved from.</param>
    /// <param name="settings">The module's settings, whose <c>BrowsableSchemas</c> are the own schemas.</param>
    public FisherDatabaseDeclarationsSource(FisherStoreRegistry registry, IServiceProvider provider, IDatabaseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(settings);

        this.registry = registry;
        this.provider = provider;
        this.settings = settings;
    }

    /// <inheritdoc />
    public DatabaseDeclarations Read(ResolvedSource resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        return Declare(KeyOf(resolved), remember: true);
    }

    /// <inheritdoc />
    public DatabaseDeclarations Read(IStudioSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        return source is FisherSource fisher
            ? Declare(fisher.Fisher.Key, remember: true)
            : throw new ArgumentException(FisherWords.NotAFisherSource, nameof(source));
    }

    /// <inheritdoc />
    public DatabaseDeclarations ReadUncached(ResolvedSource resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        return Declare(KeyOf(resolved), remember: false);
    }

    /// <inheritdoc />
    /// <remarks>Every other store in the classifier: identity hidden and rows refused, with no policy asked (see the class remarks).</remarks>
    public Task<IReadOnlyDictionary<string, DatabaseStoreAccess>> OtherSourcesAsync(
        ResolvedSource resolved,
        IDatabaseObjectClassifier classifier,
        bool capabilityEnabled,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(classifier);

        string resolvedKey = KeyOf(resolved);
        Dictionary<string, DatabaseStoreAccess> others = new(StringComparer.OrdinalIgnoreCase);

        foreach (StoreDeclarations store in classifier.Stores)
        {
            if (!string.Equals(store.StoreKey, resolvedKey, StringComparison.OrdinalIgnoreCase))
            {
                others[store.StoreKey] = new DatabaseStoreAccess(
                    IdentityVisible: false,
                    DatabaseRowAccess.Refused(DatabaseRefusal.StoreOwned, FisherWords.OtherStoreTable));
            }
        }

        return Task.FromResult<IReadOnlyDictionary<string, DatabaseStoreAccess>>(others);
    }

    private static string KeyOf(ResolvedSource resolved) => resolved.Source.Key;

    private DatabaseDeclarations Declare(string resolvedKey, bool remember)
    {
        if (registry.Find(resolvedKey) is not { } own)
        {
            throw new ArgumentException(FisherWords.NotAFisherSource, nameof(resolvedKey));
        }

        // The store the browsed file belongs to comes first and must build: if it does not, its own files cannot be classified, and that is all it costs.
        StoreAvailability ownAvailability = registry.TryResolve(own, provider, out IDocumentStore? ownStore);

        if (!ownAvailability.IsAvailable || ownStore is null)
        {
            return new DatabaseDeclarations(null, [], FisherWords.OtherStoreNotBuiltNamed(own.Key, ownAvailability.Message ?? FisherWords.UnknownReason));
        }

        // Another store is consulted only for names it would really put in this file. Its files are not known without listing them, which is I/O; its prefix is: two stores with one prefix cannot share
        // a file without sharing their tables, so a store with the resolved store's prefix keeps its own files and is not consulted, and one with another prefix may share this one and is. A store
        // that will not build says nothing about this file (its prefix is not known), and fails only the files of its own.
        string ownPrefix = FisherSqlText.Prefix(ownStore.Options.DatabaseSchemaName);
        List<(FisherStoreRegistration Registration, IDocumentStore Store)> stores = [(own, ownStore)];

        foreach (FisherStoreRegistration each in registry.Registrations())
        {
            if (string.Equals(each.Key, own.Key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (registry.TryResolve(each, provider, out IDocumentStore? store).IsAvailable
                && store is not null
                && !string.Equals(FisherSqlText.Prefix(store.Options.DatabaseSchemaName), ownPrefix, StringComparison.OrdinalIgnoreCase))
            {
                stores.Add((each, store));
            }
        }

        string print = Fingerprint(stores);

        if (remember && remembered.TryGetValue(resolvedKey, out (string Fingerprint, DatabaseDeclarations Declarations) cached) && cached.Fingerprint == print)
        {
            return cached.Declarations;
        }

        List<StoreDeclarations> declared = [];
        List<string> prefixes = [];

        foreach ((FisherStoreRegistration registration, IDocumentStore store) in stores)
        {
            FisherStoreShape shape;

            try
            {
                shape = FisherStoreShapeReader.Read(store);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                if (ReferenceEquals(store, ownStore))
                {
                    return new DatabaseDeclarations(null, [], FisherWords.DeclarationsUnreadable(registration.Key, exception.GetType().Name));
                }

                // Another store whose declarations cannot be read: what its prefix names is still its, and never read raw, though it declares nothing here.
                prefixes.Add(FisherSqlText.Prefix(store.Options.DatabaseSchemaName));
                continue;
            }

            declared.Add(new StoreDeclarations(registration.Key, shape.Declarations));
            prefixes.Add(shape.Prefix);
        }

        // Where two stores declare one name the store of the browsed file wins: it is first.
        DatabaseDeclarations result = new(
            new FisherObjectClassifier(declared, prefixes),
            [.. settings.BrowsableSchemas.Where(static x => !SqliteDescriptor.IsSystemSchema(x))],
            null);

        if (remember)
        {
            remembered[resolvedKey] = (print, result);
        }

        return result;
    }

    /// <summary>What a remembered classification is checked against: each store's key and how many document types it has mapped, which only grows.</summary>
    private static string Fingerprint(List<(FisherStoreRegistration Registration, IDocumentStore Store)> stores)
    {
        StringBuilder print = new();

        foreach ((FisherStoreRegistration registration, IDocumentStore store) in stores)
        {
            print.Append(registration.Key).Append(':')
                .Append(store.Options.Schema.AllMappings().Count.ToString(CultureInfo.InvariantCulture))
                .Append(';');
        }

        return print.ToString();
    }
}
