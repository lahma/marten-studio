using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Core.Drivers;

/// <summary>
/// The Kafka client the engine reads with (AGENTS.md D36): the one place a client's types begin. <c>DataStudio.Kafka.Core</c> references no client; a driver package
/// does (<c>DataStudio.Kafka.Confluent</c>), implements this seam, and is chosen by the host with one call (<c>UseConfluent()</c>). There is one driver per application.
/// The seam is internal, granted by <c>InternalsVisibleTo</c> to the driver packages, each of which checks its own build against this one's before it uses any of it.
/// </summary>
internal interface IKafkaDriver
{
    /// <summary>The driver's name for messages, for example <c>Confluent.Kafka</c>.</summary>
    string Name { get; }

    /// <summary>
    /// Creates the factory of the cluster wires and everything the driver keeps for them (client pools, event handlers). The driver owns what it creates as one
    /// disposable object, so the container that holds the factory disposes it.
    /// </summary>
    /// <param name="services">The application's services.</param>
    IKafkaWireFactory CreateWireFactory(IServiceProvider services);

    /// <summary>Creates the reader of a cluster's settings, for the Settings page.</summary>
    /// <param name="services">The application's services.</param>
    IKafkaClusterSettingsReader CreateSettingsReader(IServiceProvider services);

    /// <summary>Adds what is wrong with the driver's own options, if anything. Called with the engine's, each time the options are validated.</summary>
    /// <param name="problems">The list the engine reports startup problems through.</param>
    void ValidateOptions(List<string> problems);

    /// <summary>Adds what is wrong with a cluster's connection for this driver: a connection of another driver's native form, or a value it cannot use.</summary>
    /// <param name="label">The cluster as the engine labels it in a message, for example <c>Cluster 'main'</c>.</param>
    /// <param name="connection">The cluster's connection.</param>
    /// <param name="problems">The list the engine reports startup problems through.</param>
    void Validate(string label, KafkaClusterConnection connection, List<string> problems);
}

/// <summary>Reads one cluster's configuration for display: a driver's own, because a driver's settings are its client's.</summary>
internal interface IKafkaClusterSettingsReader
{
    /// <summary>The settings of a cluster for the page.</summary>
    /// <param name="definition">The cluster.</param>
    KafkaClusterSettingsView Read(KafkaClusterDefinition definition);
}

/// <summary>The sentences the engine says about drivers.</summary>
internal static class KafkaDriverMessages
{
    /// <summary>The startup problem of a cluster with no driver.</summary>
    public const string NoDriver = "No Kafka driver is configured: call UseConfluent() (package DataStudio.Kafka.Confluent) or UseDekaf() (package DataStudio.Kafka.Dekaf).";

    /// <summary>The refusal of a second, different driver.</summary>
    /// <param name="existing">The driver already chosen.</param>
    /// <param name="requested">The driver asked for.</param>
    public static string TwoDrivers(string existing, string requested) =>
        $"Data Studio's Kafka engine already uses the {existing} driver, and {requested} was asked for as well: an application uses one Kafka driver.";
}
