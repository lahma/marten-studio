using System.Globalization;

namespace DataStudio.Kafka.Dekaf;

/// <summary>
/// The Dekaf driver's own words (D49): the sentences it says to a host at startup (its connection problems, its version refusals) and the explanations the
/// Settings page shows beside each setting the engine sets in Dekaf's terms. A sentence is a constant, or a method that composes it from values; nothing else in
/// this assembly spells one, which <c>KafkaEngineWordsScanTests</c> holds. The sentences are pinned in <c>WordsTests_DataStudioKafkaDekaf</c>.
/// </summary>
internal static class KafkaDekafText
{
    /// <summary>Why the engine sets <c>allow.auto.create.topics</c>.</summary>
    public const string NoTopicCreation = "a metadata request must never create a topic";

    /// <summary>Why the scan consumers have no group id.</summary>
    public const string NoGroup = "the scan consumers join no group, so nothing is committed or stored and no group coordinator is asked";

    /// <summary>Why the engine sets <c>auto.offset.reset</c>.</summary>
    public const string OffsetDeletedReported = "an offset deleted during a scan is reported, never skipped";

    /// <summary>Why the engine sets <c>client.id</c>.</summary>
    public const string ClientIdTellsApart = "broker metrics and client-id quotas tell the studio apart";

    /// <summary>What the engine uses for <c>isolation.level</c>.</summary>
    public const string IsolationValue = "read_committed, or read_uncommitted when a scan includes uncommitted records";

    /// <summary>Why the engine sets <c>isolation.level</c>.</summary>
    public const string ExplicitNeverInherited = "explicit, never inherited";

    /// <summary>Why the engine sets <c>partition.eof</c>.</summary>
    public const string PartitionRanOut = "the engine must know a partition ran out";

    /// <summary>Why the engine sets the three prefetch sizes.</summary>
    public const string PrefetchSize = "the clients' defaults prefetch 143 MiB per consumer";

    /// <summary>Why the engine sets <c>default.api.timeout</c>.</summary>
    public const string ConnectionNeverOpens = "a connection that never opens would otherwise wait 60 s";

    /// <summary>Why the engine sets <c>connections.max.idle.ms</c>.</summary>
    public const string IdleClosedFirst = "an idle connection is closed here before the four minutes some managed services cut it at";

    /// <summary>Why the engine sets the reconnect backoffs.</summary>
    public const string ComesBackPatiently = "a client whose broker is away comes back patiently, never waiting past a call's deadline";

    /// <summary>What a cluster's scan consumer is called in a sentence about its builder callback.</summary>
    public const string ConsumerClient = "consumer";

    /// <summary>What a cluster's admin client is called in a sentence about its builder callback.</summary>
    public const string AdminClient = "admin client";

    /// <summary>The Settings page's value of a cluster that has no builder callback.</summary>
    public const string NoCallback = "none";

    /// <summary>The Settings page's value of a side that has a builder callback.</summary>
    public const string CallbackSet = "set (what it does is never shown)";

    /// <summary>The Settings page's value of a cluster whose builder callback the driver runs.</summary>
    public const string CallbackRunsChecked = "a builder callback, run first and checked";

    /// <summary>The Settings page's value of a side whose builder callback is the authentication given to <c>AddCluster</c>.</summary>
    public const string AuthenticationSet = "the authentication given to AddCluster (what it holds is never shown)";

    /// <summary>The Settings page's value of a cluster whose authentication was given to <c>AddCluster</c> and is applied by the driver.</summary>
    public const string AuthenticationRunsChecked = "the authentication given to AddCluster, applied first and checked";

    /// <summary>Why the engine pins five of the scan consumer's tuning settings (prefetch depth, connections per broker, fetch buffer memory, CRC checks and the queued minimum).</summary>
    public const string DefaultsPinned = "Dekaf's defaults, set last so that a builder callback cannot raise what a scan holds in memory or turn its prefetch off";

    /// <summary>Why a cluster's builder callback runs on the studio's clients and its interceptors and handlers do not.</summary>
    public const string HostCodeNeverRuns = "a cluster's builder callback runs first and the studio's settings last, behind a read-only check; no interceptor or handler of the host's runs";

    /// <summary>Why the engine sets <c>max.decompressed.batch.bytes</c> and what it does about a batch over it (100 MiB is <c>DekafConsumerSettings.MaxDecompressedBatchBytes</c>, which a test holds equal).</summary>
    public const string BatchTooLarge = "a record batch that decompresses to more than 100 MiB is more than the driver reads: the driver stops reading that partition, which the scan reports as could not be read; the batch is neither read nor skipped";

    /// <summary>Why the engine sets <c>enable.metrics.push</c>.</summary>
    public const string NoMetricsPush = "the studio's clients never appear in the cluster's client metrics (KIP-714 client telemetry is off in every client, admin and scan)";

    /// <summary>The startup problem of a cluster whose connection another driver made.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    public static string ConnectionForAnotherDriver(string label) =>
        label + ": the connection was made for another Kafka driver, and the Dekaf driver cannot use it.";

    /// <summary>
    /// The startup problem of a cluster whose builder callback was refused: what the callback did, in kinds only. It never names a value or an exception's message, because a message can hold a secret.
    /// </summary>
    /// <param name="label">The cluster as a message labels it.</param>
    /// <param name="client">The client the callback is for: <c>consumer</c> or <c>admin client</c>.</param>
    /// <param name="kind">What was refused.</param>
    /// <param name="detail">The exception's type name, for the two kinds that carry one.</param>
    /// <param name="dekafVersion">The loaded Dekaf's version: the operator's clue when the built client cannot be seen.</param>
    public static string CallbackRefused(string label, string client, Wire.DekafRefusalKind kind, string? detail, string dekafVersion) => kind switch
    {
        Wire.DekafRefusalKind.Threw => $"{label}: a builder callback of its {client} threw ({detail}), so it was not listed.",
        Wire.DekafRefusalKind.BuildRefused => $"{label}: Dekaf refused the options a builder callback of its {client} built ({detail}), so it was not listed.",
        Wire.DekafRefusalKind.Unreadable =>
            $"{label}: this Dekaf ({dekafVersion}) does not show Data Studio what a builder callback of its {client} built, so it could not be checked and it was not listed.",
        Wire.DekafRefusalKind.WrongType => $"{label}: a builder callback of its {client} is not one of the builders the Dekaf driver runs, so it was not listed.",
        _ => $"{label}: a builder callback of its {client} {Does(kind)}, which Data Studio's read-only clients never carry, so it was not listed.",
    };

    private static string Does(Wire.DekafRefusalKind kind) => kind switch
    {
        Wire.DekafRefusalKind.Group => "sets a consumer group id",
        Wire.DekafRefusalKind.Interceptor => "registers an interceptor",
        Wire.DekafRefusalKind.RecordFilter => "sets a record filter",
        Wire.DekafRefusalKind.OtherServers => "connects to other servers than the cluster's options name",
        Wire.DekafRefusalKind.Subscription => "subscribes to topics",
        Wire.DekafRefusalKind.AutoCreation => "left topic auto-creation on",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>The startup problem of a cluster that authenticates with a mechanism only a builder callback completes (GSSAPI, OAuth bearer, AWS MSK IAM), when no callback was carried for the Dekaf driver to run.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    /// <param name="mechanism">The mechanism's name.</param>
    public static string MechanismNeedsCallback(string label, string mechanism) =>
        $"{label}: it authenticates with {mechanism}, which only a builder callback completes, and none of this cluster's reached the Dekaf driver, so it was not listed.";

    /// <summary>The startup problem of a cluster whose authentication (given to <c>AddCluster</c>) Dekaf refused to build: the exception's type, never its message, which can hold a secret.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    /// <param name="client">The client the authentication is for: <c>consumer</c> or <c>admin client</c>.</param>
    /// <param name="detail">The exception's type name.</param>
    public static string AuthenticationRefused(string label, string client, string? detail) =>
        $"{label}: Dekaf refused the authentication given to AddCluster for its {client} ({detail}), so it was not listed.";

    /// <summary>The refusal of a <c>KafkaDekafAuthentication</c> that sets nothing.</summary>
    public const string AuthenticationEmpty =
        "The KafkaDekafAuthentication given to AddCluster sets nothing: set Tls, OAuthBearer, OAuthBearerTokenProvider, AwsMskIam or Gssapi, or add the cluster with AddCluster(key, connection).";

    /// <summary>The refusal of a <c>KafkaDekafAuthentication</c> that sets two SASL mechanisms.</summary>
    /// <param name="first">The first property set.</param>
    /// <param name="second">The second property set.</param>
    public static string AuthenticationTwoWays(string first, string second) =>
        $"The KafkaDekafAuthentication given to AddCluster sets both {first} and {second}: set one, because a client authenticates one way.";

    /// <summary>The refusal of a <c>KafkaDekafAuthentication</c> with a SASL mechanism beside a connection that has one.</summary>
    /// <param name="connectionMechanism">The connection's mechanism.</param>
    /// <param name="authentication">The authentication's property that is set.</param>
    public static string AuthenticationBesideConnectionSasl(string connectionMechanism, string authentication) =>
        $"The connection given to AddCluster authenticates with {connectionMechanism} and its KafkaDekafAuthentication with {authentication}: a client authenticates one way, so set the connection's SaslMechanism to None.";

    /// <summary>The refusal of a <c>GssapiConfig</c> that names a keytab: Dekaf would set an environment variable of the whole process from it.</summary>
    public const string GssapiKeytabRefused =
        "The Dekaf driver takes a GssapiConfig without KeytabPath: Dekaf would set KRB5_CLIENT_KTNAME for the whole process from it, which changes the Kerberos of the application's own code. " +
        "Set KRB5_CLIENT_KTNAME in the application's environment, or use its credential cache, and Data Studio's clients use it as the application's do.";

    /// <summary>The refusal of a Dekaf outside the range the driver reads: the version found and the range accepted.</summary>
    /// <param name="loaded">The loaded Dekaf version.</param>
    /// <param name="floor">The build's floor.</param>
    /// <param name="ownVersion">The driver's own release version.</param>
    public static string ClientRefusal(Version loaded, Version floor, string ownVersion)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(floor);

        int major = DekafClientGuard.SupportedMajor;

        return $"Data Studio {ownVersion} reads Kafka with Dekaf {Show(floor)} up to, but not including, {major + 1}.0.0, and this application uses Dekaf {Show(loaded)}. " +
            $"Use a Dekaf {Show(floor)} or later of major version {major} for this Data Studio.";
    }

    /// <summary>The startup problem of a build that carries no Dekaf floor: a defect of the package.</summary>
    /// <param name="metadataKey">The key of the assembly metadata the floor is written under.</param>
    /// <param name="shown">What the metadata says, quoted, or <c>missing</c>.</param>
    public static string FloorMissing(string metadataKey, string shown) =>
        $"DataStudio.Kafka.Dekaf was built without its Dekaf floor ({metadataKey} is {shown}); this is a defect of the package.";

    /// <summary>The refusal of an application deployed without the engine the driver needs.</summary>
    /// <param name="required">The version the driver needs.</param>
    /// <param name="engine">The engine's assembly name.</param>
    public static string EngineNotDeployed(string required, string engine) =>
        $"DataStudio.Kafka.Dekaf {required} needs {engine} {required} exactly, and this application was deployed " +
        $"without {engine}. The packages are released together: pin {engine} to {required}, or remove its " +
        $"PackageVersion row and let DataStudio.Kafka.Dekaf bring it.";

    /// <summary>The refusal of an application whose engine is another build than the driver's.</summary>
    /// <param name="shownRequired">The build the driver needs, as the message names it.</param>
    /// <param name="shownFound">The build found, as the message names it.</param>
    /// <param name="required">The release version a package reference must say.</param>
    /// <param name="engine">The engine's assembly name.</param>
    public static string EngineVersionMismatch(string shownRequired, string shownFound, string required, string engine) =>
        $"DataStudio.Kafka.Dekaf {shownRequired} needs {engine} {shownRequired} exactly, and found {engine} " +
        $"{shownFound}. The packages are released together and must be upgraded together: a central PackageVersion or a " +
        $"PackageReference for {engine} must say {required}, or be removed and let DataStudio.Kafka.Dekaf bring it.";

    private static string Show(Version version) =>
        string.Create(CultureInfo.InvariantCulture, $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}");
}
