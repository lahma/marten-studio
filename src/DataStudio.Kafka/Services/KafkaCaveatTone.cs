using DataStudio.Kafka.Core.Windows;

namespace DataStudio.Kafka.Services;

/// <summary>
/// What a sentence of the caveats strip says (UX3-KAFKA-ROWS 2/4, D55: weight follows importance). Every sentence the two words types build (<c>KafkaSearchText.Caveats</c> and
/// <c>KafkaTailText.Caveats</c>) has exactly one kind, and a kind is on one side of the line: <see cref="KafkaCaveatTone.Warning" /> kinds say that something inside what was asked
/// was not read or could not be judged; <see cref="KafkaCaveatTone.Neutral" /> kinds are general notes. A kind in neither list fails a test, so a later sentence cannot be forgotten.
/// </summary>
internal enum KafkaCaveatKind
{
    /// <summary>A key search read only the partitions the key maps to.</summary>
    PrunedPartitions,

    /// <summary>The host's record index narrowed the ranges read (D48).</summary>
    RecordIndex,

    /// <summary>A partition was not read to its end: READ refused, offsets deleted, no progress, or not reached.</summary>
    PartitionNotRead,

    /// <summary>Records lost to retention, before or during the read.</summary>
    RetentionGap,

    /// <summary>A topic the read refused or could not read.</summary>
    TopicRefusal,

    /// <summary>Records the predicate could not judge.</summary>
    Undecidable,

    /// <summary>Records with no timestamp that a window could not judge, and so left out.</summary>
    NoTimestamp,

    /// <summary>Records with no timestamp that a tail judged all the same (it has no window): a note, nothing was left out.</summary>
    NoTimestampJudged,

    /// <summary>A partition stopped at the last stable offset.</summary>
    StoppedAtLastStableOffset,

    /// <summary>Offsets a tail skipped by jumping to now.</summary>
    SkippedByJump,

    /// <summary>A partition a resumed tail reads from its end (added after the tail started, or recreated or truncated): what was written to it while the tail was paused is never read.</summary>
    TailReadsFromEnd,

    /// <summary>Records read past the window's edges and left out by their own timestamp.</summary>
    OutsideWindow,

    /// <summary>A consumer that could not use its group (expected without a group ACL; nothing was affected).</summary>
    GroupRefusal,

    /// <summary>A general note about a window or a plan: compaction, tiered storage, a partition added later, the margin, uncommitted records, a configuration that could not be read.</summary>
    GeneralNote,
}

/// <summary>The line between the two tones of the caveats strip, and the kind of each window note.</summary>
internal static class KafkaCaveatTone
{
    /// <summary>The kinds that say something inside what was asked was not read or could not be judged: the strip keeps its warning tone for them.</summary>
    public static readonly IReadOnlyList<KafkaCaveatKind> Warning =
    [
        KafkaCaveatKind.PrunedPartitions,
        KafkaCaveatKind.RecordIndex,
        KafkaCaveatKind.PartitionNotRead,
        KafkaCaveatKind.RetentionGap,
        KafkaCaveatKind.TopicRefusal,
        KafkaCaveatKind.Undecidable,
        KafkaCaveatKind.NoTimestamp,
        KafkaCaveatKind.StoppedAtLastStableOffset,
        KafkaCaveatKind.SkippedByJump,
        KafkaCaveatKind.TailReadsFromEnd,
    ];

    /// <summary>The kinds that are notes: a strip that holds only these is drawn in the neutral tone.</summary>
    public static readonly IReadOnlyList<KafkaCaveatKind> Neutral =
    [
        KafkaCaveatKind.OutsideWindow,
        KafkaCaveatKind.NoTimestampJudged,
        KafkaCaveatKind.GroupRefusal,
        KafkaCaveatKind.GeneralNote,
    ];

    private static readonly Dictionary<Type, KafkaCaveatKind> WindowNotes = new()
    {
        [typeof(WindowNote.RetentionGap)] = KafkaCaveatKind.RetentionGap,
        [typeof(WindowNote.PartitionsPruned)] = KafkaCaveatKind.PrunedPartitions,
        [typeof(WindowNote.StoppedAtLso)] = KafkaCaveatKind.StoppedAtLastStableOffset,
        [typeof(WindowNote.IncludesUncommitted)] = KafkaCaveatKind.GeneralNote,
        [typeof(WindowNote.CreateTimeMargin)] = KafkaCaveatKind.GeneralNote,
        [typeof(WindowNote.PartitionsFixed)] = KafkaCaveatKind.GeneralNote,
        [typeof(WindowNote.PartitionAddedToTail)] = KafkaCaveatKind.TailReadsFromEnd,
        [typeof(WindowNote.TailPositionPastEnd)] = KafkaCaveatKind.TailReadsFromEnd,
        [typeof(WindowNote.CompactedTopic)] = KafkaCaveatKind.GeneralNote,
        [typeof(WindowNote.TieredStorage)] = KafkaCaveatKind.GeneralNote,
        [typeof(WindowNote.ConfigNotReadable)] = KafkaCaveatKind.GeneralNote,
        [typeof(WindowNote.ApiUnsupported)] = KafkaCaveatKind.GeneralNote,
    };

    /// <summary>Whether a kind keeps the strip's warning tone.</summary>
    /// <param name="kind">The kind.</param>
    public static bool IsWarning(KafkaCaveatKind kind) => Warning.Contains(kind);

    /// <summary>The kinds of window note the engine has, which a test walks.</summary>
    public static IReadOnlyCollection<Type> WindowNoteTypes => WindowNotes.Keys;

    /// <summary>The kind of a window note's sentence. A note type that is not in the table throws, so that a new one is placed on a side of the line before it is shown.</summary>
    /// <param name="note">The note.</param>
    public static KafkaCaveatKind KindOf(WindowNote note)
    {
        ArgumentNullException.ThrowIfNull(note);

        return WindowNotes[note.GetType()];
    }
}

/// <summary>The sentences of a caveats strip, in the order the words type gives them, and how many of them say something was not read or could not be judged.</summary>
/// <param name="Sentences">The sentences, decisive first.</param>
/// <param name="Warnings">How many of them are of the kinds in <see cref="KafkaCaveatTone.Warning" />. Not a prefix: a window's notes come last and may hold one.</param>
internal readonly record struct KafkaCaveatList(IReadOnlyList<string> Sentences, int Warnings)
{
    /// <summary>The list that says nothing.</summary>
    public static KafkaCaveatList Empty { get; } = new([], 0);

    /// <summary>Whether the strip keeps its warning tone.</summary>
    public bool IsWarning => Warnings > 0;
}

/// <summary>Builds a <see cref="KafkaCaveatList" /> one sentence at a time: a sentence already there is not added again, and is not counted again.</summary>
internal sealed class KafkaCaveatBuilder
{
    private readonly List<string> sentences = [];
    private int warnings;

    /// <summary>Adds a sentence of a kind, unless the same sentence is there already.</summary>
    /// <param name="kind">What the sentence says.</param>
    /// <param name="sentence">The sentence.</param>
    public void Add(KafkaCaveatKind kind, string sentence)
    {
        if (sentences.Contains(sentence, StringComparer.Ordinal))
        {
            return;
        }

        sentences.Add(sentence);

        if (KafkaCaveatTone.IsWarning(kind))
        {
            warnings++;
        }
    }

    /// <summary>The list built so far.</summary>
    public KafkaCaveatList Build() => new(sentences, warnings);
}
