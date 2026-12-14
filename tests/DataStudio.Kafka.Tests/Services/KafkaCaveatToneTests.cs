using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Windows;
using DataStudio.Kafka.Services;

namespace DataStudio.Kafka.Tests.Services;

/// <summary>
/// The two weights of the caveats strip (UX3-KAFKA-ROWS 2/4, D55): every kind of sentence the words types can produce is on one side of the line, a kind that is on neither
/// fails here, and the number the words type hands the strip counts exactly the sentences that say something inside what was asked was not read or could not be judged.
/// </summary>
public class KafkaCaveatToneTests
{
    private static KafkaScanResult Result(
        long outside = 0,
        long noTimestamp = 0,
        int groupRefusals = 0,
        IReadOnlyList<KafkaScanGap>? gaps = null,
        IReadOnlyList<WindowNote>? notes = null,
        IReadOnlyList<KafkaTopicRefusal>? refusals = null,
        PartitionEndState state = PartitionEndState.EndOfWindow) =>
        new(
            Guid.Empty,
            KafkaScanStopReason.Completed,
            TimeSpan.FromSeconds(1),
            [new KafkaPartitionResult("orders", 0, 0, 1, 1, state, 0, 0, 0, 0, 0)],
            1,
            2_048,
            0,
            0,
            outside,
            noTimestamp,
            groupRefusals,
            new Dictionary<KafkaUnknownReason, long>(),
            gaps ?? [],
            notes ?? [],
            refusals ?? [],
            new KafkaScanCursor([]),
            new DecodeCounters(),
            new DecodeCounters());

    [Fact]
    public void Every_kind_is_on_exactly_one_side_of_the_line()
    {
        KafkaCaveatKind[] all = [.. Enum.GetValues<KafkaCaveatKind>()];

        KafkaCaveatTone.Warning.Intersect(KafkaCaveatTone.Neutral).Should().BeEmpty("a kind is a warning or a note, never both");
        all.Except(KafkaCaveatTone.Warning).Except(KafkaCaveatTone.Neutral).Should().BeEmpty("a kind on neither side would be a sentence nobody placed");
        KafkaCaveatTone.Warning.Concat(KafkaCaveatTone.Neutral).Should().BeEquivalentTo(all);
    }

    [Fact]
    public void Every_kind_of_window_note_the_engine_has_is_placed()
    {
        Type[] engine = [.. typeof(WindowNote).GetNestedTypes().Where(static x => x.IsSealed && typeof(WindowNote).IsAssignableFrom(x))];

        engine.Should().NotBeEmpty();
        KafkaCaveatTone.WindowNoteTypes.Should().BeEquivalentTo(engine, "a window note the table does not name would throw when it is first shown");
    }

    [Theory]
    [InlineData(typeof(WindowNote.RetentionGap), true)]
    [InlineData(typeof(WindowNote.PartitionsPruned), true)]
    [InlineData(typeof(WindowNote.StoppedAtLso), true)]
    [InlineData(typeof(WindowNote.IncludesUncommitted), false)]
    [InlineData(typeof(WindowNote.CreateTimeMargin), false)]
    [InlineData(typeof(WindowNote.PartitionsFixed), false)]
    [InlineData(typeof(WindowNote.PartitionAddedToTail), true)]
    [InlineData(typeof(WindowNote.TailPositionPastEnd), true)]
    [InlineData(typeof(WindowNote.CompactedTopic), false)]
    [InlineData(typeof(WindowNote.TieredStorage), false)]
    [InlineData(typeof(WindowNote.ConfigNotReadable), false)]
    [InlineData(typeof(WindowNote.ApiUnsupported), false)]
    public void A_window_note_that_says_records_were_not_read_is_a_warning_and_a_general_note_is_not(Type note, bool warning)
    {
        KafkaCaveatTone.WindowNoteTypes.Should().Contain(note);

        WindowNote instance = note.Name switch
        {
            nameof(WindowNote.RetentionGap) => new WindowNote.RetentionGap("orders", 0, 10, null),
            nameof(WindowNote.PartitionsPruned) => new WindowNote.PartitionsPruned("orders", [1], "murmur2", 5),
            nameof(WindowNote.StoppedAtLso) => new WindowNote.StoppedAtLso("orders", 0, 5, 9),
            nameof(WindowNote.IncludesUncommitted) => new WindowNote.IncludesUncommitted(),
            nameof(WindowNote.CreateTimeMargin) => new WindowNote.CreateTimeMargin("orders", 0, TimeSpan.FromSeconds(30), 10),
            nameof(WindowNote.PartitionsFixed) => new WindowNote.PartitionsFixed(DateTimeOffset.UnixEpoch),
            nameof(WindowNote.PartitionAddedToTail) => new WindowNote.PartitionAddedToTail("orders", 3),
            nameof(WindowNote.TailPositionPastEnd) => new WindowNote.TailPositionPastEnd("orders", 3, 10),
            nameof(WindowNote.CompactedTopic) => new WindowNote.CompactedTopic("orders"),
            nameof(WindowNote.TieredStorage) => new WindowNote.TieredStorage("orders"),
            nameof(WindowNote.ConfigNotReadable) => new WindowNote.ConfigNotReadable("orders", new DataStudio.Kafka.Core.Wire.WireError.NotFound(DataStudio.Kafka.Core.Wire.KafkaResourceType.Topic, "orders")),
            nameof(WindowNote.ApiUnsupported) => new WindowNote.ApiUnsupported("ListOffsets"),
            _ => throw new InvalidOperationException(note.Name),
        };

        KafkaCaveatTone.IsWarning(KafkaCaveatTone.KindOf(instance)).Should().Be(warning);
        KafkaSearchText.CaveatsOf(Result(notes: [instance])).Warnings.Should().Be(warning ? 1 : 0);
    }

    [Fact]
    public void Records_read_past_the_windows_edges_a_group_refusal_and_the_general_notes_are_a_quiet_strip()
    {
        KafkaCaveatList list = KafkaSearchText.CaveatsOf(Result(
            outside: 3,
            groupRefusals: 1,
            notes: [new WindowNote.CompactedTopic("orders"), new WindowNote.IncludesUncommitted(), new WindowNote.PartitionsFixed(DateTimeOffset.UnixEpoch)]));

        list.Sentences.Should().HaveCount(5);
        list.Warnings.Should().Be(0);
        list.IsWarning.Should().BeFalse();
    }

    [Fact]
    public void A_partition_that_was_not_read_to_its_end_is_a_warning()
    {
        foreach (PartitionEndState state in new[] { PartitionEndState.NotAuthorized, PartitionEndState.OffsetGap, PartitionEndState.Stalled, PartitionEndState.NotReached, PartitionEndState.Unreadable })
        {
            KafkaSearchText.CaveatsOf(Result(state: state)).Warnings.Should().Be(1, state.ToString());
        }

        KafkaSearchText.CaveatsOf(Result(state: PartitionEndState.EndOfWindow)).Warnings.Should().Be(0);
    }

    [Fact]
    public void A_gap_a_topic_refusal_and_records_with_no_timestamp_are_warnings_wherever_they_stand()
    {
        KafkaCaveatList list = KafkaSearchText.CaveatsOf(Result(
            outside: 2,
            noTimestamp: 1,
            groupRefusals: 1,
            gaps: [new KafkaScanGap("orders", 0, 5, 8, 4)],
            refusals: [new KafkaTopicRefusal("secret", "Not allowed: secret.")],
            notes: [new WindowNote.CompactedTopic("orders")]));

        list.Sentences.Should().HaveCount(6);
        list.Warnings.Should().Be(3, "the gap, the refusal and the record with no timestamp; the notes and the edge records are not");
        list.IsWarning.Should().BeTrue();
    }

    [Fact]
    public void The_list_is_the_one_the_words_type_gave_before_in_the_same_order()
    {
        KafkaScanResult result = Result(outside: 2, noTimestamp: 1, gaps: [new KafkaScanGap("orders", 0, 5, 8, 4)], notes: [new WindowNote.CompactedTopic("orders")]);

        KafkaSearchText.Caveats(result).Should().Equal(KafkaSearchText.CaveatsOf(result).Sentences);
    }

    [Fact]
    public void A_sentence_said_twice_is_counted_once()
    {
        KafkaCaveatBuilder builder = new();
        builder.Add(KafkaCaveatKind.RetentionGap, "a");
        builder.Add(KafkaCaveatKind.RetentionGap, "a");
        builder.Add(KafkaCaveatKind.GeneralNote, "b");

        builder.Build().Sentences.Should().Equal("a", "b");
        builder.Build().Warnings.Should().Be(1);
    }

    [Fact]
    public void A_tails_no_timestamp_sentence_is_a_note_because_a_tail_judges_those_records_and_a_searchs_is_a_warning()
    {
        KafkaCaveatList tail = KafkaTailText.Compose([], [], 0, 0, new Dictionary<KafkaUnknownReason, long>(), 3, [], []);

        tail.Sentences.Should().Equal("3 records had no timestamp; a tail judges them all the same.");
        tail.Warnings.Should().Be(0, "nothing was left out");
        KafkaSearchText.CaveatsOf(Result(noTimestamp: 3)).Warnings.Should().Be(1, "a window could not judge them: they were left out");
        KafkaCaveatTone.IsWarning(KafkaCaveatKind.NoTimestamp).Should().BeTrue();
        KafkaCaveatTone.IsWarning(KafkaCaveatKind.NoTimestampJudged).Should().BeFalse();
    }

    [Fact]
    public void A_tail_that_skipped_offsets_or_reads_a_partition_from_its_end_keeps_the_warning_tone()
    {
        Dictionary<KafkaUnknownReason, long> none = [];

        KafkaTailText.Compose([], [], 1, 12, none, 0, [], []).Warnings.Should().Be(1, "jumping to now skips what was produced while paused");
        KafkaTailText.Compose([], [], 0, 0, none, 0, [KafkaCaveatTone.KindOf(new WindowNote.PartitionAddedToTail("orders", 3))], ["Partition 3 of orders was added after the tail started."]).Warnings.Should().Be(1);
        KafkaTailText.Compose([], [], 0, 0, none, 0, [KafkaCaveatTone.KindOf(new WindowNote.CompactedTopic("orders"))], ["Compacted."]).Warnings.Should().Be(0);
    }
}
