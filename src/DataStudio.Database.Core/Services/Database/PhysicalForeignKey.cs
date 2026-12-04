namespace DataStudio.Database.Services.Database;

/// <summary>
/// One foreign-key constraint as the engine really has it.
/// </summary>
/// <remarks>
/// Read from <c>pg_constraint</c> rather than from Weasel's own table reader: the table reader is part of
/// the migration machinery and reaches a store's feature schemas on the way (AGENTS.md hard rule 14), and
/// the graph needs nothing beyond the names.
/// </remarks>
/// <param name="Schema">The schema of the table the key is declared on.</param>
/// <param name="Table">The table the key is declared on — the one that points.</param>
/// <param name="Columns">The key's columns, in constraint order.</param>
/// <param name="LinkedSchema">The referenced table's schema.</param>
/// <param name="LinkedTable">The referenced table.</param>
/// <param name="LinkedColumns">The referenced columns, in constraint order.</param>
/// <param name="Name">The constraint name.</param>
/// <param name="OnDelete">The delete action, spelled the way <c>CascadeAction</c> spells it.</param>
/// <param name="OnUpdate">The update action, spelled the same way.</param>
/// <param name="Validated">
/// <c>convalidated</c>: <see langword="false" /> for a key added <c>NOT VALID</c>, whose existing rows
/// the engine has never checked. Every row written since is checked all the same.
/// </param>
/// <param name="PrimaryKey">
/// The pointing table's primary-key columns in index order, or <see langword="null" /> when it has none.
/// What the relationship graph strips a composite key's shared leading columns against.
/// </param>
/// <param name="LinkedPrimaryKey">The referenced table's primary-key columns, likewise.</param>
/// <param name="Period">
/// <c>conperiod</c> (server version 18+): the last column on each side is a <c>PERIOD</c>, so the key is temporal and references a
/// <c>WITHOUT OVERLAPS</c> key. <see langword="false" /> below 18, where the column does not exist.
/// </param>
internal sealed record PhysicalForeignKey(
    string Schema,
    string Table,
    IReadOnlyList<string> Columns,
    string LinkedSchema,
    string LinkedTable,
    IReadOnlyList<string> LinkedColumns,
    string Name,
    string OnDelete,
    string OnUpdate,
    bool Validated = true,
    IReadOnlyList<string>? PrimaryKey = null,
    IReadOnlyList<string>? LinkedPrimaryKey = null,
    bool Period = false);

/// <summary>A bounded foreign-key read: the keys, and whether the cap stopped it.</summary>
/// <param name="Keys">The keys, at most the cap.</param>
/// <param name="Truncated">Whether the catalog held more than the cap.</param>
internal sealed record PhysicalForeignKeyRead(IReadOnlyList<PhysicalForeignKey> Keys, bool Truncated)
{
    /// <summary>Nothing, and nothing cut off.</summary>
    public static PhysicalForeignKeyRead Empty { get; } = new([], false);
}
