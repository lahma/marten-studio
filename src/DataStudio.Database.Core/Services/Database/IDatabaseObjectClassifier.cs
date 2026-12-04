using DataStudio.Database.Services.Schema;

namespace DataStudio.Database.Services.Database;

/// <summary>One registered store's declarations, and the key it is registered under.</summary>
/// <param name="StoreKey">The registration key.</param>
/// <param name="Declarations">What its configuration declares.</param>
internal sealed record StoreDeclarations(string StoreKey, SchemaDeclarations Declarations);

/// <summary>
/// Says whose each database object is - a store's, in which of four ways, or somebody else's - and which objects the browser must not show
/// at all: the instance half of the rules a store module owns (D27), as the database kit asks them.
/// </summary>
/// <remarks>
/// The classifier is built by the module that knows the store's naming rules and from the declarations of every store it can build; the kit
/// only asks. A type the host hides is not "other", it is absent: every question about it answers <see langword="null" />.
/// </remarks>
internal interface IDatabaseObjectClassifier
{
    /// <summary>The stores it was built from.</summary>
    IReadOnlyList<StoreDeclarations> Stores { get; }

    /// <summary>Every hidden document type's table, as <c>schema.table</c>.</summary>
    IReadOnlyCollection<string> HiddenTables { get; }

    /// <summary>
    /// Whether any document type may be hidden from the studio: one is known to be, or the host set
    /// <c>IsDocumentTypeVisible</c> at all.
    /// </summary>
    bool MayHideDocumentTypes { get; }

    /// <summary>Whether <paramref name="schema" />.<paramref name="name" /> is a hidden document type's table.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    bool IsHiddenTable(string schema, string name);

    /// <summary>
    /// Whether <paramref name="schema" />.<paramref name="name" /> is named like a store's document table that no registered store declares - a
    /// stale table, or a type the store has not learned yet.
    /// </summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    bool IsUndeclaredDocumentTable(string schema, string name);

    /// <summary>
    /// Whether some registered store declares a document table called <paramref name="name" />, in any schema - what an unqualified name in a
    /// statement can be checked against, when its search path is not known.
    /// </summary>
    /// <param name="name">The table's name.</param>
    bool DeclaresDocumentTableNamed(string name);

    /// <summary>Whose one relation is, or <see langword="null" /> when the browser must not show it at all.</summary>
    /// <param name="schema">The relation's schema.</param>
    /// <param name="name">The relation's name.</param>
    DatabaseObjectOwnership? ClassifyRelation(string schema, string name);

    /// <summary>Whether <paramref name="schema" />.<paramref name="name" /> is one of a hidden type's own functions.</summary>
    /// <param name="schema">The function's schema.</param>
    /// <param name="name">The function's name.</param>
    bool IsHiddenRoutine(string schema, string name);

    /// <summary>
    /// Every hidden table's <c>schema.table</c> key, and beside each the <c>schema.function</c> names of the per-type functions an older store
    /// would have created for it - what the overview's count query leaves out, so that it counts exactly what the lists show.
    /// </summary>
    IReadOnlyList<string> HiddenTablesAndRoutines();

    /// <summary>
    /// Whether <paramref name="text" /> - a routine's or a trigger's definition - names a hidden type's table, qualified or not, quoted or not.
    /// </summary>
    /// <param name="text">The definition's text.</param>
    bool MentionsHiddenTable(string? text);

    /// <summary>
    /// Whose one function, procedure, aggregate or window function is, or <see langword="null" /> when the browser must not show it at all.
    /// </summary>
    /// <param name="schema">The routine's schema.</param>
    /// <param name="name">The routine's name.</param>
    DatabaseObjectOwnership? ClassifyRoutine(string schema, string name);

    /// <summary>Whose one sequence is, or <see langword="null" /> when the browser must not show it at all.</summary>
    /// <param name="schema">The sequence's schema.</param>
    /// <param name="name">The sequence's name.</param>
    /// <param name="ownerSchema">The schema of the table that owns it, or <see langword="null" />.</param>
    /// <param name="ownerTable">The table that owns it, or <see langword="null" />.</param>
    DatabaseObjectOwnership? ClassifySequence(string schema, string name, string? ownerSchema, string? ownerTable);

    /// <summary>Whose one trigger is, or <see langword="null" /> when the browser must not show it at all.</summary>
    /// <param name="schema">The trigger's table's schema.</param>
    /// <param name="table">The trigger's table.</param>
    /// <param name="name">The trigger's name.</param>
    DatabaseObjectOwnership? ClassifyTrigger(string schema, string table, string name);

    /// <summary>Whose one type is. A store declares no types of its own, so only its naming rule applies.</summary>
    /// <param name="schema">The type's schema.</param>
    /// <param name="name">The type's name.</param>
    DatabaseObjectOwnership ClassifyType(string schema, string name);

    /// <summary>Whether a sequence name is one of the store's per-tenant event sequences, counted into the global one and never listed.</summary>
    /// <param name="name">The sequence's name.</param>
    bool IsPerTenantEventSequence(string name);

    /// <summary>Whether a sequence name is the store's global event sequence.</summary>
    /// <param name="name">The sequence's name.</param>
    bool IsEventSequence(string name);
}
