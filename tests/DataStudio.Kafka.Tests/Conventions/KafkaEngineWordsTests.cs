using DataStudio.Kafka.Core;
using DataStudio.Kafka.Core.Catalog;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Confluent;
using DataStudio.Kafka.Dekaf;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// D49 for the Kafka engine and its two drivers: every host-facing sentence each assembly holds, in a baseline of its own, so that a change of wording is read as a
/// diff. The module's words are pinned beside them in <see cref="WordsTests" />, and the adapter's in the adapter's own suite, which this one must not reference
/// (hard rule 16). <see cref="KafkaEngineWordsScanTests" /> keeps a new sentence out of anywhere else.
/// </summary>
public class KafkaEngineWordsTests
{
    [Fact]
    public Task The_Kafka_engines_words_are_pinned() =>
        Verify(
                "# KafkaEngineText\n\n" + WordsSnapshot.OfStatic(typeof(KafkaEngineText), objects: null, RenderNote)
                + "\n# KafkaAccessText\n\n" + WordsSnapshot.OfStatic(typeof(KafkaAccessText), AccessObjects),
                extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioKafkaCore");

    [Fact]
    public Task The_Confluent_drivers_words_are_pinned() =>
        Verify(WordsSnapshot.OfStatic(typeof(KafkaConfluentText), ConfluentObjects), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioKafkaConfluent");

    [Fact]
    public Task The_Dekaf_drivers_words_are_pinned() =>
        Verify(WordsSnapshot.OfStatic(typeof(KafkaDekafText), DekafObjects), extension: "txt")
            .UseDirectory("../Verify")
            .UseFileName("WordsTests_DataStudioKafkaDekaf");

    [Fact]
    public void No_sentence_of_the_engines_or_the_drivers_words_says_a_removed_product_name()
    {
        string words = string.Concat(
            WordsSnapshot.OfStatic(typeof(KafkaEngineText), objects: null, RenderNote),
            WordsSnapshot.OfStatic(typeof(KafkaAccessText), AccessObjects),
            WordsSnapshot.OfStatic(typeof(KafkaConfluentText), ConfluentObjects),
            WordsSnapshot.OfStatic(typeof(KafkaDekafText), DekafObjects));

        System.Text.RegularExpressions.Regex.Matches(words, @"Marten Studio|Postgres Studio|KStudio").Select(static x => x.Value).Should().BeEmpty();
    }

    /// <summary>The note a source did not list, written as its three sentences: what, why, and what the page says.</summary>
    internal static string? RenderNote(object result) => result switch
    {
        KafkaSourceNote note => "What: " + note.What + "\nReason: " + note.Reason + "\nText: " + note.Text,
        KafkaRegistryNote note => "Source: " + note.Source + "\nWhat: " + note.What + "\nReason: " + note.Reason + "\nText: " + note.Text + "\nGeneric: " + note.Generic,
        _ => null,
    };

    /// <summary>What an engine error is made of: each kind of error, and a deadline on a TLS cluster, which says a second sentence.</summary>
    private static object?[]? AccessObjects(Type type) => type switch
    {
        _ when type == typeof(WireError.NotAuthorized) =>
        [
            new WireError.NotAuthorized(KafkaAclOperation.Read, KafkaResourceType.Topic, "orders.v1"),
            new WireError.NotAuthorized(KafkaAclOperation.Describe, KafkaResourceType.Cluster, string.Empty),
        ],
        _ when type == typeof(WireError) =>
        [
            new WireError.NotAuthorized(KafkaAclOperation.DescribeConfigs, KafkaResourceType.Topic, "orders.v1"),
            new WireError.NotAuthorized(KafkaAclOperation.Describe, KafkaResourceType.Group, "billing"),
            new WireError.NotAuthorized(KafkaAclOperation.Describe, KafkaResourceType.Cluster, string.Empty),
            new WireError.AuthenticationFailed("SaslAuthenticationFailed"),
            new WireError.Unsupported("ListOffsets"),
            new WireError.NotFound(KafkaResourceType.Topic, "orders.v1"),
            new WireError.OffsetOutOfRange(new WirePartition("orders.v1", 0), 12),
            new WireError.Unavailable("Local_Transport", Retriable: true),
            new WireError.Unavailable(KafkaAccessText.DeadlineTlsCode, Retriable: true),
            new WireError.Failed("Local_Fail", IsFatal: false),
        ],
        _ => null,
    };

    private static object?[]? ConfluentObjects(Type type) => type == typeof(Version) ? [new Version(3, 1, 0)] : null;

    private static object?[]? DekafObjects(Type type) => type == typeof(Version) ? [new Version(1, 30, 0), new Version(2, 0, 0)] : null;
}
