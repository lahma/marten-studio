namespace DataStudio.Kafka.Confluent;

/// <summary>
/// The Confluent driver's own words (D49): the sentences it says to a host at startup (its option and connection problems, its version refusals) and
/// the explanations the Settings page shows beside each setting the engine sets over the host's. A sentence is a constant, or a method that composes it from
/// values; nothing else in this assembly spells one, which <c>KafkaEngineWordsScanTests</c> holds. The sentences are pinned in <c>WordsTests_DataStudioKafkaConfluent</c>.
/// </summary>
internal static class KafkaConfluentText
{
    /// <summary>The startup problem of a group id prefix that is not a valid one.</summary>
    public const string GroupIdPrefixInvalid = "GroupIdPrefix must be at most 100 characters of letters, digits, '.', '_' and '-'.";

    /// <summary>Why the engine sets <c>allow.auto.create.topics</c>.</summary>
    public const string NoTopicCreation = "a metadata request must never create a topic";

    /// <summary>Why the engine sets <c>enable.auto.commit</c> and <c>enable.auto.offset.store</c>.</summary>
    public const string NothingCommitted = "nothing is committed or stored";

    /// <summary>Why the engine sets <c>group.id</c>.</summary>
    public const string GroupIdNeverSubscribed = "Confluent's consumer requires one; it is never subscribed and never committed";

    /// <summary>Why the engine sets <c>group.protocol</c>.</summary>
    public const string OneTestedPath = "one tested path";

    /// <summary>Why the engine sets <c>client.id</c>.</summary>
    public const string ClientIdTellsApart = "broker metrics and client-id quotas tell the studio apart";

    /// <summary>Why the engine sets <c>isolation.level</c>.</summary>
    public const string ExplicitNeverInherited = "explicit, never inherited";

    /// <summary>What the engine uses for <c>isolation.level</c>.</summary>
    public const string IsolationValue = "read_committed, or read_uncommitted when a scan includes uncommitted records";

    /// <summary>Why the engine sets <c>enable.partition.eof</c>.</summary>
    public const string PartitionRanOut = "the engine must know a partition ran out";

    /// <summary>Why the engine sets <c>auto.offset.reset</c>.</summary>
    public const string OffsetDeletedReported = "an offset deleted during a scan is reported, never skipped";

    /// <summary>Why the engine sets <c>statistics.interval.ms</c>.</summary>
    public const string NoStatistics = "no statistics";

    /// <summary>Why the engine sets <c>enable.metrics.push</c>.</summary>
    public const string NoMetricsPush = "the studio's clients never appear in the cluster's client metrics";

    /// <summary>Why the engine sets the three prefetch sizes.</summary>
    public const string PrefetchSize = "the clients' defaults prefetch 64 MiB per consumer";

    /// <summary>Why the engine sets <c>message.max.bytes</c>.</summary>
    public const string MessageMaxBytes = "librdkafka refuses a consumer whose fetch.max.bytes is below message.max.bytes";

    /// <summary>Why the engine sets a key no sentence above explains.</summary>
    public const string SetByTheEngine = "set by the engine for its own clients";

    /// <summary>Why the engine removes <c>group.instance.id</c>.</summary>
    public const string NoStaticMembership = "no static membership";

    /// <summary>Why the engine removes <c>debug</c>.</summary>
    public const string DebugContextsNotTheStudios = "the host's debug contexts are not the studio's";

    /// <summary>Why the engine removes <c>dotnet.consumer.consume.result.fields</c>.</summary>
    public const string EveryConsumeResultField = "every consume-result field is needed";

    /// <summary>Why the engine removes the interceptor settings.</summary>
    public const string InterceptorWouldProduce = "a host's interceptor would make the studio's clients produce to the host's monitoring topic";

    /// <summary>Why the engine removes the settings that are a second name for one it sets.</summary>
    public const string OneSettingTwoNames = "one setting under two names never reaches the client twice";

    /// <summary>What the Settings page shows for a key the engine's clients never use.</summary>
    public const string SettingRemoved = "removed: Data Studio's clients never use it";

    /// <summary>What the Settings page shows for a key nobody classified.</summary>
    public const string SettingWithheld = "value withheld: Data Studio does not know this setting";

    /// <summary>The startup problem of a cluster whose connection another driver made.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    public static string ConnectionForAnotherDriver(string label) =>
        label + ": the connection was made for another Kafka driver, and the Confluent driver cannot use it.";

    /// <summary>The startup problem of a cluster that authenticates with a mechanism only a builder callback completes (GSSAPI, OAuth bearer, AWS MSK IAM), which this driver cannot run.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    /// <param name="mechanism">The mechanism's name.</param>
    public static string MechanismInCallbacks(string label, string mechanism) =>
        $"{label}: it authenticates with {mechanism}, which only a builder callback completes, and the Confluent driver runs none, so it was not listed.";

    /// <summary>The refusal of a Confluent.Kafka of another major than the driver reads.</summary>
    /// <param name="confluent">The loaded Confluent.Kafka version.</param>
    /// <param name="ownVersion">The driver's own release version.</param>
    public static string ClientRefusal(Version confluent, string ownVersion)
    {
        ArgumentNullException.ThrowIfNull(confluent);

        return $"Data Studio {ownVersion} reads Kafka with Confluent.Kafka 2, and this application uses Confluent.Kafka " +
            $"{confluent.Major}.{confluent.Minor}.{Math.Max(confluent.Build, 0)}, a different client under the same package id. " +
            "Keep Confluent.Kafka 2 for this Data Studio.";
    }

    /// <summary>The refusal of an application deployed without the engine the driver needs.</summary>
    /// <param name="required">The version the driver needs.</param>
    /// <param name="engine">The engine's assembly name.</param>
    public static string EngineNotDeployed(string required, string engine) =>
        $"DataStudio.Kafka.Confluent {required} needs {engine} {required} exactly, and this application was deployed " +
        $"without {engine}. The packages are released together: pin {engine} to {required}, or remove its " +
        $"PackageVersion row and let DataStudio.Kafka.Confluent bring it.";

    /// <summary>The refusal of an application whose engine is another build than the driver's.</summary>
    /// <param name="shownRequired">The build the driver needs, as the message names it.</param>
    /// <param name="shownFound">The build found, as the message names it.</param>
    /// <param name="required">The release version a package reference must say.</param>
    /// <param name="engine">The engine's assembly name.</param>
    public static string EngineVersionMismatch(string shownRequired, string shownFound, string required, string engine) =>
        $"DataStudio.Kafka.Confluent {shownRequired} needs {engine} {shownRequired} exactly, and found {engine} " +
        $"{shownFound}. The packages are released together and must be upgraded together: a central PackageVersion or a " +
        $"PackageReference for {engine} must say {required}, or be removed and let DataStudio.Kafka.Confluent bring it.";
}
