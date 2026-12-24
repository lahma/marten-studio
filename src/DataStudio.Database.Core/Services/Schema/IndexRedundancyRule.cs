namespace DataStudio.Database.Services.Schema;

/// <summary>How one index makes another redundant.</summary>
internal enum RedundancyKind
{
    /// <summary>The same keys, operator classes, collations, order and predicate: two indexes doing one job.</summary>
    Duplicate,

    /// <summary>Its keys are a leading prefix of another's, which answers every lookup it answers.</summary>
    Prefix,

    /// <summary>The same keys, and the other also carries <c>INCLUDE</c> columns this one does not.</summary>
    Include,
}

/// <summary>An index another index on the same table already covers, as an engine's facts hand it in.</summary>
/// <typeparam name="TIndex">The engine's index.</typeparam>
/// <param name="Index">The redundant one.</param>
/// <param name="CoveredBy">The one that covers it.</param>
/// <param name="Kind">How.</param>
internal sealed record CoveredIndex<TIndex>(TIndex Index, TIndex CoveredBy, RedundancyKind Kind)
    where TIndex : class;

/// <summary>What every module's redundant-index finding is called.</summary>
internal static class IndexRedundancyTitle
{
    /// <summary>The title, which says which of the two is the one to drop.</summary>
    /// <param name="redundant">The redundant index, with where it is when its name alone does not say.</param>
    /// <param name="cover">The index that covers it.</param>
    public static string Of(string redundant, string cover) => "Index " + redundant + " is redundant: " + cover + " already answers every lookup it answers";
}

/// <summary>
/// Which indexes of a table another index of the same table already does the job of: the one judgement every database module's redundant-index check shares, over
/// the facts its engine hands in. Pure: an engine says what its indexes are by overriding the members below.
/// </summary>
/// <remarks>
/// <para>
/// <b>Conservative on purpose.</b> An index is called redundant only when another one answers every query it can answer, and enforces everything it enforces: the
/// same access method and the same predicate; each of its key columns the same, in order, as the other's (<see cref="SameKey" />); fewer keys only where a leading
/// prefix is what a lookup uses (<see cref="PrefixServes" />); its non-key columns all among the other's; never one that enforces what the other does not
/// (uniqueness, and whatever <see cref="EnforcesMore" /> says); and never one that is kept whatever covers it (<see cref="IsKept" />).
/// </para>
/// <para>
/// Of two exact duplicates only one is reported: the one the rank keeps less (<see cref="KeepRank" />, or the caller's), and between equals the one whose name sorts
/// last.
/// </para>
/// <para>
/// A default here is what an engine without the matter does: every index maintained and used, one access method, no non-key columns, nothing enforced beyond
/// uniqueness, every index of a table comparable with every other.
/// </para>
/// </remarks>
/// <typeparam name="TIndex">The engine's index, compared by reference.</typeparam>
internal abstract class IndexRedundancyRule<TIndex>
    where TIndex : class
{
    /// <summary>The table the index is on, as a key compared ordinally: only indexes of one table are compared.</summary>
    /// <param name="index">The index.</param>
    public abstract string TableKey(TIndex index);

    /// <summary>The index's name.</summary>
    /// <param name="index">The index.</param>
    public abstract string Name(TIndex index);

    /// <summary>Its columns, the key columns first and then the non-key ones, compared ordinally.</summary>
    /// <param name="index">The index.</param>
    public abstract IReadOnlyList<string> Columns(TIndex index);

    /// <summary>How many of <see cref="Columns" /> are key columns.</summary>
    /// <param name="index">The index.</param>
    public virtual int KeyColumnCount(TIndex index) => Columns(index).Count;

    /// <summary>Its predicate as text, or <see langword="null" /> for a whole index: two indexes are compared only where these are equal.</summary>
    /// <param name="index">The index.</param>
    public abstract string? Predicate(TIndex index);

    /// <summary>Its access method, or <see langword="null" /> where the engine has one only.</summary>
    /// <param name="index">The index.</param>
    public virtual string? Method(TIndex index) => null;

    /// <summary>Whether an index of fewer keys may be covered by one that leads with them: a leading part of an ordered index is what a lookup uses.</summary>
    /// <param name="index">The index with the fewer keys.</param>
    public virtual bool PrefixServes(TIndex index) => true;

    /// <summary>Whether the engine maintains and uses it: an index that is not neither covers nor is reported.</summary>
    /// <param name="index">The index.</param>
    public virtual bool IsValid(TIndex index) => true;

    /// <summary>Whether it stays whatever else answers its queries, so it is never redundant: it enforces a constraint only it enforces.</summary>
    /// <param name="index">The index.</param>
    public virtual bool IsKept(TIndex index) => false;

    /// <summary>Whether it cannot be dropped by itself, so it is never reported; it may still cover.</summary>
    /// <param name="index">The index.</param>
    public virtual bool CannotBeDroppedAlone(TIndex index) => false;

    /// <summary>Whether it refuses duplicates: only another that does, on exactly the same keys, covers it.</summary>
    /// <param name="index">The index.</param>
    public abstract bool IsUnique(TIndex index);

    /// <summary>Whether a unique <paramref name="index" /> enforces something <paramref name="cover" />, unique on the same keys, does not.</summary>
    /// <param name="index">The unique index.</param>
    /// <param name="cover">The unique index that would cover it.</param>
    public virtual bool EnforcesMore(TIndex index, TIndex cover) => false;

    /// <summary>Whether key column <paramref name="key" /> is the same in both: by default the column's text in <see cref="Columns" />.</summary>
    /// <param name="index">The index.</param>
    /// <param name="cover">The index that would cover it.</param>
    /// <param name="key">The key column's place, zero based.</param>
    public virtual bool SameKey(TIndex index, TIndex cover, int key) => string.Equals(Columns(index)[key], Columns(cover)[key], StringComparison.Ordinal);

    /// <summary>Whether <paramref name="other" /> may be compared with <paramref name="candidate" /> at all, by where each is built.</summary>
    /// <param name="candidate">The index that may be redundant.</param>
    /// <param name="other">The index that would cover it.</param>
    public virtual bool MayBeCompared(TIndex candidate, TIndex other) => true;

    /// <summary>
    /// Whether, of two exact duplicates, <paramref name="other" /> could be the one reported. Where it could not, the candidate is the one that goes, whatever the
    /// ranks say.
    /// </summary>
    /// <param name="candidate">The index that may be redundant.</param>
    /// <param name="other">Its duplicate.</param>
    public virtual bool CouldBeReported(TIndex candidate, TIndex other) => true;

    /// <summary>How much an index is worth keeping, for choosing between exact duplicates when the caller does not say.</summary>
    /// <param name="index">The index.</param>
    public virtual int KeepRank(TIndex index) => IsUnique(index) ? 1 : 0;

    /// <summary>Every redundant index among <paramref name="indexes" />, each with the index that covers it.</summary>
    /// <param name="indexes">Indexes on any number of tables; only indexes on the same table are compared.</param>
    /// <param name="keepRank">How much an index is worth keeping, for choosing between exact duplicates; <see langword="null" /> for <see cref="KeepRank" />.</param>
    /// <param name="mayCover">
    /// Whether an index may be anyone's cover; <see langword="null" /> when every one may. One for which it answers <see langword="false" /> is never a cover, and
    /// the tie-break between two exact duplicates applies only when both may cover: of two where only the other may, the one that may not is reported, redundant to
    /// the other.
    /// </param>
    public IReadOnlyList<CoveredIndex<TIndex>> Find(IReadOnlyList<TIndex> indexes, Func<TIndex, int>? keepRank = null, Func<TIndex, bool>? mayCover = null)
    {
        ArgumentNullException.ThrowIfNull(indexes);

        Func<TIndex, int> rank = keepRank ?? KeepRank;
        List<CoveredIndex<TIndex>> found = [];

        foreach (IGrouping<string, TIndex> table in indexes.GroupBy(TableKey, StringComparer.Ordinal))
        {
            TIndex[] onTable = [.. table.OrderBy(Name, StringComparer.Ordinal)];

            foreach (TIndex candidate in onTable)
            {
                if (!IsValid(candidate) || IsKept(candidate) || CannotBeDroppedAlone(candidate))
                {
                    continue;
                }

                CoveredIndex<TIndex>? best = null;

                foreach (TIndex other in onTable)
                {
                    if (ReferenceEquals(other, candidate) || !IsValid(other) || !MayBeCompared(candidate, other) || (mayCover is not null && !mayCover(other)))
                    {
                        continue;
                    }

                    if (Covers(other, candidate) is not { } kind)
                    {
                        continue;
                    }

                    // Two exact duplicates cover each other; only the one that loses is reported - unless the candidate may not
                    // cover, which leaves the other the only one that can, so the candidate goes.
                    if (kind == RedundancyKind.Duplicate
                        && Covers(candidate, other) is RedundancyKind.Duplicate
                        && (mayCover is null || mayCover(candidate))
                        && CouldBeReported(candidate, other)
                        && !Loses(candidate, other, rank))
                    {
                        continue;
                    }

                    // The best cover: the fewest keys, then the fewest columns (an exact duplicate over a wider INCLUDE
                    // cover), then the first in name order.
                    if (best is null
                        || KeyColumnCount(other) < KeyColumnCount(best.CoveredBy)
                        || (KeyColumnCount(other) == KeyColumnCount(best.CoveredBy) && Columns(other).Count < Columns(best.CoveredBy).Count))
                    {
                        best = new CoveredIndex<TIndex>(candidate, other, kind);
                    }
                }

                if (best is not null)
                {
                    found.Add(best);
                }
            }
        }

        return found;
    }

    /// <summary>Whether <paramref name="cover" /> does all of <paramref name="index" />'s job, and how - or <see langword="null" />.</summary>
    /// <param name="cover">The index that would cover the other.</param>
    /// <param name="index">The index that would be covered.</param>
    public RedundancyKind? Covers(TIndex cover, TIndex index)
    {
        ArgumentNullException.ThrowIfNull(cover);
        ArgumentNullException.ThrowIfNull(index);

        if (IsKept(index)
            || !string.Equals(TableKey(cover), TableKey(index), StringComparison.Ordinal)
            || !string.Equals(Method(cover), Method(index), StringComparison.Ordinal)
            || !string.Equals(Predicate(cover), Predicate(index), StringComparison.Ordinal))
        {
            return null;
        }

        int keys = KeyColumnCount(index);
        int coverKeys = KeyColumnCount(cover);

        if (keys <= 0 || keys > coverKeys || keys > Columns(index).Count || coverKeys > Columns(cover).Count)
        {
            return null;
        }

        bool sameKeys = keys == coverKeys;

        if (!sameKeys && !PrefixServes(index))
        {
            return null;
        }

        if (IsUnique(index) && !(IsUnique(cover) && sameKeys && !EnforcesMore(index, cover)))
        {
            return null;
        }

        for (int i = 0; i < keys; i++)
        {
            if (!SameKey(index, cover, i))
            {
                return null;
            }
        }

        HashSet<string> covering = new(Columns(cover), StringComparer.Ordinal);

        for (int i = keys; i < Columns(index).Count; i++)
        {
            if (!covering.Contains(Columns(index)[i]))
            {
                return null;
            }
        }

        if (!sameKeys)
        {
            return RedundancyKind.Prefix;
        }

        return IncludedBeyond(index, cover).Count == 0 ? RedundancyKind.Duplicate : RedundancyKind.Include;
    }

    /// <summary>The cover's non-key columns that are not among <paramref name="index" />'s columns, in the cover's order.</summary>
    /// <param name="index">The covered index.</param>
    /// <param name="cover">The index that covers it.</param>
    public IReadOnlyList<string> IncludedBeyond(TIndex index, TIndex cover)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(cover);

        HashSet<string> own = new(Columns(index), StringComparer.Ordinal);
        IReadOnlyList<string> columns = Columns(cover);
        List<string> beyond = [];

        for (int i = KeyColumnCount(cover); i < columns.Count; i++)
        {
            if (!own.Contains(columns[i]))
            {
                beyond.Add(columns[i]);
            }
        }

        return beyond;
    }

    private bool Loses(TIndex index, TIndex other, Func<TIndex, int> rank)
    {
        int a = rank(index);
        int b = rank(other);

        return a != b ? a < b : string.CompareOrdinal(Name(index), Name(other)) > 0;
    }
}
