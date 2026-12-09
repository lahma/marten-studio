using System.Reflection;

using Dekaf;
using Dekaf.Admin;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>What the driver does about a field of one of Dekaf's builders that no option of the built client carries by the same name (D37).</summary>
internal enum DekafBuilderFieldClass
{
    /// <summary>Carried into the built client's options under another name: <see cref="DekafBuilderField.Detail" /> is the option, which the options' own tripwire classifies.</summary>
    Option,

    /// <summary>Set by an override the driver applies after the callback, so what the callback said is replaced: <see cref="DekafBuilderField.Detail" /> is the builder call.</summary>
    Overridden,

    /// <summary>Shown by a public view of the built client, which the check reads: <see cref="DekafBuilderField.Detail" /> is the view's member.</summary>
    Shown,

    /// <summary>It reaches the client by no route that reads, writes or costs anything of a scan: <see cref="DekafBuilderField.Detail" /> is the reason.</summary>
    Harmless,
}

/// <summary>One field of a Dekaf builder, classified.</summary>
/// <param name="Class">What the driver does about it.</param>
/// <param name="Detail">The option, the builder call, the view member or the reason, by the class.</param>
internal sealed record DekafBuilderField(DekafBuilderFieldClass Class, string Detail);

/// <summary>
/// The tripwire over the builders' own state (370-D2, review F2 of 370-D). <see cref="DekafCallbackClassificationTests" /> classifies every setting of the two options types, but a builder keeps state
/// that never goes through them (<c>MetadataOptions</c> of the admin client, a constructor argument, a list of subscriptions), and since Dekaf 1.31.0 the driver builds both clients through the builders
/// and carries whatever a callback left in them into the client, where the old path rebuilt the client from options and reset that state by construction. So every instance field of
/// <c>AdminClientBuilder</c> and of <c>ConsumerBuilder&lt;string, byte[]&gt;</c> must be one of: the backing field of an option already classified (a field <c>_fooBar</c> of the option <c>FooBar</c>), named in the
/// table below with the option it feeds, the override that replaces it, the view that shows it, or the reason it is harmless. A field of a later Dekaf in none of them fails here, in CI at the floor and, through
/// <c>--dekaf-version latest</c>, at the latest tested Dekaf, until someone has read what it does. The builders are read by reflection in test code only.
/// </summary>
public class DekafBuilderFieldClassificationTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static Dictionary<string, DekafBuilderField> Table(params (string Name, DekafBuilderFieldClass Class, string Detail)[] rows) =>
        rows.ToDictionary(static x => x.Name, static x => new DekafBuilderField(x.Class, x.Detail), StringComparer.Ordinal);

    private const string ConnectionOnlyBySetter = "set only by an internal constructor of Dekaf's own KafkaClient, which a callback cannot call";

    /// <summary><c>ConsumerBuilder&lt;TKey, TValue&gt;</c>'s fields that are not the backing field of an option of the same name, at Dekaf 1.31.0; a field a later Dekaf added is in <see cref="ConsumerFieldsSince133" />.</summary>
    internal static readonly IReadOnlyDictionary<string, DekafBuilderField> ConsumerFields = Table(
        ("_clientInfrastructure", DekafBuilderFieldClass.Harmless, ConnectionOnlyBySetter),
        ("_oauthConfig", DekafBuilderFieldClass.Option, "OAuthBearerConfig"),
        ("_oauthTokenProvider", DekafBuilderFieldClass.Option, "OAuthBearerTokenProvider"),
        ("_keyDeserializer", DekafBuilderFieldClass.Harmless, "the scan reads raw batches and never deserializes"),
        ("_valueDeserializer", DekafBuilderFieldClass.Harmless, "the scan reads raw batches and never deserializes"),
        ("_asyncKeyDeserializer", DekafBuilderFieldClass.Harmless, "the scan reads raw batches and never deserializes"),
        ("_asyncValueDeserializer", DekafBuilderFieldClass.Harmless, "the scan reads raw batches and never deserializes"),
        ("_cacheStringValues", DekafBuilderFieldClass.Harmless, "a cache of deserialized strings, and nothing is deserialized"),
        ("_maxCachedStringValueBytes", DekafBuilderFieldClass.Harmless, "a cache of deserialized strings, and nothing is deserialized"),
        ("_maxCachedStringValueEntries", DekafBuilderFieldClass.Harmless, "a cache of deserialized strings, and nothing is deserialized"),
        ("_loggerFactory", DekafBuilderFieldClass.Overridden, "WithLoggerFactory"),
        ("_topicsToSubscribe", DekafBuilderFieldClass.Shown, "IKafkaConsumer.Subscription"),
        ("_topicPatternToSubscribe", DekafBuilderFieldClass.Shown, "IKafkaConsumer.SubscriptionPattern"),
        ("_metadataMaxAge", DekafBuilderFieldClass.Overridden, "WithMetadataMaxAge"),
        ("_reconnectBackoffConfigured", DekafBuilderFieldClass.Option, "IsReconnectBackoffMsConfigured"),
        ("_reconnectBackoffMaxConfigured", DekafBuilderFieldClass.Option, "IsReconnectBackoffMaxMsConfigured"),
        ("_usesHighThroughputAdaptiveDefaults", DekafBuilderFieldClass.Overridden, "WithAdaptiveFetchSizing"));

    /// <summary>
    /// <c>ConsumerBuilder&lt;TKey, TValue&gt;</c>'s fields that Dekaf 1.33.0 added (absent at the 1.31.0 floor, so <see cref="A_name_in_a_table_is_a_field_dekaf_still_has_and_names_something_that_exists" /> does not ask for them):
    /// <c>_queuedMinMessagesFromConfluent</c>, set to true only by <c>WithConfluentQueuedMinMessages</c>, which is internal (Dekaf's own Confluent binding) and so cannot be called by a callback, and read once, by <c>Build</c>,
    /// to log that a Confluent <c>QueuedMinMessages</c> has no effect.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, DekafBuilderField> ConsumerFieldsSince133 = Table(
        ("_queuedMinMessagesFromConfluent", DekafBuilderFieldClass.Harmless, "set only by Dekaf's internal Confluent binding (WithConfluentQueuedMinMessages), which a callback cannot call, and read only by Build to log a warning"));

    /// <summary>Every field of <c>ConsumerBuilder</c> that is classified in a table, at any Dekaf the suites run on.</summary>
    internal static IReadOnlyDictionary<string, DekafBuilderField> ConsumerFieldsAll { get; } =
        ConsumerFields.Concat(ConsumerFieldsSince133).ToDictionary(static x => x.Key, static x => x.Value, StringComparer.Ordinal);

    /// <summary><c>AdminClientBuilder</c>'s fields that are not the backing field of an option of the same name, at Dekaf 1.31.0.</summary>
    internal static readonly IReadOnlyDictionary<string, DekafBuilderField> AdminFields = Table(
        ("_clientInfrastructure", DekafBuilderFieldClass.Harmless, ConnectionOnlyBySetter),
        ("_oauthConfig", DekafBuilderFieldClass.Option, "OAuthBearerConfig"),
        ("_oauthTokenProvider", DekafBuilderFieldClass.Option, "OAuthBearerTokenProvider"),
        ("_loggerFactory", DekafBuilderFieldClass.Overridden, "WithLoggerFactory"),
        ("_metadataMaxAge", DekafBuilderFieldClass.Overridden, "WithMetadataMaxAge"),
        ("_allowAutoTopicCreation", DekafBuilderFieldClass.Overridden, "WithAllowAutoTopicCreation"),
        ("_reconnectBackoffConfigured", DekafBuilderFieldClass.Option, "IsReconnectBackoffMsConfigured"),
        ("_reconnectBackoffMaxConfigured", DekafBuilderFieldClass.Option, "IsReconnectBackoffMaxMsConfigured"));

    private static string[] FieldNames(Type builder) =>
        [.. builder.GetFields(Fields).Select(static x => x.Name).Order(StringComparer.Ordinal)];

    /// <summary>The option a field is the backing field of by its name (<c>_fooBar</c> to <c>FooBar</c>), or <see langword="null" /> when no option has that name.</summary>
    private static string? OptionOf(string field, IEnumerable<string> options)
    {
        if (field.Length < 2 || field[0] != '_')
        {
            return null;
        }

        string candidate = char.ToUpperInvariant(field[1]) + field[2..];
        return options.Contains(candidate, StringComparer.Ordinal) ? candidate : null;
    }

    private static string[] Unclassified(Type builder, IReadOnlyDictionary<string, DekafBuilderField> table, IEnumerable<string> options) =>
        [.. FieldNames(builder).Where(x => !table.ContainsKey(x) && OptionOf(x, options) is null)];

    private static IEnumerable<string> ConsumerOptionNames => DekafCallbackClassificationTests.ConsumerAllClasses.Keys.Concat(DekafCallbackClassificationTests.ConsumerInternalAllClasses.Keys);

    private static IEnumerable<string> AdminOptionNames => DekafCallbackClassificationTests.AdminAllClasses.Keys.Concat(DekafCallbackClassificationTests.AdminInternalClasses.Keys);

    [Fact]
    public void Every_field_of_the_consumer_builder_is_an_option_already_classified_or_named_here()
    {
        string[] unclassified = Unclassified(typeof(ConsumerBuilder<string, byte[]>), ConsumerFieldsAll, ConsumerOptionNames);

        unclassified.Should().BeEmpty(
            "a field of ConsumerBuilder that is the backing field of no classified option and is not in ConsumerFields is state a callback can set that nobody has judged, and the built consumer carries it: read what it does, "
            + "then name it in ConsumerFields as the option it feeds, the override that replaces it, the view that shows it, or the reason it is harmless. Unclassified: " + string.Join(", ", unclassified));
    }

    [Fact]
    public void Every_field_of_the_admin_client_builder_is_an_option_already_classified_or_named_here()
    {
        string[] unclassified = Unclassified(typeof(AdminClientBuilder), AdminFields, AdminOptionNames);

        unclassified.Should().BeEmpty(
            "a field of AdminClientBuilder that is the backing field of no classified option and is not in AdminFields is state a callback can set that nobody has judged, and the built admin client carries it (its "
            + "MetadataOptions and constructor arguments are outside AdminClientOptions): read what it does, then name it in AdminFields. Unclassified: " + string.Join(", ", unclassified));
    }

    [Fact]
    public void A_name_in_a_table_is_a_field_dekaf_still_has_and_names_something_that_exists()
    {
        // The other direction: a field Dekaf removed or renamed is taken off the list, so the table does not keep a name that no longer guards anything.
        ConsumerFields.Keys.Except(FieldNames(typeof(ConsumerBuilder<string, byte[]>)), StringComparer.Ordinal).Should().BeEmpty();
        AdminFields.Keys.Except(FieldNames(typeof(AdminClientBuilder)), StringComparer.Ordinal).Should().BeEmpty();

        // An entry that points at an option points at one the options' own tripwire classifies, so the chain from field to class has no gap.
        ConsumerFields.Values.Where(static x => x.Class == DekafBuilderFieldClass.Option).Select(static x => x.Detail).Except(ConsumerOptionNames, StringComparer.Ordinal).Should().BeEmpty();
        AdminFields.Values.Where(static x => x.Class == DekafBuilderFieldClass.Option).Select(static x => x.Detail).Except(AdminOptionNames, StringComparer.Ordinal).Should().BeEmpty();
    }

    [Fact]
    public void A_field_the_table_names_is_not_also_matched_by_name_so_that_each_field_has_one_answer()
    {
        // A field in the table is judged there; one that is also an option's backing field by name would be judged twice, and an edit of one would not move the other.
        ConsumerFields.Keys.Where(x => OptionOf(x, ConsumerOptionNames) is not null).Should().BeEmpty();
        AdminFields.Keys.Where(x => OptionOf(x, AdminOptionNames) is not null).Should().BeEmpty();
    }

    [Fact]
    public void The_fields_of_each_builder_are_read_at_all_so_that_an_empty_list_cannot_pass()
    {
        // Anti-vacuity: the reflection finds the fields the tables and the driver's overrides speak of.
        FieldNames(typeof(ConsumerBuilder<string, byte[]>)).Should().Contain(["_bootstrapServers", "_groupId", "_metadataMaxAge", "_topicsToSubscribe"]);
        FieldNames(typeof(AdminClientBuilder)).Should().Contain(["_bootstrapServers", "_allowAutoTopicCreation", "_metadataMaxAge", "_proxy"]);

        // And the rule can fail: a made-up field is unclassified.
        Unclassified(typeof(FakeBuilder), new Dictionary<string, DekafBuilderField>(), ["KnownOption"]).Should().Equal("_surprise");
    }

    private sealed class FakeBuilder
    {
#pragma warning disable CS0169, CS0649, IDE0051, IDE0044
        private int _knownOption;
        private int _surprise;
#pragma warning restore CS0169, CS0649, IDE0051, IDE0044
    }
}
