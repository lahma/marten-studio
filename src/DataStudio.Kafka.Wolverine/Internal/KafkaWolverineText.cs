using System.Globalization;

using DataStudio.Kafka.Core.Clusters;

namespace DataStudio.Kafka.Internal;

/// <summary>
/// The Wolverine adapter's own words (D49): the sentences it says to a host at startup (its version refusals) and every note the Settings page shows about
/// a cluster, a topic or a tenant the adapter did not list. A sentence is a constant, or a method that composes it from values; nothing else in this assembly
/// spells one, which <c>KafkaEngineWordsScanTests</c> holds. The sentences are pinned in <c>WordsTests_DataStudioKafkaWolverine</c>.
/// </summary>
internal static class KafkaWolverineText
{
    /// <summary>The Settings page's sentence while the tenants are not read yet.</summary>
    public const string TenantClustersListedAfterStart = "Tenant clusters are listed once the application has started.";

    /// <summary>The Settings page's sentence while a transport's servers are not set yet: Wolverine sets some when the application starts.</summary>
    public const string ClustersListedAfterStart = "Wolverine's clusters are listed once the application has started.";

    /// <summary>What a topic's description adds when an endpoint writing to or reading from it has Wolverine's raw-JSON mapper, which places nothing but writes none of Wolverine's headers: header names may differ.</summary>
    public const string CustomEnvelopeMapperHeaders = " · custom envelope mapper: header names may differ";

    /// <summary>What a topic's description adds when an endpoint writing to or reading from it has an envelope mapper that may place a record in a partition: its headers may be named otherwise, and it may choose the partition of a record, so no partitioner is claimed.</summary>
    public const string CustomEnvelopeMapper = " · custom envelope mapper: header names may differ, and its records may be placed by the mapper, so no partitioner is claimed";

    /// <summary>The refusal of an application deployed without the engine the adapter needs.</summary>
    /// <param name="required">The version the adapter needs.</param>
    /// <param name="engine">The engine's assembly name.</param>
    public static string EngineNotDeployed(string required, string engine) =>
        $"DataStudio.Kafka.Wolverine {required} needs {engine} {required} exactly, and this application was deployed " +
        $"without {engine}. The packages are released together: pin {engine} to {required}, or remove its " +
        $"PackageVersion row and let DataStudio.Kafka.Wolverine bring it.";

    /// <summary>The refusal of an application whose engine is another build than the adapter's.</summary>
    /// <param name="shownRequired">The build the adapter needs, as the message names it.</param>
    /// <param name="shownFound">The build found, as the message names it.</param>
    /// <param name="required">The release version a package reference must say.</param>
    /// <param name="engine">The engine's assembly name.</param>
    public static string EngineVersionMismatch(string shownRequired, string shownFound, string required, string engine) =>
        $"DataStudio.Kafka.Wolverine {shownRequired} needs {engine} {shownRequired} exactly, and found {engine} " +
        $"{shownFound}. The packages are released together and must be upgraded together: a central PackageVersion or a " +
        $"PackageReference for {engine} must say {required}, or be removed and let DataStudio.Kafka.Wolverine bring it.";

    /// <summary>The note of an application with no Wolverine registered.</summary>
    public static KafkaSourceNote WolverineNotRegistered() =>
        new("clusters", "Wolverine is not registered in this application", "Wolverine is not registered in this application, so no cluster was listed.");

    /// <summary>The note of a Wolverine with no Kafka transport.</summary>
    public static KafkaSourceNote NoKafkaTransport() =>
        new("clusters", "Wolverine has no Kafka transport", "Wolverine has no Kafka transport in this application, so no cluster was listed.");

    /// <summary>The note of a failure reading Wolverine's configuration.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static KafkaSourceNote ReadingFailed(string exceptionType) =>
        new("clusters", "reading Wolverine's configuration failed (" + exceptionType + ")", "Reading Wolverine's configuration failed (" + exceptionType + "), so some clusters were not listed.");

    /// <summary>The note of a Wolverine whose Kafka configuration this build cannot read.</summary>
    /// <param name="wolverineVersion">Wolverine's own version.</param>
    /// <param name="ownVersion">This adapter's version.</param>
    public static KafkaSourceNote ShapeRefused(string wolverineVersion, string ownVersion) =>
        new(
            "clusters",
            "this Wolverine version keeps its Kafka configuration in a form Data Studio cannot read",
            "Wolverine " + wolverineVersion + " keeps its Kafka configuration in a form Data Studio " + ownVersion + " cannot read, so no cluster was listed.");

    /// <summary>The note of a transport whose name makes no cluster key.</summary>
    /// <param name="broker">The transport's name.</param>
    public static KafkaSourceNote BrokerNameMakesNoKey(string broker) =>
        new("a cluster", "its broker name makes no cluster key", "The Kafka transport '" + broker + "' was not listed: its name makes no cluster key.");

    /// <summary>The note of a transport whose cluster key another transport has.</summary>
    /// <param name="broker">The transport's name.</param>
    /// <param name="key">The cluster key its name makes.</param>
    public static KafkaSourceNote BrokerKeyAlreadyUsed(string broker, string key) =>
        new("a cluster", "its key is already used", "The Kafka transport '" + broker + "' was not listed: its name makes the cluster key '" + key + "', which another transport has.");

    /// <summary>The note of a transport with more consumer groups than are shown with lag.</summary>
    /// <param name="most">The most groups.</param>
    /// <param name="label">The transport as the sentence labels it.</param>
    public static KafkaSourceNote TooManyConsumerGroups(int most, string label)
    {
        string shown = most.ToString(CultureInfo.InvariantCulture);

        return new("consumer groups", "there are more than " + shown + " of them", "Only the first " + shown + " consumer groups of " + label + ", by name, are shown with lag.");
    }

    /// <summary>The note of a cluster callback of the host that threw.</summary>
    /// <param name="exceptionType">The exception's type name.</param>
    public static KafkaSourceNote ClusterCallbackThrew(string exceptionType) =>
        new(
            "a cluster callback",
            "it threw (" + exceptionType + ")",
            "A Cluster callback threw (" + exceptionType + "), so the rest of what it set for this cluster was not applied.");

    /// <summary>The note of a transport with no bootstrap servers.</summary>
    /// <param name="label">The transport as the sentence labels it.</param>
    public static KafkaSourceNote NoBootstrapServers(string label) =>
        new("a cluster", "it has no bootstrap servers", "Wolverine's " + label + " has no bootstrap servers, so it was not listed.");

    /// <summary>The note of a tenant whose id Data Studio cannot address.</summary>
    public static KafkaSourceNote TenantIdNotAddressable() =>
        new("a tenant cluster", "its id is one Data Studio cannot address", "A tenant's cluster was not listed: its id is one Data Studio cannot address.");

    /// <summary>The note of a tenant Wolverine had not connected.</summary>
    /// <param name="tenant">The tenant's id.</param>
    public static KafkaSourceNote TenantNotConnected(string tenant) =>
        new(
            "a tenant cluster",
            "Wolverine had not connected it",
            "Tenant " + tenant + "'s cluster is not listed: Wolverine had not connected it when Data Studio read the configuration after the application started.");

    /// <summary>The note of a transport with more tenants than are listed.</summary>
    /// <param name="most">The most tenants.</param>
    /// <param name="skipped">How many were not listed.</param>
    public static KafkaSourceNote TooManyTenants(int most, int skipped)
    {
        string shown = most.ToString(CultureInfo.InvariantCulture);

        return new(
            "tenant clusters",
            "there are more than " + shown + " of them",
            "Only the first " + shown + " tenant clusters of a transport, by id, are listed; " + skipped.ToString(CultureInfo.InvariantCulture) + " more were not.");
    }

    /// <summary>The note of tenant clusters that cannot be listed because Wolverine's cache has another shape.</summary>
    public static KafkaSourceNote TenantShapeMismatch() =>
        new(
            "tenant clusters",
            "this Wolverine version does not expose them as Data Studio expects",
            "Wolverine's broker-per-tenant clusters are not listed: this Wolverine version does not expose them as Data Studio expects.");

    /// <summary>The note of a topic whose name Data Studio cannot address.</summary>
    /// <param name="name">The topic.</param>
    public static KafkaSourceNote TopicNameNotAddressable(string name) =>
        new("a topic", "its name is one Data Studio cannot address", "The topic '" + name + "' was not listed: its name is one Data Studio cannot address.");

    /// <summary>The note of a transport with more topics than are listed.</summary>
    /// <param name="most">The most topics.</param>
    public static KafkaSourceNote TooManyTopics(int most)
    {
        string shown = most.ToString(CultureInfo.InvariantCulture);

        return new("topics", "there are more than " + shown + " of them", "Only the first " + shown + " topics of a Wolverine transport, by name, are listed.");
    }

    /// <summary>The note of a topic that is on another cluster.</summary>
    /// <param name="name">The topic.</param>
    public static KafkaSourceNote TopicOnAnotherCluster(string name) =>
        new("a topic", "it is on another cluster", "The topic '" + name + "' is on another cluster, so it is not listed here.");
}
