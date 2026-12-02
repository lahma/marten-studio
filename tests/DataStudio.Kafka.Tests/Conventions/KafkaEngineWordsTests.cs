using DataStudio.Kafka.Core;
using DataStudio.Kafka.Core.Catalog;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Scanning;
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
                "# KafkaEngineText\n\n" + WordsSnapshot.OfStatic(typeof(KafkaEngineText), EngineObjects, RenderNote)
                + "\n# KafkaAccessText\n\n" + WordsSnapshot.OfStatic(typeof(KafkaAccessText), AccessObjects)
                + "\n# KafkaUnknownReasonText\n\n" + WordsSnapshot.OfStatic(typeof(KafkaUnknownReasonText)),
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
            WordsSnapshot.OfStatic(typeof(KafkaEngineText), EngineObjects, RenderNote),
            WordsSnapshot.OfStatic(typeof(KafkaAccessText), AccessObjects),
            WordsSnapshot.OfStatic(typeof(KafkaUnknownReasonText)),
            WordsSnapshot.OfStatic(typeof(KafkaConfluentText), ConfluentObjects),
            WordsSnapshot.OfStatic(typeof(KafkaDekafText), DekafObjects));

        System.Text.RegularExpressions.Regex.Matches(words, @"Marten Studio|Postgres Studio|KStudio").Select(static x => x.Value).Should().BeEmpty();
    }

    /// <summary>
    /// D39 for the words of the predicate errors: an error names a position and never repeats a literal. A member that takes what a visitor typed takes it as the grammar's own token, a field, a header
    /// name or a JSON path (<c>field</c>, <c>path</c>), and no member takes a parameter that could be the text of a literal: the names allowed are the ones below, and a new one is a decision.
    /// </summary>
    [Fact]
    public void No_predicate_error_takes_the_text_of_a_literal()
    {
        string[] allowed =
        [
            "length", "clauses", "count", "field", "expected", "after", "found", "token", "path", "problem", "operator", "reason", "rule", "format", "assumed", "cloudEvents", "rules", "kind", "position", "message",
        ];

        System.Reflection.MethodInfo[] members =
        [
            .. typeof(KafkaEngineText).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly)
                .Where(static x => x.Name.StartsWith("Predicate", StringComparison.Ordinal) || x.Name.StartsWith("JsonPath", StringComparison.Ordinal)),
        ];

        members.Length.Should().BeGreaterThan(20, "the predicate errors are many members of the words type");
        members.SelectMany(static x => x.GetParameters().Select(y => x.Name + "(" + y.Name + ")")).Where(x => !allowed.Contains(x[(x.IndexOf('(', StringComparison.Ordinal) + 1)..^1], StringComparer.Ordinal))
            .Should().BeEmpty("a words member of a predicate error takes no literal's text (D39)");
    }

    /// <summary>The note a source did not list, written as its three sentences: what, why, and what the page says.</summary>
    internal static string? RenderNote(object result) => result switch
    {
        KafkaSourceNote note => "What: " + note.What + "\nReason: " + note.Reason + "\nText: " + note.Text,
        KafkaRegistryNote note => "Source: " + note.Source + "\nWhat: " + note.What + "\nReason: " + note.Reason + "\nText: " + note.Text + "\nGeneric: " + note.Generic,
        _ => null,
    };

    /// <summary>The spent allowance a sentence names: one is enough, because <c>HourlyAllowance</c> is pinned on its own for no allowance known, the process's and a cluster's.</summary>
    private static object?[]? EngineObjects(Type type) => type switch
    {
        _ when type == typeof(KafkaSpentBudget) => [new KafkaSpentBudget(KafkaBudgetScope.Process, 2L * 1024 * 1024 * 1024)],

        // The topics of an index's audit suffix: one, two and three, which are three shapes of "alpha", "alpha and beta" and "alpha, beta and gamma".
        _ when type == typeof(string[]) => [new[] { "alpha" }, new[] { "alpha", "beta" }, new[] { "alpha", "beta", "gamma" }],
        _ => null,
    };

    /// <summary>Every ACL refusal: each operation on each resource type, so that every name <c>KafkaAccess</c> spells is in a sentence the baseline pins.</summary>
    private static IEnumerable<WireError.NotAuthorized> Refusals() =>
        from operation in Enum.GetValues<KafkaAclOperation>()
        from resource in Enum.GetValues<KafkaResourceType>()
        select new WireError.NotAuthorized(operation, resource, resource == KafkaResourceType.Cluster ? string.Empty : "orders.v1");

    /// <summary>What an engine error is made of: each kind of error, an ACL refusal of every operation on every resource type, and a deadline on a TLS cluster, which says a second sentence.</summary>
    private static object?[]? AccessObjects(Type type) => type switch
    {
        _ when type == typeof(WireError.NotAuthorized) => [.. Refusals()],
        _ when type == typeof(WireError) =>
        [
            .. Refusals(),
            new WireError.AuthenticationFailed("SaslAuthenticationFailed"),
            new WireError.Unsupported("ListOffsets"),
            .. Enum.GetValues<KafkaResourceType>().Select(static x => new WireError.NotFound(x, "orders.v1")),
            new WireError.OffsetOutOfRange(new WirePartition("orders.v1", 0), 12),
            new WireError.Unavailable("Local_Transport", Retriable: true),
            new WireError.Unavailable(KafkaAccessText.DeadlineTlsCode, Retriable: true),
            new WireError.Failed("Local_Fail", IsFatal: false),
        ],
        _ => null,
    };

    private static object?[]? ConfluentObjects(Type type) => type == typeof(Version) ? [new Version(3, 1, 0)] : null;

    private static object?[]? DekafObjects(Type type) => type switch
    {
        _ when type == typeof(Version) => [new Version(1, 31, 0), new Version(2, 0, 0)],
        _ when type == typeof(DataStudio.Kafka.Dekaf.Wire.DekafRefusalKind) => [.. Enum.GetValues<DataStudio.Kafka.Dekaf.Wire.DekafRefusalKind>().Cast<object>()],
        _ => null,
    };
}
