using DataStudio.Database.Services.Database;
using DataStudio.Postgres.Services.Schema;

namespace DataStudio.Postgres.Internal.Sql;

/// <summary>
/// Postgres's catalog characters and bits, decoded once, where the catalog is read: <c>relkind</c>, <c>prokind</c>, <c>typtype</c>,
/// <c>contype</c>, <c>tgtype</c>'s bits, the foreign-key action codes and the dependency kinds. Nothing above the reader - the kit's gate,
/// assembler and pages - ever reads one of these characters: it reads <see cref="DatabaseObjectKind" />, <see cref="DatabaseConstraintKind" />
/// and <see cref="CatalogReferenceKind" />.
/// </summary>
internal static class CatalogDecoders
{
    private const int RowBit = 1;
    private const int BeforeBit = 2;
    private const int InsertBit = 4;
    private const int DeleteBit = 8;
    private const int UpdateBit = 16;
    private const int TruncateBit = 32;
    private const int InsteadBit = 64;

    /// <summary>A relation's kind from its <c>relkind</c>.</summary>
    /// <param name="relkind"><c>r</c>, <c>p</c>, <c>v</c>, <c>m</c> or <c>f</c>.</param>
    public static DatabaseObjectKind RelationKind(string relkind) => relkind switch
    {
        "p" => DatabaseObjectKind.PartitionedTable,
        "v" => DatabaseObjectKind.View,
        "m" => DatabaseObjectKind.MaterializedView,
        "f" => DatabaseObjectKind.ForeignTable,
        _ => DatabaseObjectKind.Table,
    };

    /// <summary>A routine's kind from its <c>prokind</c>.</summary>
    /// <param name="prokind"><c>f</c>, <c>p</c>, <c>a</c> or <c>w</c>.</param>
    public static DatabaseObjectKind RoutineKind(string prokind) => prokind switch
    {
        "p" => DatabaseObjectKind.Procedure,
        "a" => DatabaseObjectKind.Aggregate,
        "w" => DatabaseObjectKind.WindowFunction,
        _ => DatabaseObjectKind.Function,
    };

    /// <summary>An identity column's kind from its <c>attidentity</c>.</summary>
    /// <param name="attidentity">Empty, <c>a</c> (always) or <c>d</c> (by default).</param>
    public static DatabaseIdentityKind Identity(string attidentity) => attidentity switch
    {
        "a" => DatabaseIdentityKind.Always,
        "d" => DatabaseIdentityKind.ByDefault,
        _ => DatabaseIdentityKind.None,
    };

    /// <summary>A column's generation from its <c>attgenerated</c>.</summary>
    /// <param name="attgenerated">Empty, <c>s</c> (stored) or, from server version 18, <c>v</c> (virtual).</param>
    public static CatalogGeneratedKind Generated(string attgenerated) => attgenerated switch
    {
        "" => CatalogGeneratedKind.None,
        "v" => CatalogGeneratedKind.Virtual,
        _ => CatalogGeneratedKind.Stored,
    };

    /// <summary>A routine's volatility from its <c>provolatile</c>.</summary>
    /// <param name="provolatile"><c>i</c>, <c>s</c> or <c>v</c>.</param>
    public static CatalogVolatility Volatility(string provolatile) => provolatile switch
    {
        "i" => CatalogVolatility.Immutable,
        "s" => CatalogVolatility.Stable,
        _ => CatalogVolatility.Volatile,
    };

    /// <summary>A trigger's state from its <c>tgenabled</c>.</summary>
    /// <param name="tgenabled"><c>O</c>, <c>D</c>, <c>R</c> or <c>A</c>.</param>
    public static DatabaseTriggerState TriggerState(string tgenabled) => tgenabled switch
    {
        "D" => DatabaseTriggerState.Disabled,
        "R" => DatabaseTriggerState.ReplicaOnly,
        "A" => DatabaseTriggerState.Always,
        _ => DatabaseTriggerState.Enabled,
    };

    /// <summary>A type's kind from its <c>typtype</c>.</summary>
    /// <param name="typtype"><c>e</c>, <c>d</c>, <c>r</c> or <c>c</c>.</param>
    public static DatabaseObjectKind TypeKind(string typtype) => typtype switch
    {
        "e" => DatabaseObjectKind.EnumType,
        "d" => DatabaseObjectKind.DomainType,
        "r" => DatabaseObjectKind.RangeType,
        _ => DatabaseObjectKind.CompositeType,
    };

    /// <summary>A constraint's kind from its <c>contype</c>.</summary>
    /// <param name="contype"><c>p</c>, <c>u</c>, <c>c</c>, <c>x</c> or <c>t</c>.</param>
    public static DatabaseConstraintKind ConstraintKind(string contype) => contype switch
    {
        "p" => DatabaseConstraintKind.PrimaryKey,
        "u" => DatabaseConstraintKind.Unique,
        "c" => DatabaseConstraintKind.Check,
        "x" => DatabaseConstraintKind.Exclusion,
        "t" => DatabaseConstraintKind.ConstraintTrigger,
        _ => DatabaseConstraintKind.Other,
    };

    /// <summary>What an index answers of an ordinary read, from its access method.</summary>
    /// <param name="accessMethod">
    /// <c>amname</c>. Only a <c>btree</c> is walked in order, and a <c>hash</c> index has <c>=</c>. The operators of the others are their operator classes' own (<c>gin</c>, <c>gist</c>,
    /// <c>spgist</c>, pgvector's), <c>brin</c> only narrows a read to block ranges, and what an extension's method does is not known.
    /// </param>
    public static CatalogIndexUse IndexUse(string? accessMethod) => accessMethod switch
    {
        "btree" => CatalogIndexUse.Ordered,
        "hash" => CatalogIndexUse.Equality,
        _ => CatalogIndexUse.Other,
    };

    /// <summary>What a view refers to, from the dependency kind character.</summary>
    /// <param name="kind"><c>f</c> function, <c>o</c> operator, <c>S</c> sequence, <c>t</c> type, <c>n</c> schema, or <c>C</c>, <c>T</c>, <c>D</c>.</param>
    public static CatalogReferenceKind ReferenceKind(string kind) => kind switch
    {
        "f" => CatalogReferenceKind.Function,
        "o" => CatalogReferenceKind.Operator,
        "S" => CatalogReferenceKind.Sequence,
        "t" => CatalogReferenceKind.Type,
        "n" => CatalogReferenceKind.Schema,
        _ => CatalogReferenceKind.Other,
    };

    /// <summary><c>tgtype</c>'s timing bits, in SQL words.</summary>
    public static string TriggerTiming(int type) =>
        (type & BeforeBit) != 0 ? "BEFORE" : (type & InsteadBit) != 0 ? "INSTEAD OF" : "AFTER";

    /// <summary>Whether <c>tgtype</c> says the trigger fires per row.</summary>
    public static bool TriggerForEachRow(int type) => (type & RowBit) != 0;

    /// <summary><c>tgtype</c>'s event bits, in SQL words and SQL's order.</summary>
    public static IReadOnlyList<string> TriggerEvents(int type)
    {
        List<string> events = [];

        if ((type & InsertBit) != 0)
        {
            events.Add("INSERT");
        }

        if ((type & UpdateBit) != 0)
        {
            events.Add("UPDATE");
        }

        if ((type & DeleteBit) != 0)
        {
            events.Add("DELETE");
        }

        if ((type & TruncateBit) != 0)
        {
            events.Add("TRUNCATE");
        }

        return events;
    }

    /// <summary>A foreign key action code, in SQL words.</summary>
    /// <param name="code"><c>confdeltype</c> or <c>confupdtype</c>.</param>
    public static string ForeignKeyAction(string code) => code switch
    {
        "r" => "restrict",
        "c" => "cascade",
        "n" => "set null",
        "d" => "set default",
        _ => "no action",
    };

    /// <summary>
    /// Whether an index serves a foreign key's lookup at all (<see cref="ForeignKeyCoverage.Judge" />, T15's rule): <see langword="false" /> only when no usable
    /// index leads with any of its columns; <see langword="null" /> when its columns were not read, so nothing is said either way.
    /// </summary>
    /// <param name="attributes">The key's columns (<c>conkey</c>).</param>
    /// <param name="partitionKey">The pointing table's partition key columns.</param>
    /// <param name="indexes">The indexes on the pointing table.</param>
    /// <param name="cast">The key's columns the lookup compares through a cast (<see cref="ForeignKeyCoverage.Judge" />).</param>
    /// <param name="partitions">
    /// How many leaf partitions the pointing table has, or <see langword="null" /> when it is not partitioned. Above zero, with an
    /// index built on a partition among <paramref name="indexes" />, the key is judged partition by partition
    /// (<see cref="ForeignKeyCoverage.JudgeAcrossPartitions" />, #178).
    /// </param>
    public static bool? Covered(
        IReadOnlyList<short> attributes,
        IReadOnlyList<short> partitionKey,
        IReadOnlyList<CoveringIndexCandidate> indexes,
        IReadOnlyList<short> cast,
        int? partitions = null)
    {
        if (attributes.Count == 0)
        {
            return null;
        }

        return partitions is > 0 && indexes.Any(static x => x.Partition is not null)
            ? ForeignKeyCoverage.JudgeAcrossPartitions(attributes, partitionKey, indexes, partitions.Value, cast: cast).Cover != ForeignKeyCover.None
            : ForeignKeyCoverage.Judge(attributes, partitionKey, indexes, cast: cast) != ForeignKeyCover.None;
    }
}
