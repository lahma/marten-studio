using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Schema;

namespace DataStudio.Postgres.Services.Database;

/// <summary>
/// Says whose each database object is - Marten's, in which of four ways, or somebody else's - and which
/// objects the browser must not show at all.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every registered store at once.</b> The classifier is built from the declarations of every store the
/// registry can build (<c>MartenStoreRegistry.Registrations(bool)</c> with ancillary stores
/// included, whatever <c>IncludeAncillaryStores</c> says), because another
/// store's table in a shared database is Marten's table, and labelling it "Other" would hand its rows to a
/// raw reader that knows nothing of its tenancy or soft delete. The declarations are read from options
/// only; no store's databases are enumerated. When two stores declare the same object the first
/// registration wins - the default store first, as the registry orders them.
/// </para>
/// <para>
/// <b>A hidden type is not "Other", it is absent.</b> A table whose document type
/// <c>IsDocumentTypeVisible</c> hides answers <see langword="null" />, and so
/// does everything that is only about it - its triggers, a sequence one of its columns owns, and the
/// per-type <c>mt_upsert_</c>/<c>mt_insert_</c>/<c>mt_update_</c>/<c>mt_overwrite_</c> functions an older Marten
/// left beside it. A definition anybody else wrote that names its table is refused rather than shown. Its
/// indexes and partitions never reach a list anyway (indexes are read per relation, partitions are rolled
/// up), and the foreign keys into and out of it are dropped where they are assembled. A view that reads it
/// is still listed, because the view is somebody's object, but its rows are refused
/// (<see cref="DatabaseRefusal.HiddenDependency" />).
/// </para>
/// <para>
/// <b>The order of the rules is the design.</b> A declared document table (visible or hidden) and a
/// declared event table are recognised first; then any <c>mt_</c>-prefixed name in any schema is Marten's
/// infrastructure - <c>mt_hilo</c>, <c>mt_tenant_databases</c> (which holds tenant connection strings),
/// <c>mt_tenant_partitions</c>, an <c>mt_doc_*</c> table no store registers, the <c>mt_</c> functions and
/// sequences; then a declared projection or extended object. What is left is "Other", with an optional
/// hint recognised from the name. Matching is case-insensitive, which errs towards "Marten's" - the safe
/// direction for a rule whose job is to keep Marten's rows from being read raw.
/// </para>
/// <para>
/// <b>What it cannot see.</b> A feature added with <c>StoreOptions.Storage.Add(IFeatureSchema)</c> is
/// reachable only through Marten's internal <c>AllActiveFeatures</c>, which applies migrations (hard rule
/// 14). Its objects are Marten's here only if their names start with <c>mt_</c>.
/// </para>
/// </remarks>
internal sealed class DatabaseObjectClassifier : IDatabaseObjectClassifier
{
    /// <summary>The prefix every Marten-created object name carries.</summary>
    internal const string MartenPrefix = "mt_";

    /// <summary>The event store's global sequence; its per-tenant siblings carry a tenant id after it.</summary>
    internal const string EventSequence = "mt_events_sequence";

    /// <summary>The prefix of every Marten document table's name.</summary>
    internal const string DocumentTablePrefix = "mt_doc_";

    /// <summary>
    /// The prefixes of the per-type functions older Marten versions created beside a document table, each
    /// followed by the type's alias (Marten's <c>SchemaConstants</c>).
    /// </summary>
    internal static readonly IReadOnlyList<string> PerTypeRoutinePrefixes = ["mt_upsert_", "mt_insert_", "mt_update_", "mt_overwrite_"];

    private readonly Dictionary<string, (string StoreKey, StoreDeclaredObject Declared)> declared =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> hiddenTables = new(StringComparer.OrdinalIgnoreCase);

    private readonly bool hidesDocumentTypes;

    /// <summary>Builds the classifier from every store's declarations.</summary>
    /// <param name="stores">Every registered store's declarations, the default store first.</param>
    /// <param name="hidesDocumentTypes">
    /// Whether the host set <c>IsDocumentTypeVisible</c> at all - which means a
    /// document type Marten has not learned yet may be one it hides (see <see cref="MayHideDocumentTypes" />).
    /// </param>
    public DatabaseObjectClassifier(IReadOnlyList<StoreDeclarations> stores, bool hidesDocumentTypes = false)
    {
        ArgumentNullException.ThrowIfNull(stores);

        Stores = stores;
        this.hidesDocumentTypes = hidesDocumentTypes;

        foreach (StoreDeclarations store in stores)
        {
            foreach ((string key, StoreDeclaredObject value) in store.Declarations.Objects)
            {
                if (value is { Kind: StoreObjectKind.DocumentTable, Visible: false })
                {
                    // Hidden in any store is hidden: one store's visible type and another's hidden type
                    // sharing a table is a configuration nobody means, and the conservative answer wins.
                    hiddenTables.Add(key);
                }

                declared.TryAdd(key, (store.StoreKey, value));
            }
        }
    }

    /// <summary>The stores it was built from.</summary>
    public IReadOnlyList<StoreDeclarations> Stores { get; }

    /// <summary>Every hidden document type's table, as <c>schema.table</c>.</summary>
    public IReadOnlyCollection<string> HiddenTables => hiddenTables;

    /// <summary>
    /// Whether any document type may be hidden from the studio: one is known to be, or the host set
    /// <c>IsDocumentTypeVisible</c> at all.
    /// </summary>
    /// <remarks>
    /// The second half matters because Marten learns document types lazily: a type that was never
    /// registered with <c>Schema.For&lt;T&gt;()</c> and that nothing in this process has touched yet is not
    /// among <c>AllKnownDocumentTypes()</c>, so its table is not known to be hidden even when it is. Every
    /// rule that exists only to protect hidden types - a view that calls a function, a view over a document
    /// table nobody declared - applies whenever hiding is configured, and not only when a hidden type is
    /// already known.
    /// </remarks>
    public bool MayHideDocumentTypes => hidesDocumentTypes || hiddenTables.Count > 0;

    /// <summary>Whether <paramref name="schema" />.<paramref name="name" /> is a hidden document type's table.</summary>
    public bool IsHiddenTable(string schema, string name) => hiddenTables.Contains(SchemaKey.For(schema, name));

    /// <summary>
    /// Whether <paramref name="schema" />.<paramref name="name" /> is named like a Marten document table
    /// that no registered store declares - a stale table, or a type Marten has not learned yet.
    /// </summary>
    public bool IsUndeclaredDocumentTable(string schema, string name) =>
        name.StartsWith(DocumentTablePrefix, StringComparison.OrdinalIgnoreCase)
        && !declared.ContainsKey(SchemaKey.For(schema, name));

    /// <summary>
    /// Whether some registered store declares a document table called <paramref name="name" />, in any schema - what
    /// an unqualified name in a statement can be checked against, when its <c>search_path</c> is not known.
    /// </summary>
    public bool DeclaresDocumentTableNamed(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        foreach ((string key, (string _, StoreDeclaredObject value)) in declared)
        {
            if (value.Kind == StoreObjectKind.DocumentTable
                && key.Length > name.Length
                && key[^(name.Length + 1)] == '.'
                && key.EndsWith(name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whose one relation is, or <see langword="null" /> when the browser must not show it at all.
    /// </summary>
    public DatabaseObjectOwnership? ClassifyRelation(string schema, string name)
    {
        string key = SchemaKey.For(schema, name);

        if (hiddenTables.Contains(key))
        {
            return null;
        }

        if (declared.TryGetValue(key, out var found))
        {
            switch (found.Declared.Kind)
            {
                case StoreObjectKind.DocumentTable:
                    return new DatabaseObjectOwnership(DatabaseObjectOwner.StoreDocument, found.StoreKey, found.Declared.Alias);

                case StoreObjectKind.EventTable:
                    return new DatabaseObjectOwnership(DatabaseObjectOwner.StoreEventStore, found.StoreKey);
            }
        }

        if (IsMartenName(name))
        {
            return new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure, found.StoreKey);
        }

        if (found.Declared is { Kind: StoreObjectKind.Infrastructure })
        {
            return new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure, found.StoreKey);
        }

        if (found.Declared is { Kind: StoreObjectKind.ProjectionOrExtendedTable })
        {
            return new DatabaseObjectOwnership(DatabaseObjectOwner.StoreProjectionOrExtended, found.StoreKey);
        }

        return Other(schema, name);
    }

    /// <summary>
    /// Whether <paramref name="schema" />.<paramref name="name" /> is one of a hidden document type's own
    /// functions: <c>mt_upsert_&lt;alias&gt;</c>, <c>mt_insert_</c>, <c>mt_update_</c> or <c>mt_overwrite_</c>
    /// beside a hidden type's <c>mt_doc_&lt;alias&gt;</c> table.
    /// </summary>
    /// <remarks>
    /// Marten 9 writes documents with inline SQL and creates none of these, but a database a Marten 7 or 8
    /// store once wrote to keeps them - and each one's name is the type's alias, its arguments list the
    /// type's duplicated fields, and its body names the hidden table. So a hidden type's functions are as
    /// absent as its table: from every list, every count, and every definition.
    /// </remarks>
    public bool IsHiddenRoutine(string schema, string name)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(name);

        foreach (string prefix in PerTypeRoutinePrefixes)
        {
            if (name.Length > prefix.Length && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return IsHiddenTable(schema, DocumentTablePrefix + name[prefix.Length..]);
            }
        }

        return false;
    }

    /// <summary>
    /// Every hidden table's <c>schema.table</c> key, and beside each the <c>schema.function</c> names of the
    /// per-type functions an older Marten would have created for it - what the overview's count query
    /// leaves out, so that it counts exactly what the lists show.
    /// </summary>
    public IReadOnlyList<string> HiddenTablesAndRoutines()
    {
        List<string> names = [];

        foreach (string key in hiddenTables)
        {
            names.Add(key);

            int dot = key.LastIndexOf('.');
            string table = dot >= 0 ? key[(dot + 1)..] : key;

            if (dot < 0 || !table.StartsWith(DocumentTablePrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string alias = table[DocumentTablePrefix.Length..];

            foreach (string prefix in PerTypeRoutinePrefixes)
            {
                names.Add(key[..(dot + 1)] + prefix + alias);
            }
        }

        return names;
    }

    /// <summary>
    /// Whether <paramref name="text" /> - a routine's or a trigger's definition - names a hidden type's
    /// table, qualified or not, quoted or not: its name alone, <c>mt_doc_&lt;alias&gt;</c>, is distinctive
    /// enough to look for anywhere, and a body that relies on its <c>search_path</c> names it unqualified.
    /// </summary>
    public bool MentionsHiddenTable(string? text)
    {
        if (string.IsNullOrEmpty(text) || hiddenTables.Count == 0)
        {
            return false;
        }

        foreach (string key in hiddenTables)
        {
            int dot = key.IndexOf('.', StringComparison.Ordinal);
            string table = dot >= 0 ? key[(dot + 1)..] : key;

            if (table.Length > 0 && text.Contains(table, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whose one function, procedure, aggregate or window function is, or <see langword="null" /> when the
    /// browser must not show it at all: one of a hidden type's own functions (<see cref="IsHiddenRoutine" />).
    /// </summary>
    public DatabaseObjectOwnership? ClassifyRoutine(string schema, string name)
    {
        if (IsHiddenRoutine(schema, name))
        {
            return null;
        }

        declared.TryGetValue(SchemaKey.For(schema, name), out var found);

        if (IsMartenName(name))
        {
            return new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure, found.StoreKey);
        }

        return found.Declared is { Kind: StoreObjectKind.Function }
            ? new DatabaseObjectOwnership(DatabaseObjectOwner.StoreProjectionOrExtended, found.StoreKey)
            : Other(schema, name);
    }

    /// <summary>
    /// Whose one sequence is, or <see langword="null" /> when the browser must not list it: a per-tenant
    /// event sequence (its name is a tenant id), or a sequence owned by a hidden type's column.
    /// </summary>
    /// <param name="schema">The sequence's schema.</param>
    /// <param name="name">The sequence's name.</param>
    /// <param name="ownerSchema">The owning table's schema, when a column owns it.</param>
    /// <param name="ownerTable">The owning table, when a column owns it.</param>
    public DatabaseObjectOwnership? ClassifySequence(string schema, string name, string? ownerSchema, string? ownerTable)
    {
        if (IsPerTenantEventSequence(name))
        {
            return null;
        }

        if (ownerSchema is not null && ownerTable is not null && IsHiddenTable(ownerSchema, ownerTable))
        {
            return null;
        }

        declared.TryGetValue(SchemaKey.For(schema, name), out var found);

        if (IsMartenName(name))
        {
            return new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure, found.StoreKey);
        }

        if (found.Declared is { Kind: StoreObjectKind.Sequence })
        {
            return new DatabaseObjectOwnership(DatabaseObjectOwner.StoreProjectionOrExtended, found.StoreKey);
        }

        // An identity or serial column's sequence belongs with its table: one on a projection's table is
        // Marten-managed, one on the host's table is the host's.
        if (ownerSchema is not null && ownerTable is not null
            && ClassifyRelation(ownerSchema, ownerTable) is { IsStore: true } owner)
        {
            return owner with { Alias = null };
        }

        return Other(schema, name);
    }

    /// <summary>
    /// Whose one trigger is - by its own name, not its table's, since a trigger a host put on a Marten
    /// table is the host's - or <see langword="null" /> when its table is hidden.
    /// </summary>
    public DatabaseObjectOwnership? ClassifyTrigger(string schema, string table, string name)
    {
        if (IsHiddenTable(schema, table))
        {
            return null;
        }

        return IsMartenName(name)
            ? new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure)
            : Other(schema, name);
    }

    /// <summary>Whose one type is. Marten declares no types of its own, so only the <c>mt_</c> rule applies.</summary>
    public static DatabaseObjectOwnership ClassifyType(string schema, string name) =>
        IsMartenName(name)
            ? new DatabaseObjectOwnership(DatabaseObjectOwner.StoreInfrastructure)
            : Other(schema, name);

    /// <summary>Whether a sequence name is one of <c>mt_events_sequence_&lt;tenant&gt;</c>.</summary>
    public static bool IsPerTenantEventSequence(string name) =>
        name.Length > EventSequence.Length + 1
        && name.StartsWith(EventSequence + "_", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    DatabaseObjectOwnership IDatabaseObjectClassifier.ClassifyType(string schema, string name) => ClassifyType(schema, name);

    /// <inheritdoc />
    bool IDatabaseObjectClassifier.IsPerTenantEventSequence(string name) => IsPerTenantEventSequence(name);

    /// <inheritdoc />
    bool IDatabaseObjectClassifier.IsEventSequence(string name) => string.Equals(name, EventSequence, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a name carries Marten's prefix.</summary>
    public static bool IsMartenName(string name) => name.StartsWith(MartenPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A neutral "recognised by name" hint for an object nobody here owns, or <see langword="null" />.
    /// </summary>
    /// <remarks>
    /// A guess from a naming convention, shown as one: nothing about the object is changed by it, and a
    /// table that happens to be called <c>qrtz_triggers</c> is labelled as if Quartz.NET made it.
    /// </remarks>
    public static string? RecognisedAs(string schema, string name)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(name);

        if (string.Equals(schema, "hangfire", StringComparison.OrdinalIgnoreCase))
        {
            return "Hangfire";
        }

        if (name.StartsWith("qrtz_", StringComparison.OrdinalIgnoreCase))
        {
            return "Quartz.NET";
        }

        if (name.StartsWith("wolverine_", StringComparison.OrdinalIgnoreCase))
        {
            return "Wolverine";
        }

        if (string.Equals(name, "__EFMigrationsHistory", StringComparison.OrdinalIgnoreCase))
        {
            return "EF Core";
        }

        if (string.Equals(name, "flyway_schema_history", StringComparison.OrdinalIgnoreCase))
        {
            return "Flyway";
        }

        return null;
    }

    private static DatabaseObjectOwnership Other(string schema, string name) =>
        new(DatabaseObjectOwner.Other, RecognisedAs: RecognisedAs(schema, name));
}
