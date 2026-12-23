using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// Remembers what the engine's <see cref="IDatabaseCatalogSource" /> read for the database browser, and decides what still has to be read.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every read is the source's, in the engine's own read guard</b> (on Postgres a read-only transaction pinned to <c>pg_catalog</c>, with the
/// studio's <c>QueryTimeout</c> and <c>SqlConsoleRole</c>): the browser sees exactly as far as the console does, and a table the role cannot
/// select from is listed as not readable rather than read.
/// </para>
/// <para>
/// <b>Cached for sixty seconds, shared by every circuit.</b> <see cref="CatalogCache{TValue}" />, keyed by
/// the database's identity, the identity of the reading guard (<see cref="IDatabaseEngine.ReadIdentity" />: the role), the part and the schema set - never by the visitor. What differs per
/// visitor is the gate, and the gate is applied <em>after</em> the cache: a cached answer is a fact about
/// the database, filtered afresh for whoever asks. A failed read is not cached, and neither is a
/// name-filtered one: a filter is typed, one keystroke at a time, and each distinct string would otherwise
/// be an entry of up to <see cref="ListCap" /> rows per kind, kept until the cache overflowed.
/// </para>
/// <para>
/// <b>Nothing here migrates.</b> A source reads for a read and nothing touches <c>AllObjects()</c>,
/// <c>AllSchemaNames()</c> or any Weasel migration (AGENTS.md hard rule 14);
/// <c>DatabaseNoDdlLiveTests</c> holds every service method to that, live.
/// </para>
/// </remarks>
internal sealed class DatabaseCatalog
{
    /// <summary>
    /// How many objects of one kind a read takes before it stops and says there were more. A list shows
    /// fewer; the overview's counts are read by a count query of their own and never depend on it.
    /// </summary>
    internal const int ListCap = DatabaseBrowserLimits.ListCap;

    private const char Separator = '\u001f';

    private readonly IDatabaseCatalogSource source;
    private readonly IDatabaseEngine engine;

    private readonly CatalogCache<IReadOnlyList<CatalogSchema>> schemas = new();
    private readonly CatalogCache<CatalogList<CatalogRelation>> relations = new();
    private readonly CatalogCache<CatalogList<CatalogRoutine>> routines = new();
    private readonly CatalogCache<CatalogList<CatalogTrigger>> triggers = new();
    private readonly CatalogCache<CatalogList<CatalogSequence>> sequences = new();
    private readonly CatalogCache<CatalogList<CatalogType>> types = new();
    private readonly CatalogCache<CatalogList<CatalogForeignKey>> foreignKeys = new();
    private readonly CatalogCache<CatalogList<CatalogViewDependency>> viewDependencies = new();
    private readonly CatalogCache<CatalogList<CatalogViewReference>> viewReferences = new();
    private readonly CatalogCache<IReadOnlyList<CatalogObjectCount>> counts = new();
    private readonly CatalogCache<CatalogRelationDetail?> details = new();
    private readonly CatalogCache<CatalogList<CatalogPackage>> packages = new();
    private readonly CatalogCache<CatalogList<CatalogException>> exceptions = new();
    private readonly CatalogCache<CatalogUses?> uses = new();

    public DatabaseCatalog(IDatabaseCatalogSource source, IDatabaseEngine engine)
    {
        this.source = source;
        this.engine = engine;
    }

    /// <summary>
    /// How many objects of one kind one list read takes: <see cref="ListCap" />, or a smaller number a
    /// test sets to prove that nothing but the list itself depends on it.
    /// </summary>
    internal int ReadCap { get; set; } = ListCap;

    /// <summary>
    /// How many list reads the cache holds, over every kind. A test reads it to prove that a name-filtered
    /// read is never cached.
    /// </summary>
    internal int CachedListEntries =>
        relations.Count + routines.Count + triggers.Count + sequences.Count + types.Count + packages.Count + exceptions.Count;

    /// <summary>Every schema of the database, as the reading role sees them.</summary>
    public async Task<IReadOnlyList<CatalogSchema>> SchemasAsync(
        IStudioDatabase database,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);

        string key = Key(database, "schemas");

        if (schemas.TryGet(key, out IReadOnlyList<CatalogSchema> cached))
        {
            return cached;
        }

        IReadOnlyList<CatalogSchema> read = await source.ReadSchemasAsync(database, cancellationToken).ConfigureAwait(false);

        schemas.Set(key, read);

        return read;
    }

    /// <summary>
    /// The asked-for parts of the catalog within <paramref name="schemaSet" />, from the cache where it
    /// has them and in one transaction for the rest.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schemaSet">The schemas the gate allows; nothing outside them is read.</param>
    /// <param name="parts">What to read.</param>
    /// <param name="filter">A case-insensitive name substring for the listing parts, or <see langword="null" />.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async Task<CatalogSnapshot> SnapshotAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemaSet,
        CatalogParts parts,
        string? filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(schemaSet);

        string[] ordered = [.. schemaSet.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        string q = filter?.Trim() ?? string.Empty;
        string scope = string.Join('\u001e', ordered);
        int cap = ReadCap;

        if (ordered.Length == 0 || parts == CatalogParts.None)
        {
            return CatalogSnapshot.Empty;
        }

        // A name-filtered read goes to the database every time and is never remembered (see the remarks).
        bool cacheable = q.Length == 0;

        Slot<CatalogRelation> relationSlot = new(cacheable ? relations : null, Key(database, "relations", scope, Cap(cap)), parts.HasFlag(CatalogParts.Relations));
        Slot<CatalogRoutine> routineSlot = new(cacheable ? routines : null, Key(database, "routines", scope, Cap(cap)), parts.HasFlag(CatalogParts.Routines));
        Slot<CatalogTrigger> triggerSlot = new(cacheable ? triggers : null, Key(database, "triggers", scope, Cap(cap)), parts.HasFlag(CatalogParts.Triggers));
        Slot<CatalogSequence> sequenceSlot = new(cacheable ? sequences : null, Key(database, "sequences", scope, Cap(cap)), parts.HasFlag(CatalogParts.Sequences));
        Slot<CatalogType> typeSlot = new(cacheable ? types : null, Key(database, "types", scope, Cap(cap)), parts.HasFlag(CatalogParts.Types));
        Slot<CatalogPackage> packageSlot = new(cacheable ? packages : null, Key(database, "packages", scope, Cap(cap)), parts.HasFlag(CatalogParts.Packages));
        Slot<CatalogException> exceptionSlot = new(cacheable ? exceptions : null, Key(database, "exceptions", scope, Cap(cap)), parts.HasFlag(CatalogParts.Exceptions));

        // Keys and view dependencies are not name-filtered: they are what a list's rows are annotated
        // with, whatever the list was filtered by - so they are always cacheable.
        Slot<CatalogForeignKey> foreignKeySlot = new(foreignKeys, Key(database, "fks", scope, Cap(cap)), parts.HasFlag(CatalogParts.ForeignKeys));
        Slot<CatalogViewDependency> dependencySlot = new(viewDependencies, Key(database, "deps", scope, Cap(cap)), parts.HasFlag(CatalogParts.ViewDependencies));
        Slot<CatalogViewReference> referenceSlot = new(viewReferences, Key(database, "refs", scope, Cap(cap)), parts.HasFlag(CatalogParts.ViewDependencies));

        CatalogParts missing = CatalogParts.None;

        if (relationSlot.Missing)
        {
            missing |= CatalogParts.Relations;
        }

        if (routineSlot.Missing)
        {
            missing |= CatalogParts.Routines;
        }

        if (triggerSlot.Missing)
        {
            missing |= CatalogParts.Triggers;
        }

        if (sequenceSlot.Missing)
        {
            missing |= CatalogParts.Sequences;
        }

        if (typeSlot.Missing)
        {
            missing |= CatalogParts.Types;
        }

        if (packageSlot.Missing)
        {
            missing |= CatalogParts.Packages;
        }

        if (exceptionSlot.Missing)
        {
            missing |= CatalogParts.Exceptions;
        }

        if (foreignKeySlot.Missing)
        {
            missing |= CatalogParts.ForeignKeys;
        }

        if (dependencySlot.Missing || referenceSlot.Missing)
        {
            missing |= CatalogParts.ViewDependencies;
        }

        if (missing != CatalogParts.None)
        {
            CatalogSnapshot read = await source.ReadAsync(database, ordered, missing, q, cap, cancellationToken).ConfigureAwait(false);

            if (relationSlot.Missing)
            {
                relationSlot.Store(read.Relations);
            }

            if (routineSlot.Missing)
            {
                routineSlot.Store(read.Routines);
            }

            if (triggerSlot.Missing)
            {
                triggerSlot.Store(read.Triggers);
            }

            if (sequenceSlot.Missing)
            {
                sequenceSlot.Store(read.Sequences);
            }

            if (typeSlot.Missing)
            {
                typeSlot.Store(read.Types);
            }

            if (packageSlot.Missing)
            {
                packageSlot.Store(read.Packages);
            }

            if (exceptionSlot.Missing)
            {
                exceptionSlot.Store(read.Exceptions);
            }

            if (foreignKeySlot.Missing)
            {
                foreignKeySlot.Store(read.ForeignKeys);
            }

            if (dependencySlot.Missing)
            {
                dependencySlot.Store(read.ViewDependencies);
            }

            if (referenceSlot.Missing)
            {
                referenceSlot.Store(read.ViewReferences);
            }
        }

        return new CatalogSnapshot(
            relationSlot.Value,
            routineSlot.Value,
            triggerSlot.Value,
            sequenceSlot.Value,
            typeSlot.Value,
            foreignKeySlot.Value,
            dependencySlot.Value)
        {
            ViewReferences = referenceSlot.Value,
            Packages = packageSlot.Value,
            Exceptions = exceptionSlot.Value,
        };
    }

    /// <summary>
    /// The exact per-kind, per-schema counts of what the lists would show within
    /// <paramref name="schemaSet" /> - one small query, never bounded by <see cref="ListCap" />.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schemaSet">The schemas the gate allows.</param>
    /// <param name="hiddenTables">The hidden document types' tables, as <c>schema.table</c>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async Task<IReadOnlyList<CatalogObjectCount>> CountsAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemaSet,
        IReadOnlyCollection<string> hiddenTables,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(schemaSet);
        ArgumentNullException.ThrowIfNull(hiddenTables);

        string[] ordered = [.. schemaSet.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        if (ordered.Length == 0)
        {
            return [];
        }

        string[] hidden = [.. hiddenTables.Select(static x => x.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        string key = Key(database, "counts", string.Join('\u001e', ordered), string.Join('\u001e', hidden));

        if (counts.TryGet(key, out IReadOnlyList<CatalogObjectCount> cached))
        {
            return cached;
        }

        IReadOnlyList<CatalogObjectCount> read = await source.ReadCountsAsync(database, ordered, hidden, cancellationToken).ConfigureAwait(false);

        counts.Set(key, read);

        return read;
    }

    /// <summary>
    /// One sequence's list row, by exact name - its settings and its owner, never its value - or
    /// <see langword="null" /> when <paramref name="schema" /> has no such sequence. Not cached.
    /// </summary>
    public async Task<CatalogSequence?> SequenceAsync(
        IStudioDatabase database,
        string schema,
        string name,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrEmpty(schema);
        ArgumentException.ThrowIfNullOrEmpty(name);

        return await source.ReadSequenceAsync(database, schema, name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// One sequence's last value, in a transaction of its own - the one read here that locks what it
    /// reads (a <c>RowExclusiveLock</c> on that sequence, until the transaction ends a moment later). Never
    /// cached: it is asked for one sequence at a time, on purpose.
    /// </summary>
    public Task<CatalogSequenceValue?> SequenceValueAsync(
        IStudioDatabase database,
        string schema,
        string name,
        CancellationToken cancellationToken = default) =>
        source.ReadSequenceValueAsync(database, schema, name, cancellationToken);

    /// <summary>
    /// One relation's detail, or <see langword="null" /> when <paramref name="schema" /> has no such
    /// relation (partitions, extension members and indexes included - none of them is a relation here).
    /// </summary>
    public async Task<CatalogRelationDetail?> RelationAsync(
        IStudioDatabase database,
        string schema,
        string name,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrEmpty(schema);
        ArgumentException.ThrowIfNullOrEmpty(name);

        string key = Key(database, "relation", schema, name);

        if (details.TryGet(key, out CatalogRelationDetail? cached))
        {
            return cached;
        }

        CatalogRelationDetail? read = await source.ReadRelationAsync(database, schema, name, cancellationToken).ConfigureAwait(false);

        details.Set(key, read);

        return read;
    }

    /// <summary>A view's query. Not cached: it is asked for one object at a time, on purpose.</summary>
    public Task<CatalogDefinition?> ViewDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string name,
        CancellationToken cancellationToken = default) =>
        source.ReadViewDefinitionAsync(database, schema, name, cancellationToken);

    /// <summary>A table's definition, where the engine keeps one. Not cached, for the same reason.</summary>
    public Task<CatalogDefinition?> TableDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string name,
        CancellationToken cancellationToken = default) =>
        source.ReadTableDefinitionAsync(database, schema, name, cancellationToken);

    /// <summary>One routine overload's definition. Not cached.</summary>
    public Task<CatalogDefinition?> RoutineDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string name,
        string identityArguments,
        CancellationToken cancellationToken = default) =>
        source.ReadRoutineDefinitionAsync(database, schema, name, identityArguments, cancellationToken);

    /// <summary>One trigger's definition. Not cached.</summary>
    public Task<CatalogDefinition?> TriggerDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string table,
        string name,
        CancellationToken cancellationToken = default) =>
        source.ReadTriggerDefinitionAsync(database, schema, table, name, cancellationToken);

    /// <summary>The definition of a package, an exception, a sequence or a domain. Not cached.</summary>
    public Task<CatalogDefinition?> ObjectDefinitionAsync(
        IStudioDatabase database,
        DatabaseObjectKind kind,
        string schema,
        string name,
        CancellationToken cancellationToken = default) =>
        source.ReadObjectDefinitionAsync(database, kind, schema, name, cancellationToken);

    /// <summary>
    /// What one object uses and what uses it, or <see langword="null" /> where the engine records no dependencies. Cached like a detail: the object page asks for
    /// both, and the two agree for a minute.
    /// </summary>
    public async Task<CatalogUses?> UsesAsync(
        IStudioDatabase database,
        DatabaseObjectKind kind,
        string schema,
        string name,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrEmpty(schema);
        ArgumentException.ThrowIfNullOrEmpty(name);

        string key = Key(database, "uses", kind.ToString(), schema, name);

        if (uses.TryGet(key, out CatalogUses? cached))
        {
            return cached;
        }

        CatalogUses? read = await source.ReadUsesAsync(database, kind, schema, name, ListCap, cancellationToken).ConfigureAwait(false);

        uses.Set(key, read);

        return read;
    }

    /// <summary>
    /// A cache key: the database's identity (server and database - never a connection string, which holds
    /// a password), the role the read ran as, and whatever else distinguishes the read.
    /// </summary>
    private string Key(IStudioDatabase database, params string[] parts) =>
        database.Identity + Separator + engine.ReadIdentity + Separator
        + string.Join(Separator, parts);

    private static string Cap(int cap) => cap.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>One part of a snapshot: from the cache, or read and then remembered - or, with no cache, read.</summary>
    private sealed class Slot<T>
    {
        private readonly CatalogCache<CatalogList<T>>? cache;
        private readonly string key;

        public Slot(CatalogCache<CatalogList<T>>? cache, string key, bool wanted)
        {
            this.cache = cache;
            this.key = key;

            if (!wanted)
            {
                Value = CatalogList<T>.Empty;
            }
            else if (cache is not null && cache.TryGet(key, out CatalogList<T> cached))
            {
                Value = cached;
            }
            else
            {
                Missing = true;
            }
        }

        public bool Missing { get; private set; }

        public CatalogList<T> Value { get; private set; } = CatalogList<T>.Empty;

        public void Store(CatalogList<T> read)
        {
            Value = read;
            Missing = false;
            cache?.Set(key, read);
        }
    }
}
