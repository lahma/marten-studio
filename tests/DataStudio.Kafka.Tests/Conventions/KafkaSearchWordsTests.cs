using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Index;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Windows;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Services;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// Every sentence <c>KafkaSearchText</c> holds, in a baseline of its own beside the Kafka module's (D49): the search page's stop sentences for every stop reason, the
/// caveats of a result that has each kind, the scope's summary and the words of a partition's end, so that a change of wording is read as a diff. A method that takes a
/// scan's result is written here for each sample result, under the sample's name, and is listed by its signature at the end with the two that take a time zone.
/// </summary>
public class KafkaSearchWordsTests
{
    [Fact]
    public Task The_search_pages_words_are_pinned() =>
        Verify(WordsSnapshot.OfStatic(typeof(KafkaSearchText), render: Render) + ResultSentences() + MissingTopicNotes() + ScopeSummaries(), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioKafkaSearch");

    /// <summary>A switch is written as the word it is.</summary>
    private static string? Render(object result) => result is bool flag ? (flag ? "true" : "false") : null;

    private static KafkaIndexNarrowing Narrowed() =>
        KafkaIndexNarrowing.Narrowed([new KafkaIndexRange("orders", 1, 12, 15, 0, 20), new KafkaIndexRange("orders", 0, 4, 6, 0, 20)], 2, 0, 40);

    private static KafkaScanResult Result(KafkaScanStopReason reason, long matches = 7, KafkaIndexNarrowing? index = null) =>
        new(
            Guid.Empty,
            reason,
            TimeSpan.FromSeconds(3),
            [new KafkaPartitionResult("orders", 0, 0, 10, 10, PartitionEndState.EndOfWindow, 10, 100, matches, 0, 0)],
            1_234,
            5_000_000,
            matches,
            0,
            0,
            0,
            0,
            new Dictionary<KafkaUnknownReason, long>(),
            [],
            [],
            [],
            new KafkaScanCursor([]),
            new DecodeCounters(),
            new DecodeCounters())
        {
            Index = index,
        };

    /// <summary>A scan's result for each stop reason, a clean and a narrowed completion with and without a match, and one with every kind of caveat, each under the name the baseline gives it.</summary>
    private static IEnumerable<(string Name, KafkaScanResult Result)> Results()
    {
        foreach (KafkaScanStopReason reason in Enum.GetValues<KafkaScanStopReason>())
        {
            yield return (reason.ToString(), Result(reason));
        }

        yield return ("Completed, no match", Result(KafkaScanStopReason.Completed, matches: 0));
        yield return ("Completed, narrowed", Result(KafkaScanStopReason.Completed, matches: 7, index: Narrowed()));
        yield return ("Completed, narrowed, no match", Result(KafkaScanStopReason.Completed, matches: 0, index: Narrowed()));

        // Every kind of caveat at once, so that the order of the list and each sentence are pinned.
        yield return ("Completed, every kind of caveat", Result(KafkaScanStopReason.Completed, matches: 0) with
        {
            Partitions =
            [
                new KafkaPartitionResult("orders", 0, 0, 10, 4, PartitionEndState.NotReached, 4, 40, 0, 0, 0),
                new KafkaPartitionResult("orders", 1, 0, 10, 10, PartitionEndState.NotAuthorized, 0, 0, 0, 0, 0),
                new KafkaPartitionResult("orders", 2, 0, 10, 6, PartitionEndState.Stalled, 6, 60, 0, 0, 0),
                new KafkaPartitionResult("orders", 3, 0, 10, 10, PartitionEndState.OffsetGap, 8, 80, 0, 0, 0),
                new KafkaPartitionResult("orders", 4, 0, 10, 5, PartitionEndState.Unreadable, 5, 50, 0, 0, 0),
            ],
            Notes = [new WindowNote.CompactedTopic("orders"), new WindowNote.IncludesUncommitted()],
            Gaps = [new KafkaScanGap("orders", 3, 2, 4, 2)],
            TopicRefusals = [new KafkaTopicRefusal("secret", "Not allowed: secret.")],
            UndecidableByReason = new Dictionary<KafkaUnknownReason, long> { [KafkaUnknownReason.KeyNotText] = 5 },
            OutsideWindow = 3,
            NoTimestamp = 2,
            GroupRefusals = 1,
            Index = Narrowed(),
        });
    }

    /// <summary>What the methods that take a scan's result say of each sample result: the stop sentence, what it says of the counts, and the caveats in their order.</summary>
    private static string ResultSentences()
    {
        KafkaScanLimits limits = new();
        System.Text.StringBuilder text = new();

        foreach ((string name, KafkaScanResult result) in Results())
        {
            text.Append("\n[Stop(" + name + ")]\n" + KafkaSearchText.Stop(result, limits) + "\n");
        }

        foreach ((string name, KafkaScanResult result) in Results())
        {
            text.Append("\n[StopSays(" + name + ")]\n" + KafkaSearchText.StopSays(result) + "\n");
        }

        foreach ((string name, KafkaScanResult result) in Results())
        {
            IReadOnlyList<string> caveats = KafkaSearchText.Caveats(result);
            text.Append("\n[Caveats(" + name + ")]\n" + (caveats.Count == 0 ? "(none)" : string.Join("\n", caveats.Select(static x => "- " + x))) + "\n");
        }

        return text.ToString();
    }

    /// <summary>Which window notes only repeat that a topic does not exist, and so are left out where the page draws a line for each missing topic.</summary>
    private static string MissingTopicNotes() =>
        "\n[IsMissingTopicNote(a configuration that could not be read: not found)]\n"
        + (KafkaSearchText.IsMissingTopicNote(new WindowNote.ConfigNotReadable("orders", new WireError.NotFound(KafkaResourceType.Topic, "orders"))) ? "true" : "false") + "\n"
        + "\n[IsMissingTopicNote(a compacted topic)]\n"
        + (KafkaSearchText.IsMissingTopicNote(new WindowNote.CompactedTopic("orders")) ? "true" : "false") + "\n";

    /// <summary>The scope's summary for one, three, four and five topics, in the order they were chosen: the list a method cannot be sampled with, said as the page says it.</summary>
    private static string ScopeSummaries()
    {
        string[][] scopes =
        [
            ["orders"],
            ["shipping", "payments", "orders"],
            ["shipping", "payments", "orders", "billing"],
            ["shipping", "payments", "orders", "billing", "audit"],
        ];

        return string.Concat(scopes.Select(static topics =>
            "\n[ScopeSummary([" + string.Join(", ", topics.Select(static x => "\"" + x + "\"")) + "], \"<window>\", false, false)]\n"
            + KafkaSearchText.ScopeSummary(topics, "<window>", false, false) + "\n"));
    }
}
