using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Schema;

namespace DataStudio.Fisher.Services.Database;

/// <summary>
/// Says whose each object of a SQLite file is - a Fisher store's, in which of four ways, or the application's - from what every registered store declares (<see cref="FisherStoreShapeReader" />)
/// and from the prefix Fisher gives its tables (D27's rule: a store's own tables are never read raw).
/// </summary>
/// <remarks>
/// <para>
/// <b>The order of the rules is the design.</b> An object a registered store declares is that store's, in the way it declares it: a document table (with its alias), an event table, a table a projection
/// declares (a <em>flat table</em>, the store's but browsable: it has no Fisher prefix, so no name rule could find it), or bookkeeping - the rest of the event store, the full-text objects and their shadow
/// tables, a view and a trigger. A name with the Fisher prefix (<c>fi_</c>, or a registered store's <c>&lt;schema&gt;_fi_</c>) that no store declares any more is bookkeeping too, and never read raw: a
/// document table among them is <em>left over by a removed Fisher type</em>. Anything else is the application's. Matching ignores case, which errs towards "the store's" - the safe direction.
/// </para>
/// <para>
/// <b>The store of the browsed file first</b>: the stores it is built from are that store's declarations followed by those of the stores that could share its file
/// (<see cref="FisherDatabaseDeclarationsSource" />), and where two declare one name the first wins. Another store's table in a shared file is that store's, and labelling it "other" would hand
/// its rows to a raw reader that knows nothing of its tenancy. SQLite has no routines, sequences or types of its own and no hidden document type, so those answers are fixed.
/// </para>
/// </remarks>
internal sealed class FisherObjectClassifier : IDatabaseObjectClassifier
{
    /// <summary>The prefix of every table of the default schema.</summary>
    internal const string DefaultPrefix = "fi_";

    private static readonly DatabaseObjectOwnership Other = new(DatabaseObjectOwner.Other);

    private readonly Dictionary<string, (string StoreKey, StoreDeclaredObject Declared)> declared = new(StringComparer.OrdinalIgnoreCase);
    private readonly string[] prefixes;

    /// <summary>Builds the classifier from every store's declarations.</summary>
    /// <param name="stores">Every registered store's declarations, the default store first.</param>
    /// <param name="prefixes">Every registered store's table prefix.</param>
    public FisherObjectClassifier(IReadOnlyList<StoreDeclarations> stores, IReadOnlyCollection<string> prefixes)
    {
        ArgumentNullException.ThrowIfNull(stores);
        ArgumentNullException.ThrowIfNull(prefixes);

        Stores = stores;
        this.prefixes = [.. prefixes.Append(DefaultPrefix).Distinct(StringComparer.OrdinalIgnoreCase)];

        foreach (StoreDeclarations store in stores)
        {
            foreach ((string key, StoreDeclaredObject value) in store.Declarations.Objects)
            {
                declared.TryAdd(key, (store.StoreKey, value));
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<StoreDeclarations> Stores { get; }

    /// <inheritdoc />
    public IReadOnlyCollection<string> HiddenTables => [];

    /// <inheritdoc />
    public bool MayHideDocumentTypes => false;

    /// <inheritdoc />
    public bool IsHiddenTable(string schema, string name) => false;

    /// <inheritdoc />
    public bool IsUndeclaredDocumentTable(string schema, string name) =>
        DocumentPrefix(name) is not null && !declared.ContainsKey(SchemaKey.For(schema, name));

    /// <inheritdoc />
    public bool DeclaresDocumentTableNamed(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        foreach ((_, (_, StoreDeclaredObject value)) in declared)
        {
            if (value.Kind == StoreObjectKind.DocumentTable && string.Equals(value.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public DatabaseObjectOwnership? ClassifyRelation(string schema, string name)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(name);

        if (declared.TryGetValue(SchemaKey.For(schema, name), out (string StoreKey, StoreDeclaredObject Declared) found))
        {
            return found.Declared.Kind switch
            {
                StoreObjectKind.DocumentTable => new DatabaseObjectOwnership(DatabaseObjectOwner.StoreDocument, found.StoreKey, found.Declared.Alias),
                StoreObjectKind.EventTable => new DatabaseObjectOwnership(DatabaseObjectOwner.StoreEventStore, found.StoreKey),
                StoreObjectKind.ProjectionOrExtendedTable => new DatabaseObjectOwnership(DatabaseObjectOwner.StoreProjectionOrExtended, found.StoreKey),
                _ => new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure, found.StoreKey),
            };
        }

        if (!HasFisherPrefix(name))
        {
            return Other;
        }

        // A name Fisher gave, that no store consulted declares: bookkeeping, never read raw - and it says what it is, a document table or any other object (a removed tag type's table), except the
        // tenant registry's table, which Fisher gives the prefix too and which is no leftover.
        return new DatabaseObjectOwnership(
            DatabaseObjectOwner.StoreInfrastructure,
            RecognisedAs: IsRegistryName(name) ? null : FisherWords.LeftOverByRemovedType);
    }

    /// <inheritdoc />
    public bool IsHiddenRoutine(string schema, string name) => false;

    /// <inheritdoc />
    public IReadOnlyList<string> HiddenTablesAndRoutines() => [];

    /// <inheritdoc />
    public bool MentionsHiddenTable(string? text) => false;

    /// <inheritdoc />
    public DatabaseObjectOwnership? ClassifyRoutine(string schema, string name) => Other;

    /// <inheritdoc />
    public DatabaseObjectOwnership? ClassifySequence(string schema, string name, string? ownerSchema, string? ownerTable) => Other;

    /// <inheritdoc />
    /// <remarks>By its own name and not its table's: a trigger the host put on a Fisher table is the host's.</remarks>
    public DatabaseObjectOwnership? ClassifyTrigger(string schema, string table, string name)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(name);

        return declared.TryGetValue(SchemaKey.For(schema, name), out (string StoreKey, StoreDeclaredObject Declared) found)
            ? new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure, found.StoreKey)
            : HasFisherPrefix(name) ? new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure) : Other;
    }

    /// <inheritdoc />
    public DatabaseObjectOwnership ClassifyType(string schema, string name) => Other;

    /// <inheritdoc />
    public bool IsPerTenantEventSequence(string name) => false;

    /// <inheritdoc />
    public bool IsEventSequence(string name) => false;

    /// <summary>Whether a name carries the prefix of Fisher's tables, the default one or a registered store's.</summary>
    /// <param name="name">The object's name.</param>
    public bool HasFisherPrefix(string name)
    {
        foreach (string prefix in prefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a name is a tenant registry's table by its shape: a store's prefix and <c>tenants</c>.</summary>
    private bool IsRegistryName(string name)
    {
        foreach (string prefix in prefixes)
        {
            if (string.Equals(name, prefix + "tenants", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The prefix of the document family the name carries (<c>fi_doc_</c>), or <see langword="null" />.</summary>
    private string? DocumentPrefix(string name)
    {
        foreach (string prefix in prefixes)
        {
            string family = prefix + FisherStoreShape.DocumentFamily;

            if (name.Length > family.Length && name.StartsWith(family, StringComparison.OrdinalIgnoreCase))
            {
                return family;
            }
        }

        return null;
    }
}
