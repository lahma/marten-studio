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

    /// <summary>Why the host's interceptors, builder delegates and handlers do not run.</summary>
    public const string HostCodeNeverRuns = "the host's code never runs in the studio's clients";

    /// <summary>Why the engine sets <c>enable.metrics.push</c>.</summary>
    public const string NoMetricsPush = "the studio's clients never appear in the cluster's client metrics (KIP-714 client telemetry is off in every client, admin and scan)";

    /// <summary>The startup problem of a cluster whose connection another driver made.</summary>
    /// <param name="label">The cluster as a message labels it.</param>
    public static string ConnectionForAnotherDriver(string label) =>
        label + ": the connection was made for another Kafka driver, and the Dekaf driver cannot use it.";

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
