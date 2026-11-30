using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Internal;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Wolverine.Tests.Conventions;

/// <summary>
/// D49 for the Wolverine adapter: every host-facing sentence it holds, in a baseline of its own, so that a change of wording is read as a diff. It is here and not
/// beside the engine's and the drivers' because <c>DataStudio.Kafka.Tests</c> must not reference the adapter (hard rule 16). <c>KafkaEngineWordsScanTests</c> in that suite
/// keeps a new sentence out of anywhere else in the adapter's source.
/// </summary>
public class KafkaWolverineWordsTests
{
    [Fact]
    public Task The_Wolverine_adapters_words_are_pinned() =>
        Verify(WordsSnapshot.OfStatic(typeof(KafkaWolverineText), objects: null, RenderNote), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioKafkaWolverine");

    [Fact]
    public void No_sentence_of_the_Wolverine_adapters_words_says_a_removed_product_name()
    {
        string words = WordsSnapshot.OfStatic(typeof(KafkaWolverineText), objects: null, RenderNote);

        System.Text.RegularExpressions.Regex.Matches(words, @"Marten Studio|Postgres Studio|KStudio").Select(static x => x.Value).Should().BeEmpty();
    }

    /// <summary>The note a source did not list, written as its three sentences: what, why, and what the page says.</summary>
    private static string? RenderNote(object result) =>
        result is KafkaSourceNote note ? "What: " + note.What + "\nReason: " + note.Reason + "\nText: " + note.Text : null;
}
