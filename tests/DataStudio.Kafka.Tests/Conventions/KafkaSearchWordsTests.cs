using DataStudio.Kafka.Services;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// Every sentence <c>KafkaSearchText</c> holds, in a baseline of its own beside the Kafka module's (D49): the search page's stop sentences, its window line, the scope's
/// summary and the words of a partition's end, so that a change of wording is read as a diff. A method that takes an object (a scan's result, a time zone) is listed by its signature at the end:
/// its sentences are walked by <c>KafkaSearchTextTests</c>, for every stop reason.
/// </summary>
public class KafkaSearchWordsTests
{
    [Fact]
    public Task The_search_pages_words_are_pinned() =>
        Verify(WordsSnapshot.OfStatic(typeof(KafkaSearchText), render: Render), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioKafkaSearch");

    /// <summary>A switch is written as the word it is.</summary>
    private static string? Render(object result) => result is bool flag ? (flag ? "true" : "false") : null;
}
