using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services.Database;

/// <summary>
/// One engine's catalog reads for the database browser: uncached, each call in the engine's own read guard, never migrating and never
/// locking anything it lists (hard rule 14, D27). The kit's <see cref="DatabaseCatalog" /> remembers what it returns; a module registers
/// exactly one source.
/// </summary>
/// <remarks>
/// <para>
/// <b>The kit writes no catalog SQL</b> (hard rule 4): each engine's statements stay in its own <c>Internal/Sql</c> folder, and what comes back is
/// the neutral facts of <c>DatabaseModels</c> and <c>CatalogModels</c> in the core, decoded once by the source - a relation's
/// <see cref="DatabaseObjectKind" />, a trigger's timing and events, a foreign key's action words. Nothing above a source reads an
/// engine's catalog character.
/// </para>
/// <para>
/// <b>One guarded call per method.</b> <see cref="ReadAsync" /> reads every asked-for part in one transaction of the engine's own, as
/// today, so the parts of a list agree with one another.
/// </para>
/// </remarks>
internal interface IDatabaseCatalogSource
{
    /// <summary>Every schema of the database, as the reading role sees them.</summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyList<CatalogSchema>> ReadSchemasAsync(IStudioDatabase database, CancellationToken cancellationToken);

    /// <summary>
    /// The asked-for <paramref name="parts" /> within <paramref name="schemas" />, in one guarded call; a part not asked for comes back empty.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schemas">The schemas the gate allows, ordered and distinct; nothing outside them is read.</param>
    /// <param name="parts">What to read.</param>
    /// <param name="nameFilter">A case-insensitive name substring for the listing parts, or empty for everything.</param>
    /// <param name="cap">How many objects of one kind a list takes before it says there were more.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogSnapshot> ReadAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        CatalogParts parts,
        string nameFilter,
        int cap,
        CancellationToken cancellationToken);

    /// <summary>
    /// The exact per-kind, per-schema counts of what the lists would show within <paramref name="schemas" /> - never bounded by the list cap.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schemas">The schemas the gate allows, ordered and distinct.</param>
    /// <param name="hiddenTables">The hidden document types' tables as <c>schema.table</c>, lower-cased, ordered and distinct.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<IReadOnlyList<CatalogObjectCount>> ReadCountsAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        IReadOnlyList<string> hiddenTables,
        CancellationToken cancellationToken);

    /// <summary>One relation and everything the detail view shows about it, or <see langword="null" /> when there is no such relation.</summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schema">Its schema.</param>
    /// <param name="name">Its name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogRelationDetail?> ReadRelationAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken);

    /// <summary>One sequence's list row by exact name - its settings, never its value - or <see langword="null" /> when there is none.</summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schema">Its schema.</param>
    /// <param name="name">Its name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogSequence?> ReadSequenceAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken);

    /// <summary>
    /// One sequence's last value, in a call of its own - on Postgres the one read that locks what it reads. <see langword="null" /> where the
    /// engine has no sequences.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schema">Its schema.</param>
    /// <param name="name">Its name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogSequenceValue?> ReadSequenceValueAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken);

    /// <summary>A view's query, or <see langword="null" /> when there is none.</summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schema">Its schema.</param>
    /// <param name="name">Its name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogDefinition?> ReadViewDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken);

    /// <summary>
    /// A table's definition - the text it was created with - or <see langword="null" /> where the engine keeps none (Postgres, and the default) or there is no such table. Asked only
    /// where <c>DatabaseText.TablesHaveDefinitions</c> says the engine has one.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schema">Its schema.</param>
    /// <param name="name">Its name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogDefinition?> ReadTableDefinitionAsync(IStudioDatabase database, string schema, string name, CancellationToken cancellationToken) =>
        Task.FromResult<CatalogDefinition?>(null);

    /// <summary>
    /// Every foreign key with either end in <paramref name="schemas" />, bounded by <paramref name="cap" />: the one read Relationships draws its
    /// edges from, shared by every visitor.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schemas">The schemas any visitor might see, ordered and distinct.</param>
    /// <param name="cap">How many keys it takes before it stops and says so.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<PhysicalForeignKeyRead> ReadForeignKeysAsync(
        IStudioDatabase database,
        IReadOnlyList<string> schemas,
        int cap,
        CancellationToken cancellationToken);

    /// <summary>One routine overload's definition, or <see langword="null" /> where the engine has no routines.</summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schema">Its schema.</param>
    /// <param name="name">Its name.</param>
    /// <param name="identityArguments">What tells the overload apart.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogDefinition?> ReadRoutineDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string name,
        string identityArguments,
        CancellationToken cancellationToken);

    /// <summary>One trigger's definition, or <see langword="null" /> when there is none.</summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="schema">The table's schema.</param>
    /// <param name="table">The table.</param>
    /// <param name="name">The trigger.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogDefinition?> ReadTriggerDefinitionAsync(
        IStudioDatabase database,
        string schema,
        string table,
        string name,
        CancellationToken cancellationToken);

    /// <summary>
    /// The definition of an object that is neither a relation, a routine nor a trigger - a package, an exception, a sequence, a domain - or
    /// <see langword="null" /> where the engine composes none (Postgres, SQLite, and the default) or there is no such object.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="kind">What it is.</param>
    /// <param name="schema">Its schema.</param>
    /// <param name="name">Its name.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogDefinition?> ReadObjectDefinitionAsync(
        IStudioDatabase database,
        DatabaseObjectKind kind,
        string schema,
        string name,
        CancellationToken cancellationToken) =>
        Task.FromResult<CatalogDefinition?>(null);

    /// <summary>
    /// What one object uses and what uses it, direct only and each bounded by <paramref name="cap" />, or <see langword="null" /> where the engine records
    /// no dependencies (Postgres and SQLite here, and the default), and the object page draws no tab for it.
    /// </summary>
    /// <param name="database">The resolved database.</param>
    /// <param name="kind">What the object is.</param>
    /// <param name="schema">Its schema.</param>
    /// <param name="name">Its name.</param>
    /// <param name="cap">How many entries one side takes before it says there were more.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<CatalogUses?> ReadUsesAsync(
        IStudioDatabase database,
        DatabaseObjectKind kind,
        string schema,
        string name,
        int cap,
        CancellationToken cancellationToken) =>
        Task.FromResult<CatalogUses?>(null);
}
