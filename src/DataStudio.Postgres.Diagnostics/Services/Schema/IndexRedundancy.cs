using DataStudio.Database.Services.Schema;
using DataStudio.Postgres.Internal.Sql;

namespace DataStudio.Postgres.Services.Schema;

/// <summary>An index another index on the same table already covers.</summary>
/// <param name="Index">The redundant one.</param>
/// <param name="CoveredBy">The one that covers it.</param>
/// <param name="Kind">How.</param>
internal sealed record RedundantIndex(HealthIndexRow Index, HealthIndexRow CoveredBy, RedundancyKind Kind);

/// <summary>
/// Finds the indexes on a table that another valid index on the same table already does the job of. Pure:
/// the T04 check and its unit tests hand it rows.
/// </summary>
/// <remarks>
/// <para>
/// <b>Conservative on purpose.</b> An index is called redundant only when another one answers every query it
/// can answer, and enforces everything it enforces:
/// </para>
/// <list type="bullet">
/// <item>the same access method, and the same predicate - a partial index is smaller than the whole one and
/// may be the one the planner prefers, and a whole index does not cover a partial one's rows' order;</item>
/// <item>each of its key columns equal, in order, to the other's - the same column or expression text (as
/// <c>pg_get_indexdef(oid, k, true)</c> prints it), operator class, collation, and sort order;</item>
/// <item>fewer keys only for a b-tree, where a leading prefix is what a lookup uses - a GIN or GiST index's
/// columns are not searched left to right in the same way, so for those only an exact duplicate counts;</item>
/// <item>its <c>INCLUDE</c> columns all among the other's columns, so an index-only scan it allows still is; the
/// same keys with a cover that only adds <c>INCLUDE</c> columns are <see cref="RedundancyKind.Include" />, never
/// an exact duplicate;</item>
/// <item>never a primary key, and never a unique index unless the other is unique on exactly the same keys -
/// a unique index on <c>(a)</c> enforces more than one on <c>(a, b)</c>, and nothing non-unique covers a
/// uniqueness constraint (an exclusion constraint's index is not unique, so it covers none either);</item>
/// <item>nor a unique index the other enforces less than: a <c>NULLS NOT DISTINCT</c> one
/// (<c>indnullsnotdistinct</c>, PostgreSQL 15) also forbids duplicate nulls, so only another
/// <c>NULLS NOT DISTINCT</c> index covers it; and an immediate one (<c>indimmediate</c>) checks at every
/// statement and is the only kind <c>ON CONFLICT</c> can use, so a <c>DEFERRABLE</c> one does not cover it;</item>
/// <item>never an exclusion constraint's index (<c>indisexclusion</c>): it enforces its constraint whatever
/// else answers its queries;</item>
/// <item>never an index whose keys differ only in direction (<c>(b DESC)</c> beside <c>(b, a)</c>) or in access
/// method (a hash index beside a b-tree on the same column): a backward scan, or a b-tree's equality lookup,
/// answers its queries too, but such pairs are rare and often deliberate, and leaving them unreported errs on
/// the safe side (#184).</item>
/// </list>
/// <para>
/// <b>An index built on one partition</b> (<see cref="HealthIndexRow.Partition" />, #178) is compared with the table's own valid indexes -
/// a valid partitioned index has an attached copy on every partition - and the other indexes built on the same partition, and never the
/// other way round: a table's own index is never redundant because of one partition's. One attached to a partitioned index of its
/// partition (<see cref="HealthIndexRow.AttachedElsewhere" />) is never reported, since it cannot be dropped alone.
/// </para>
/// <para>
/// Of two exact duplicates only one is reported: the one <c>keepRank</c> ranks lower (a foreign key's index,
/// the replica identity, the primary key and Marten's own declarations are kept over a hand-made index, and a
/// constraint's index over a plain one), and between equals the one whose name sorts last. The check never
/// reports an index a foreign key depends on or the replica identity, whatever the rank says (#184).
/// </para>
/// </remarks>
internal static class IndexRedundancy
{
    private static readonly Rule Shared = new();

    /// <summary>Every redundant index among <paramref name="indexes" />, each with the index that covers it.</summary>
    /// <param name="indexes">Indexes on any number of tables; only indexes on the same table are compared.</param>
    /// <param name="keepRank">How much an index is worth keeping, for choosing between exact duplicates.</param>
    /// <param name="mayCover">
    /// Whether an index may be anyone's cover; <see langword="null" /> when every one may. One for which it answers
    /// <see langword="false" /> is never a cover, and the tie-break between two exact duplicates applies only when both may
    /// cover: of two where only the other may, the one that may not is reported, redundant to the other (T04 and T05 judge
    /// together, so an index T05 reports is not the one T04 asks to keep).
    /// </param>
    public static IReadOnlyList<RedundantIndex> Find(
        IReadOnlyList<HealthIndexRow> indexes,
        Func<HealthIndexRow, int>? keepRank = null,
        Func<HealthIndexRow, bool>? mayCover = null) =>
        [.. Shared.Find(indexes, keepRank, mayCover).Select(static x => new RedundantIndex(x.Index, x.CoveredBy, x.Kind))];

    /// <summary>
    /// Whether <paramref name="cover" /> does all of <paramref name="index" />'s job, and how - or
    /// <see langword="null" />.
    /// </summary>
    internal static RedundancyKind? Covers(HealthIndexRow cover, HealthIndexRow index) => Shared.Covers(cover, index);

    /// <summary>
    /// The cover's non-key (<c>INCLUDE</c>) columns that are not among <paramref name="index" />'s columns, in the
    /// cover's order.
    /// </summary>
    internal static IReadOnlyList<string> IncludedBeyond(HealthIndexRow index, HealthIndexRow cover) => Shared.IncludedBeyond(index, cover);

    /// <summary>
    /// The predicate of a partial index, from its <c>pg_get_indexdef</c> text - what follows the
    /// top-level <c>WHERE</c> after the column list - or <see langword="null" /> for a whole one.
    /// </summary>
    /// <remarks>
    /// Read from the definition rather than with <c>pg_get_expr(indpred, indrelid)</c>, which opens the table;
    /// and compared as text, which is sound because both definitions are deparsed by the same server, from the
    /// same table, with the same <c>search_path</c>. Quotes and parentheses are skipped over, so a column or a
    /// literal that spells "where" is not mistaken for the clause.
    /// </remarks>
    internal static string? Predicate(string definition)
    {
        if (string.IsNullOrEmpty(definition))
        {
            return null;
        }

        int at = OutsideQuotes(definition, " USING ", 0);
        int open = at < 0 ? -1 : definition.IndexOf('(', at);
        if (open < 0)
        {
            return null;
        }

        int close = Matching(definition, open);
        if (close < 0)
        {
            return null;
        }

        int where = OutsideQuotes(definition, " WHERE ", close + 1);
        return where < 0 ? null : definition[(where + " WHERE ".Length)..].Trim();
    }

    private static T? At<T>(IReadOnlyList<T> values, int index) where T : struct =>
        index < values.Count ? values[index] : null;

    /// <summary>
    /// Whether <paramref name="other" /> may cover <paramref name="candidate" /> by where each is built (#178): an index of the table
    /// is compared with the table's others only, and one built on a partition alone with the table's own and that partition's others -
    /// never the other way round, since an index of one partition covers that partition only.
    /// </summary>
    private static bool SamePlace(HealthIndexRow candidate, HealthIndexRow other) =>
        candidate.Partition is null
            ? other.Partition is null
            : other.Partition is null
              || (string.Equals(other.Partition, candidate.Partition, StringComparison.Ordinal)
                  && string.Equals(other.PartitionSchema, candidate.PartitionSchema, StringComparison.Ordinal));

    /// <summary>
    /// Whether, of two exact duplicates, <paramref name="other" /> could be the one reported: an index of the table never is when
    /// <paramref name="candidate" /> is built on a partition, and one attached to a partitioned index never is (#178). Where it could
    /// not, the candidate is the one that goes, whatever the ranks say.
    /// </summary>
    private static bool Reportable(HealthIndexRow candidate, HealthIndexRow other) =>
        other.Partition is null ? candidate.Partition is null : !other.AttachedElsewhere;

    /// <summary>Where <paramref name="token" /> first appears at parenthesis depth zero and outside quotes.</summary>
    private static int OutsideQuotes(string text, string token, int start)
    {
        int depth = 0;
        char? quote = null;

        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];

            if (quote is { } q)
            {
                if (c == q)
                {
                    quote = null;
                }

                continue;
            }

            switch (c)
            {
                case '\'' or '"':
                    quote = c;
                    continue;
                case '(':
                    depth++;
                    continue;
                case ')':
                    depth--;
                    continue;
            }

            if (depth == 0 && string.CompareOrdinal(text, i, token, 0, token.Length) == 0)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The parenthesis that closes the one at <paramref name="open" />, outside quotes.</summary>
    private static int Matching(string text, int open)
    {
        int depth = 0;
        char? quote = null;

        for (int i = open; i < text.Length; i++)
        {
            char c = text[i];

            if (quote is { } q)
            {
                if (c == q)
                {
                    quote = null;
                }

                continue;
            }

            if (c is '\'' or '"')
            {
                quote = c;
            }
            else if (c == '(')
            {
                depth++;
            }
            else if (c == ')' && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The shared judgement (<see cref="IndexRedundancyRule{TIndex}" />), over the facts of a Postgres index.</summary>
    private sealed class Rule : IndexRedundancyRule<HealthIndexRow>
    {
        public override string TableKey(HealthIndexRow index) => index.TableKey;

        public override string Name(HealthIndexRow index) => index.Name;

        public override IReadOnlyList<string> Columns(HealthIndexRow index) => index.Columns;

        public override int KeyColumnCount(HealthIndexRow index) => index.KeyColumnCount;

        public override string? Predicate(HealthIndexRow index) => IndexRedundancy.Predicate(index.Definition);

        public override string? Method(HealthIndexRow index) => index.AccessMethod;

        // Only a b-tree's columns are searched left to right.
        public override bool PrefixServes(HealthIndexRow index) => string.Equals(index.AccessMethod, "btree", StringComparison.Ordinal);

        public override bool IsValid(HealthIndexRow index) => index.IsValid;

        // A primary key, and an exclusion constraint's index, enforce their constraint whatever else answers their queries.
        public override bool IsKept(HealthIndexRow index) => index.IsPrimaryKey || index.IsExclusion;

        // One attached to a partitioned index cannot be dropped alone (#178).
        public override bool CannotBeDroppedAlone(HealthIndexRow index) => index.AttachedElsewhere;

        public override bool IsUnique(HealthIndexRow index) => index.IsUnique;

        // What a unique index enforces beyond uniqueness: duplicate nulls refused too, and a check at every statement.
        public override bool EnforcesMore(HealthIndexRow index, HealthIndexRow cover) =>
            (index.NullsNotDistinct && !cover.NullsNotDistinct) || (index.IsImmediate && !cover.IsImmediate);

        public override bool SameKey(HealthIndexRow index, HealthIndexRow cover, int key) =>
            base.SameKey(index, cover, key)
            && At(index.OperatorClasses, key) == At(cover.OperatorClasses, key)
            && At(index.Collations, key) == At(cover.Collations, key)
            && At(index.Options, key) == At(cover.Options, key);

        public override bool MayBeCompared(HealthIndexRow candidate, HealthIndexRow other) => SamePlace(candidate, other);

        public override bool CouldBeReported(HealthIndexRow candidate, HealthIndexRow other) => Reportable(candidate, other);

        public override int KeepRank(HealthIndexRow index) => index.IsPrimaryKey ? 2 : index.IsUnique ? 1 : 0;
    }
}
