using System.Globalization;

namespace DataStudio.Kafka.Core;

internal static partial class KafkaEngineText
{
    /// <summary>The note of a correlation field that a redaction rule keeps out of the search (a value of it is never searched, or only by <c>=</c> and <c>in</c>).</summary>
    /// <param name="grammar">The field, as a search writes it.</param>
    public static string CorrelationRedactedNotSearched(string grammar) => "`" + grammar + "` is redacted on this topic and is not searched.";

    /// <summary>The note of a correlation field on a header of the deny-list.</summary>
    /// <param name="grammar">The field, as a search writes it.</param>
    public static string CorrelationNeverSearched(string grammar) => "`" + grammar + "` is never searched.";

    /// <summary>The note of a correlation field that reads the payload, for a visitor who may not.</summary>
    /// <param name="grammar">The field, as a search writes it.</param>
    public static string CorrelationNeedsReadPayloads(string grammar) => "`" + grammar + "` needs `ReadPayloads`.";

    /// <summary>The note of values a topic's key format cannot hold.</summary>
    /// <param name="grammar">The field, as a search writes it.</param>
    /// <param name="count">How many values.</param>
    public static string CorrelationValuesNotHeld(string grammar, int count) => string.Create(
        CultureInfo.InvariantCulture,
        $"{grammar}: {count} {(count == 1 ? "value cannot" : "values cannot")} be held in this topic's key format and {(count == 1 ? "was" : "were")} not searched.");

    /// <summary>The note of a kind of field the search would be too long for.</summary>
    /// <param name="kind">The kind.</param>
    public static string CorrelationKindNotSearched(string kind) => "`" + kind + "` was not searched on this topic: the search would be too long.";

    /// <summary>The note of values of one kind the anchor held more of than the engine searches.</summary>
    /// <param name="count">How many values were left out.</param>
    /// <param name="kind">The kind.</param>
    public static string CorrelationKindValuesNotUsed(int count, string kind) => string.Create(
        CultureInfo.InvariantCulture,
        $"{count} more `{kind}` {(count == 1 ? "value was" : "values were")} not used.");

    /// <summary>The note of values the anchor held more of than the engine searches, over every kind.</summary>
    /// <param name="count">How many values were left out.</param>
    public static string CorrelationValuesNotUsed(int count) => string.Create(
        CultureInfo.InvariantCulture,
        $"{count} more {(count == 1 ? "value was" : "values were")} not used.");
}
