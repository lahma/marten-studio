namespace DataStudio.Database.Services.Database;

/// <summary>One schema of the database, with the two facts the browsable-schema matcher needs.</summary>
/// <param name="Name">The schema name, exactly as the engine stores it.</param>
/// <param name="HasUsage">Whether the reading role has <c>USAGE</c> on it.</param>
/// <param name="OwnedByExtension">Whether an extension created it (TimescaleDB's, pg_cron's).</param>
internal sealed record CatalogSchema(string Name, bool HasUsage, bool OwnedByExtension);

/// <summary>A bounded catalog read: the rows, and whether the cap stopped it.</summary>
/// <typeparam name="T">The row type.</typeparam>
/// <param name="Items">The rows, at most the cap.</param>
/// <param name="Truncated">Whether there were more than the cap.</param>
internal sealed record CatalogList<T>(IReadOnlyList<T> Items, bool Truncated)
{
    /// <summary>Nothing, and nothing cut off.</summary>
    public static CatalogList<T> Empty { get; } = new([], false);
}

/// <summary>Makes a <see cref="CatalogList{T}" /> the way a module that reads whole results makes it.</summary>
internal static class CatalogList
{
    /// <summary>The rows of a statement that asked for one more than <paramref name="cap" />, only to know there were more: at most the cap, and whether it cut.</summary>
    public static CatalogList<T> Capped<T>(IReadOnlyList<T> rows, int cap) =>
        rows.Count > cap ? new CatalogList<T>([.. rows.Take(cap)], true) : new CatalogList<T>(rows, false);
}

/// <summary>One table, view, materialized view or foreign table - never a partition.</summary>
/// <param name="Oid">The engine's own id for the relation, for its detail reads (the object id some engines keep); <see langword="null" /> where the engine has none. Never shown.</param>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">What it is: a table, a partitioned table, a view, a materialized view or a foreign table. The engine's source decodes it once.</param>
/// <param name="EstimatedRows">
/// <c>reltuples</c>, the sum of the leaves' for a partitioned table, or <see langword="null" /> when
/// the engine has no estimate: a view, a foreign table, or a table never analysed or vacuumed (<c>-1</c> on
/// PG 14+, <c>0</c> with no analyse or vacuum on record on PG 13).
/// </param>
/// <param name="SizeBytes"><c>relpages</c> times the block size, summed over the leaves for a partitioned table. An estimate; <see langword="null" /> where the engine does not know a relation's size (an engine whose catalog read never measures one), which a page shows as unknown and never as zero.</param>
/// <param name="RowSecurity"><c>relrowsecurity</c>.</param>
/// <param name="Populated"><c>relispopulated</c>; <see langword="false" /> only for a materialized view never refreshed.</param>
/// <param name="Unlogged">Whether <c>relpersistence</c> is <c>u</c>.</param>
/// <param name="Readable">Whether the reading role has <c>USAGE</c> on the schema and <c>SELECT</c> on some column.</param>
/// <param name="PartitionCount">How many partitions hang directly off it.</param>
/// <param name="ForeignServer">The foreign server's name, for a foreign table.</param>
/// <param name="Comment">The object comment.</param>
/// <param name="HasPrimaryKey">Whether it has a primary key.</param>
/// <param name="ForeignDescendant">
/// For a partitioned table, or a table with inheritance children: whether any partition or child, at any
/// depth, is a foreign table - so that reading it reads a remote server's rows too.
/// </param>
/// <param name="DescendantSchemas">
/// For the same: the schemas its partitions and children live in, at any depth - where its rows really
/// are. <see langword="null" /> for a relation with none.
/// </param>
/// <param name="Storage">How the engine stores it, where that matters (<see cref="RelationStorage" />); <see langword="null" /> for an engine with nothing to say.</param>
internal sealed record CatalogRelation(
    uint? Oid,
    string Schema,
    string Name,
    DatabaseObjectKind Kind,
    long? EstimatedRows,
    long? SizeBytes,
    bool RowSecurity,
    bool Populated,
    bool Unlogged,
    bool Readable,
    int PartitionCount,
    string? ForeignServer,
    string? Comment,
    bool HasPrimaryKey,
    bool ForeignDescendant = false,
    IReadOnlyList<string>? DescendantSchemas = null,
    RelationStorage? Storage = null);

/// <summary>
/// How some engines store a relation, where that changes what a visitor may do with it: whether it has a row id to walk by,
/// whether its columns are strict, the virtual-table module behind it, the table it is a shadow of, and whether the engine keeps it for itself.
/// <see langword="null" /> on <see cref="CatalogRelation.Storage" /> for an engine with nothing to say.
/// </summary>
/// <param name="HasRowId">Whether the relation has a row id a read can walk by.</param>
/// <param name="Strict">Whether the engine enforces the declared column types.</param>
/// <param name="VirtualModule">The module behind a virtual table, or <see langword="null" />.</param>
/// <param name="ShadowOf">The virtual table a shadow table belongs to, or <see langword="null" />.</param>
/// <param name="Internal">Whether the engine keeps the relation for itself (its own bookkeeping tables).</param>
/// <param name="WithoutRowId">Whether the table is stored by its primary key and has no row id at all (<c>WITHOUT ROWID</c>) - which is not the same as having a row id a column hides.</param>
internal sealed record RelationStorage(bool HasRowId, bool Strict, string? VirtualModule, string? ShadowOf, bool Internal, bool WithoutRowId = false)
{
    /// <summary>A badge for what else the engine says of how it keeps the relation (an external table, a temporary one), or <see langword="null" />.</summary>
    public ColumnTypeNote? Note { get; init; }

    /// <summary>
    /// Why the engine does not read the relation, in a sentence the object page shows under its header, where a title on a badge would not be
    /// enough, or <see langword="null" />. A relation with one is not offered to the console, and its Rows tab does not repeat the reason.
    /// </summary>
    public string? Notice { get; init; }

    /// <summary>Why the relation's rows are never read, or <see langword="null" /> when nothing about how it is kept refuses them.</summary>
    public string? RowsRefusal { get; init; }
}

/// <summary>One function, procedure, aggregate or window function.</summary>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="IdentityArguments"><c>pg_get_function_identity_arguments</c>: what tells an overload apart.</param>
/// <param name="Kind">What it is: a function, procedure, aggregate or window function.</param>
/// <param name="Result"><c>pg_get_function_result</c>, or <see langword="null" /> for a procedure.</param>
/// <param name="Language">The language name.</param>
/// <param name="Volatility">Whether it can change what it returns for the same arguments.</param>
/// <param name="SecurityDefiner"><c>prosecdef</c>.</param>
/// <param name="Config"><c>proconfig</c>: the <c>SET</c> clauses, as <c>name=value</c>.</param>
/// <param name="Comment">The object comment.</param>
internal sealed record CatalogRoutine(
    string Schema,
    string Name,
    string IdentityArguments,
    DatabaseObjectKind Kind,
    string? Result,
    string Language,
    CatalogVolatility Volatility,
    bool SecurityDefiner,
    IReadOnlyList<string> Config,
    string? Comment)
{
    /// <summary>
    /// What a <c>SECURITY DEFINER</c> routine means in an engine that has no <c>search_path</c> to pin: its own sentence, which also says there is nothing to warn
    /// about. <see langword="null" /> for an engine whose rule about <c>search_path</c> applies.
    /// </summary>
    public string? DefinerNote { get; init; }

    /// <summary>The engine's own word for <see cref="Volatility" />, where it is not one of the three the kit writes; <see langword="null" /> shows those.</summary>
    public string? VolatilityWord { get; init; }

    /// <summary>Whether the routine says nothing of whose rights it runs with, where the engine's default decides: then none is named.</summary>
    public bool SecurityUnstated { get; init; }
}

/// <summary>One trigger a person wrote: never an internal one, never a partition's clone.</summary>
/// <param name="Schema">The table's schema.</param>
/// <param name="Table">The table it is on; empty for one on the database itself, which some engines have.</param>
/// <param name="Name">The trigger name.</param>
/// <param name="Timing">When it fires, as the browser says it: <c>BEFORE</c>, <c>AFTER</c>, <c>INSTEAD OF</c>, or <c>ON</c> for a database event.</param>
/// <param name="Events">What fires it, in the browser's order: <c>INSERT</c>, <c>DELETE</c>, <c>UPDATE</c>, <c>TRUNCATE</c>, or an engine's database and DDL events.</param>
/// <param name="ForEachRow">Whether it fires per row rather than per statement.</param>
/// <param name="Enabled">Whether and when it fires; an engine with one state says <see cref="DatabaseTriggerState.Enabled" />.</param>
/// <param name="FunctionSchema">The trigger function's schema; empty where the engine's triggers call no function, which is a fact of the catalog and never a withheld schema.</param>
/// <param name="FunctionName">The trigger function's name; empty with an empty schema.</param>
/// <param name="IsConstraintTrigger">Whether it is a <c>CONSTRAINT TRIGGER</c>.</param>
internal sealed record CatalogTrigger(
    string Schema,
    string Table,
    string Name,
    string Timing,
    IReadOnlyList<string> Events,
    bool ForEachRow,
    DatabaseTriggerState Enabled,
    string FunctionSchema,
    string FunctionName,
    bool IsConstraintTrigger)
{
    /// <summary>What an engine says of the trigger that the grid has no column for (its position, that it is inactive, that it is on the database).</summary>
    public IReadOnlyList<ColumnTypeNote>? Notes { get; init; }
}

/// <summary>One sequence, as a list reads it: its settings, never its value.</summary>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="DataType">Its data type.</param>
/// <param name="Start"><c>seqstart</c>.</param>
/// <param name="Increment"><c>seqincrement</c>.</param>
/// <param name="Minimum"><c>seqmin</c>.</param>
/// <param name="Maximum"><c>seqmax</c>.</param>
/// <param name="Cycles"><c>seqcycle</c>.</param>
/// <param name="CanReadValue">Whether the reading role has <c>SELECT</c> or <c>USAGE</c> on it.</param>
/// <param name="LastValue">
/// Always <see langword="null" /> from a list: <c>pg_sequence_last_value</c> takes a lock on the sequence it
/// reads, so the value is read on demand, one sequence at a time
/// (<c>IDatabaseCatalogSource.ReadSequenceValueAsync</c>).
/// </param>
/// <param name="OwnerSchema">The owning table's schema, for an owned sequence.</param>
/// <param name="OwnerTable">The owning table.</param>
/// <param name="OwnerColumn">The owning column.</param>
/// <param name="Comment">The object comment.</param>
internal sealed record CatalogSequence(
    string Schema,
    string Name,
    string DataType,
    long Start,
    long Increment,
    long Minimum,
    long Maximum,
    bool Cycles,
    bool CanReadValue,
    long? LastValue,
    string? OwnerSchema,
    string? OwnerTable,
    string? OwnerColumn,
    string? Comment);

/// <summary>One attribute of a composite type.</summary>
/// <param name="Name">The attribute name.</param>
/// <param name="Type">Its type, as <c>format_type</c> spells it.</param>
internal sealed record CatalogTypeAttribute(string Name, string Type);

/// <summary>One enum, domain, range or composite type.</summary>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">What it is: an enum, domain, range or composite type.</param>
/// <param name="BaseType">A domain's base type.</param>
/// <param name="NotNull">A domain's <c>NOT NULL</c>.</param>
/// <param name="Default">A domain's default expression.</param>
/// <param name="Labels">An enum's labels, in sort order.</param>
/// <param name="Checks">A domain's <c>CHECK</c> constraints.</param>
/// <param name="Attributes">A composite type's attributes, in order.</param>
/// <param name="RangeSubtype">A range type's subtype.</param>
/// <param name="UsedByColumns">
/// How many columns of non-partition relations in the schema set use it directly - counted only where the
/// visitor may look, so the number says nothing about a withheld schema.
/// </param>
/// <param name="Comment">The object comment.</param>
internal sealed record CatalogType(
    string Schema,
    string Name,
    DatabaseObjectKind Kind,
    string? BaseType,
    bool NotNull,
    string? Default,
    IReadOnlyList<string> Labels,
    IReadOnlyList<string> Checks,
    IReadOnlyList<CatalogTypeAttribute> Attributes,
    string? RangeSubtype,
    int UsedByColumns,
    string? Comment);

/// <summary>One foreign key, both ends by name - never a partition's clone.</summary>
/// <param name="Schema">The pointing table's schema.</param>
/// <param name="Table">The pointing table.</param>
/// <param name="Columns">Its columns, in constraint order.</param>
/// <param name="LinkedSchema">The referenced table's schema.</param>
/// <param name="LinkedTable">The referenced table.</param>
/// <param name="LinkedColumns">The referenced columns, in constraint order.</param>
/// <param name="Name">The constraint name.</param>
/// <param name="Validated"><c>convalidated</c>; <see langword="false" /> for a <c>NOT VALID</c> key.</param>
/// <param name="OnDelete">The delete action, as <see cref="DatabaseForeignKeyInfo" /> says it: <c>no action</c>, <c>restrict</c>, <c>cascade</c>, <c>set null</c> or <c>set default</c>.</param>
/// <param name="OnUpdate">The update action, said the same way.</param>
internal sealed record CatalogForeignKey(
    string Schema,
    string Table,
    IReadOnlyList<string> Columns,
    string LinkedSchema,
    string LinkedTable,
    IReadOnlyList<string> LinkedColumns,
    string Name,
    bool Validated,
    string OnDelete,
    string OnUpdate)
{
    /// <summary>
    /// Whether its last column on each side is a <c>PERIOD</c> (<c>conperiod</c>, server version 18+): a temporal foreign key,
    /// which references a <c>WITHOUT OVERLAPS</c> key. <see langword="false" /> below 18.
    /// </summary>
    public bool Period { get; init; }

    /// <summary>
    /// Whether an index serves its lookup at all (the engine's own rule, T15's): <see langword="false" /> only
    /// when no usable index leads with any of its columns, so the lookup reads the whole table - one that leads with some of
    /// them narrows it, and the badge's "no index covers" would not be true of it (W5-B1 review F1). <see langword="null" />
    /// when the engine did not judge it, so nothing is said either way.
    /// </summary>
    public bool? Covered { get; init; }
}

/// <summary>One relation a view or materialized view reads, directly or through other views.</summary>
/// <param name="ViewSchema">The view's schema.</param>
/// <param name="ViewName">The view's name.</param>
/// <param name="Schema">The relation's schema.</param>
/// <param name="Name">The relation's name.</param>
/// <param name="Kind">What the relation is.</param>
/// <param name="Depth">One for a direct dependency, more for one reached through another view.</param>
/// <param name="ForeignDescendant">
/// For a partitioned table or a table with inheritance children: whether any partition or child is a
/// foreign table, which a read of the view reaches too.
/// </param>
/// <param name="DescendantSchemas">
/// For the same: the schemas its partitions and children live in, or <see langword="null" />.
/// </param>
/// <param name="ThroughMaterializedView">
/// Whether every path from the view to this relation passes through a materialized view - whose rows are
/// stored locally, so reading the view never reads this relation's rows live.
/// </param>
internal sealed record CatalogViewDependency(
    string ViewSchema,
    string ViewName,
    string Schema,
    string Name,
    DatabaseObjectKind Kind,
    int Depth,
    bool ForeignDescendant = false,
    IReadOnlyList<string>? DescendantSchemas = null,
    bool ThroughMaterializedView = false);

/// <summary>
/// One thing a view or materialized view refers to that is not a relation it reads rows from: a function,
/// an operator, a sequence or a type - directly, or through another view.
/// </summary>
/// <param name="ViewSchema">The view's schema.</param>
/// <param name="ViewName">The view's name.</param>
/// <param name="Kind">What it is the view refers to.</param>
/// <param name="Schema">
/// Its schema - for <c>n</c>, the schema itself - never <c>pg_catalog</c> or <c>information_schema</c>,
/// which are not read.
/// </param>
/// <param name="Name">Its name.</param>
/// <param name="UserCode">
/// For a function (called directly, or the one behind an operator): that it is code somebody wrote whose
/// reads the studio cannot follow - not an extension's, and not a SQL-standard body, whose dependencies
/// the engine records and the walk follows.
/// </param>
/// <param name="Depth">One when the view refers to it directly, more through another view or a function.</param>
/// <param name="SecurityDefiner">For a function: that it runs as its owner, not as the reading role.</param>
internal sealed record CatalogViewReference(
    string ViewSchema,
    string ViewName,
    CatalogReferenceKind Kind,
    string Schema,
    string Name,
    bool UserCode,
    int Depth,
    bool SecurityDefiner = false);

/// <summary>What a view refers to that is not a relation it reads rows from.</summary>
internal enum CatalogReferenceKind
{
    /// <summary>A function, called directly or the one behind an operator.</summary>
    Function,

    /// <summary>An operator.</summary>
    Operator,

    /// <summary>A sequence.</summary>
    Sequence,

    /// <summary>A type.</summary>
    Type,

    /// <summary>A schema named as a value (<c>'hr'::regnamespace</c>).</summary>
    Schema,

    /// <summary>Anything else the engine records: a collation, a text search configuration or dictionary.</summary>
    Other,
}

/// <summary>How many objects of one kind one schema holds, as the browser would list them.</summary>
/// <param name="Kind">
/// <c>tables</c>, <c>views</c>, <c>functions</c>, <c>triggers</c>, <c>sequences</c> or <c>types</c> - one per
/// browser tab.
/// </param>
/// <param name="Schema">The schema.</param>
/// <param name="Count">The exact count.</param>
internal sealed record CatalogObjectCount(string Kind, string Schema, int Count);

/// <summary>A sequence's value, read on demand.</summary>
/// <param name="CanReadValue">Whether the reading role has <c>SELECT</c> or <c>USAGE</c> on it.</param>
/// <param name="LastValue">
/// <c>pg_sequence_last_value</c>: <see langword="null" /> when the sequence has never been called, or when
/// the role may not read it.
/// </param>
internal sealed record CatalogSequenceValue(bool CanReadValue, long? LastValue)
{
    /// <summary>The sequence's type, as <c>format_type</c> spells it (W5-B1, from <c>pg_catalog.pg_sequence</c>).</summary>
    public string? DataType { get; init; }

    /// <summary><c>seqstart</c>.</summary>
    public long Start { get; init; } = 1;

    /// <summary><c>seqincrement</c>.</summary>
    public long Increment { get; init; } = 1;

    /// <summary><c>seqmin</c>.</summary>
    public long Minimum { get; init; } = 1;

    /// <summary><c>seqmax</c>.</summary>
    public long Maximum { get; init; } = long.MaxValue;

    /// <summary><c>seqcycle</c>.</summary>
    public bool Cycles { get; init; }

    /// <summary>The types of the columns it feeds - owned, or through a default - or <see langword="null" /> for none.</summary>
    public string? ColumnTypes { get; init; }

    /// <summary>The narrowest of those columns' ranges' maximum, or <see langword="null" /> for none that is an integer.</summary>
    public long? ColumnMaximum { get; init; }

    /// <summary>When it was read, by the server's clock: two reads make a rate.</summary>
    public DateTimeOffset? ReadAt { get; init; }
}

/// <summary>One column of a relation.</summary>
/// <param name="Name">The column name.</param>
/// <param name="Position"><c>attnum</c>.</param>
/// <param name="Type">Its type, as <c>format_type</c> spells it (<c>character varying(200)</c>).</param>
/// <param name="NotNull"><c>attnotnull</c>.</param>
/// <param name="Default">The default expression, or a generated column's expression.</param>
/// <param name="Identity">Whether it is an identity column, and whether the engine always assigns it or only by default.</param>
/// <param name="Generated">Whether it is generated, stored or - where the engine has them - virtual: computed when read.</param>
/// <param name="Sortable">Whether its type, or a domain's base type, has a default btree operator class.</param>
/// <param name="Comment">The column comment.</param>
/// <param name="TypeExtension">The extension that owns its type, or its domain's base type, from <c>pg_depend</c>.</param>
/// <param name="BaseTypeName">Its type's - or its domain's base type's - <c>typname</c>, never qualified.</param>
/// <param name="TypeModifier">Its <c>atttypmod</c>, or a domain's <c>typtypmod</c>; <c>-1</c> for none.</param>
internal sealed record CatalogColumn(
    string Name,
    int Position,
    string Type,
    bool NotNull,
    string? Default,
    DatabaseIdentityKind Identity,
    CatalogGeneratedKind Generated,
    bool Sortable,
    string? Comment,
    string? TypeExtension = null,
    string? BaseTypeName = null,
    int TypeModifier = -1)
{
    /// <summary>What the studio knows of the column's type beyond its spelling, or <see langword="null" /> when it knows nothing more.</summary>
    public ColumnTypeNote? TypeNote { get; init; }
}

/// <summary>
/// What the studio knows about a column's type beyond its spelling - how its values are made, or that it declares no size -
/// learnt without reading a value.
/// </summary>
/// <param name="Label">The badge's text (<c>v7</c>, <c>any length</c>).</param>
/// <param name="Title">The sentence behind it.</param>
internal sealed record ColumnTypeNote(string Label, string Title);

/// <summary>One constraint that is not a foreign key.</summary>
/// <param name="Name">The constraint name.</param>
/// <param name="Kind">What kind of constraint it is.</param>
/// <param name="Definition"><c>pg_get_constraintdef</c>.</param>
/// <param name="Temporal">
/// <c>conperiod</c> (server version 18+): a primary key or unique constraint declared <c>WITHOUT OVERLAPS</c>. <see langword="false" />
/// below 18, where the column does not exist.
/// </param>
internal sealed record CatalogConstraint(string Name, DatabaseConstraintKind Kind, string Definition, bool Temporal = false);

/// <summary>What an index answers of an ordinary read: a comparison with its leading column, and a sort on it.</summary>
internal enum CatalogIndexUse
{
    /// <summary>It is kept in the order of its columns: every comparison, and a sort. What an index is unless its engine says otherwise.</summary>
    Ordered,

    /// <summary>It finds the rows with a value and keeps no order.</summary>
    Equality,

    /// <summary>It is made for operators of its own, or finds only the part of the table where a value may be.</summary>
    Other,
}

/// <summary>One index of a relation.</summary>
/// <param name="Name">The index name.</param>
/// <param name="Definition"><c>pg_get_indexdef</c>.</param>
/// <param name="IsPrimary"><c>indisprimary</c>.</param>
/// <param name="IsUnique"><c>indisunique</c>.</param>
/// <param name="IsValid"><c>indisvalid</c>.</param>
/// <param name="HasPredicate">Whether it is a partial index.</param>
/// <param name="HasExpressions">Whether any key is an expression.</param>
/// <param name="KeyColumns">
/// The key columns only - the first <c>indnkeyatts</c> of <c>indkey</c>, so an <c>INCLUDE</c> column is
/// never taken for a key - with <see langword="null" /> for an expression.
/// </param>
/// <param name="AccessMethod"><c>pg_am.amname</c>: <c>btree</c>, <c>gin</c>, <c>hnsw</c>...</param>
/// <param name="AccessMethodIsPgVector">Whether the <c>vector</c> extension owns the access method.</param>
/// <param name="OperatorClasses">For an <c>hnsw</c> or <c>ivfflat</c> index, each key column's operator class; otherwise <see langword="null" />.</param>
/// <param name="KeyDefinitions">For the same, each key column as <c>pg_get_indexdef(oid, k, true)</c> prints it.</param>
/// <param name="Options">For the same, the index's <c>reloptions</c>.</param>
/// <param name="SizeBytes">An estimate: <c>relpages</c> times the block size.</param>
/// <param name="Scans"><c>pg_stat_all_indexes.idx_scan</c>.</param>
/// <param name="LastScan"><c>last_idx_scan</c>, from server version 16.</param>
/// <param name="TuplesRead"><c>idx_tup_read</c>.</param>
/// <param name="TuplesFetched"><c>idx_tup_fetch</c>.</param>
/// <param name="IsReady"><c>indisready</c>.</param>
/// <param name="NotNullColumns">
/// For a partial index, the columns its predicate tests and nothing else does, each only for IS NOT NULL, alone or joined with AND, spelled as the catalog
/// spells the columns; null without a predicate, for any other predicate, and where it was not read.
/// </param>
/// <param name="KeyInColumnCollation">
/// For each key column, aligned with <see cref="KeyColumns" />, whether it is indexed in the column's own collation - the one a comparison or a sort on the column uses; <see langword="true" />
/// for an expression and for a type without a collation; <see langword="null" /> where it was not read, which is judged as <see langword="true" /> throughout.
/// </param>
internal sealed record CatalogIndex(
    string Name,
    string Definition,
    bool IsPrimary,
    bool IsUnique,
    bool IsValid,
    bool HasPredicate,
    bool HasExpressions,
    IReadOnlyList<string?> KeyColumns,
    string AccessMethod = "btree",
    bool AccessMethodIsPgVector = false,
    IReadOnlyList<string?>? OperatorClasses = null,
    IReadOnlyList<string?>? KeyDefinitions = null,
    IReadOnlyList<string>? Options = null,
    long? SizeBytes = null,
    long? Scans = null,
    DateTimeOffset? LastScan = null,
    long? TuplesRead = null,
    long? TuplesFetched = null,
    bool IsReady = true,
    IReadOnlyList<string>? NotNullColumns = null,
    IReadOnlyList<bool>? KeyInColumnCollation = null)
{
    /// <summary>What it answers of an ordinary read; the engine that has more than one kind of index says it.</summary>
    public CatalogIndexUse Use { get; init; }

    /// <summary>Whether the database keeps the index's definition and neither updates nor uses it (<c>ALTER INDEX ... INACTIVE</c>).</summary>
    public bool Inactive { get; init; }

    /// <summary>What an engine says of the index beyond the badges every engine has; <see langword="null" /> for one with nothing to say.</summary>
    public IReadOnlyList<ColumnTypeNote>? Notes { get; init; }

    /// <summary>
    /// What a page calls an index the database itself lists none by, so that <see cref="Name" /> is only how the studio tells it apart and is never shown; <see langword="null" /> for an index
    /// that has a name of its own.
    /// </summary>
    public string? ShownName { get; init; }
}

/// <summary>Everything the detail view reads about one relation, in one transaction.</summary>
/// <param name="Relation">The relation's own row.</param>
/// <param name="Columns">Its columns.</param>
/// <param name="Constraints">Its constraints, foreign keys excepted.</param>
/// <param name="Indexes">Its indexes.</param>
/// <param name="Triggers">Its triggers.</param>
/// <param name="ForeignKeys">Every foreign key with either end at it, in any schema - the gate decides which ends are named.</param>
/// <param name="Dependencies">For a view or materialized view, everything it reads, followed through other views.</param>
internal sealed record CatalogRelationDetail(
    CatalogRelation Relation,
    IReadOnlyList<CatalogColumn> Columns,
    IReadOnlyList<CatalogConstraint> Constraints,
    IReadOnlyList<CatalogIndex> Indexes,
    IReadOnlyList<CatalogTrigger> Triggers,
    CatalogList<CatalogForeignKey> ForeignKeys,
    CatalogList<CatalogViewDependency> Dependencies)
{
    /// <summary>
    /// For a view or materialized view, the functions, operators, sequences and types it refers to,
    /// followed through other views - what <see cref="Dependencies" /> does not hold, and what decides
    /// whether the view calls code the studio cannot see into, or reaches into a schema the visitor may
    /// not see.
    /// </summary>
    public CatalogList<CatalogViewReference> References { get; init; } = CatalogList<CatalogViewReference>.Empty;
}

/// <summary>A definition, as the engine reconstructs it.</summary>
/// <param name="Sql">The text, or <see langword="null" /> when there is none to show (an aggregate).</param>
/// <param name="Aggregate">For a routine, whether it is an aggregate, which has no body to show.</param>
/// <param name="FunctionSchema">For a trigger, the schema of the function it executes.</param>
internal sealed record CatalogDefinition(string? Sql, bool Aggregate = false, string? FunctionSchema = null)
{
    /// <summary>Whether the text was composed from the catalog rather than kept by the database, so that a page does not say it is the statement the object was created with.</summary>
    public bool Composed { get; init; }
}

/// <summary>One package: a named set of routines with a header and, unless it is only declared, a body.</summary>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="HasBody">Whether it has a body.</param>
/// <param name="Comment">The object comment.</param>
internal sealed record CatalogPackage(string Schema, string Name, bool HasBody, string? Comment);

/// <summary>One exception a database declares, raised by its routines.</summary>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Number">The number the database gave it.</param>
/// <param name="Message">The message it is raised with, or <see langword="null" />.</param>
/// <param name="Comment">The object comment.</param>
internal sealed record CatalogException(string Schema, string Name, int Number, string? Message, string? Comment);

/// <summary>One object on one side of a dependency of another, as the engine records it.</summary>
/// <param name="Kind">What the listed object is.</param>
/// <param name="Schema">Its schema.</param>
/// <param name="Name">Its name.</param>
/// <param name="Part">The column (or, of a package, the routine) of the used side that is involved, or <see langword="null" />.</param>
/// <param name="Through">
/// The part of the using side that holds the dependency (a trigger, an index, a check, a computed column, a foreign key), in the engine's words, or
/// <see langword="null" /> when the object itself does.
/// </param>
/// <param name="Table">For a trigger listed as itself, the table it is on; empty for one on the database.</param>
internal sealed record CatalogDependency(
    DatabaseObjectKind Kind,
    string Schema,
    string Name,
    string? Part,
    string? Through = null,
    string? Table = null);

/// <summary>What one object uses and what uses it, direct only.</summary>
/// <param name="Uses">What it uses.</param>
/// <param name="UsedBy">What uses it.</param>
internal sealed record CatalogUses(CatalogList<CatalogDependency> Uses, CatalogList<CatalogDependency> UsedBy);

/// <summary>Whether a column is generated, and how.</summary>
internal enum CatalogGeneratedKind
{
    /// <summary>An ordinary column.</summary>
    None,

    /// <summary>Computed when written and stored.</summary>
    Stored,

    /// <summary>Computed when read.</summary>
    Virtual,
}

/// <summary>Whether a routine can change what it returns for the same arguments.</summary>
internal enum CatalogVolatility
{
    /// <summary>It always returns the same for the same arguments.</summary>
    Immutable,

    /// <summary>It returns the same within one statement.</summary>
    Stable,

    /// <summary>It may return something else on every call.</summary>
    Volatile,
}

/// <summary>Whether and when a trigger fires.</summary>
internal enum DatabaseTriggerState
{
    /// <summary>It fires in an ordinary session.</summary>
    Enabled,

    /// <summary>It does not fire.</summary>
    Disabled,

    /// <summary>It fires only where the session replicates.</summary>
    ReplicaOnly,

    /// <summary>It fires whatever the session's replication role is.</summary>
    Always,
}
/// <summary>Which parts of the catalog a read wants.</summary>
[Flags]
internal enum CatalogParts
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>Tables, views, materialized views, foreign tables.</summary>
    Relations = 1,

    /// <summary>Functions and their kin.</summary>
    Routines = 2,

    /// <summary>Triggers.</summary>
    Triggers = 4,

    /// <summary>Sequences.</summary>
    Sequences = 8,

    /// <summary>Types.</summary>
    Types = 16,

    /// <summary>Foreign keys with either end in the set.</summary>
    ForeignKeys = 32,

    /// <summary>
    /// What the views in the set read - the relations, and (in <see cref="CatalogSnapshot.ViewReferences" />)
    /// the functions, operators, sequences and types they refer to.
    /// </summary>
    ViewDependencies = 64,

    /// <summary>Packages, where the engine has them.</summary>
    Packages = 128,

    /// <summary>Declared exceptions, where the engine has them.</summary>
    Exceptions = 256,

    /// <summary>Every listing kind.</summary>
    Listings = Relations | Routines | Triggers | Sequences | Types | Packages | Exceptions,
}

/// <summary>The parts of the catalog one read asked for; a part not asked for is empty.</summary>
/// <param name="Relations">Relations.</param>
/// <param name="Routines">Routines.</param>
/// <param name="Triggers">Triggers.</param>
/// <param name="Sequences">Sequences.</param>
/// <param name="Types">Types.</param>
/// <param name="ForeignKeys">Foreign keys.</param>
/// <param name="ViewDependencies">View dependencies.</param>
internal sealed record CatalogSnapshot(
    CatalogList<CatalogRelation> Relations,
    CatalogList<CatalogRoutine> Routines,
    CatalogList<CatalogTrigger> Triggers,
    CatalogList<CatalogSequence> Sequences,
    CatalogList<CatalogType> Types,
    CatalogList<CatalogForeignKey> ForeignKeys,
    CatalogList<CatalogViewDependency> ViewDependencies)
{
    /// <summary>Nothing at all.</summary>
    public static CatalogSnapshot Empty { get; } = new(
        CatalogList<CatalogRelation>.Empty,
        CatalogList<CatalogRoutine>.Empty,
        CatalogList<CatalogTrigger>.Empty,
        CatalogList<CatalogSequence>.Empty,
        CatalogList<CatalogType>.Empty,
        CatalogList<CatalogForeignKey>.Empty,
        CatalogList<CatalogViewDependency>.Empty);

    /// <summary>
    /// The functions, operators, sequences and types the views in the set refer to - read with
    /// <see cref="CatalogParts.ViewDependencies" />, and what decides whether a view calls code the studio
    /// cannot see into.
    /// </summary>
    public CatalogList<CatalogViewReference> ViewReferences { get; init; } = CatalogList<CatalogViewReference>.Empty;

    /// <summary>Packages, read with <see cref="CatalogParts.Packages" />.</summary>
    public CatalogList<CatalogPackage> Packages { get; init; } = CatalogList<CatalogPackage>.Empty;

    /// <summary>Exceptions, read with <see cref="CatalogParts.Exceptions" />.</summary>
    public CatalogList<CatalogException> Exceptions { get; init; } = CatalogList<CatalogException>.Empty;
}
