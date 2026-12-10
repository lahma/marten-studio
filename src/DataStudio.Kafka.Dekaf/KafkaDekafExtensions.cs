using System.Runtime.CompilerServices;

using DataStudio.Kafka.Dekaf;
using DataStudio.Kafka.Dekaf.Wire;

namespace DataStudio.Kafka;

/// <summary>
/// The Dekaf driver of the Kafka engine (AGENTS.md D36): the call a host that reads Kafka with Dekaf makes. A host chooses one driver, and a second, different one is refused.
/// The clusters come from <c>AddCluster(key, KafkaConnection)</c>, from this driver's <c>AddCluster(key, KafkaConnection, KafkaDekafAuthentication)</c> (a client certificate, OAuth bearer, AWS MSK IAM or GSSAPI),
/// from a cluster source (<c>UseWolverineKafka()</c>) or from the host's own code; this driver reads the neutral connection and that authentication.
/// </summary>
/// <remarks>
/// The driver reads Kafka 3.8 and later: the description of a topic uses <c>DescribeTopicPartitions</c>, which arrived in 3.8 (measured on 3.9.2 and 4.4.0, tested on 4.4.0). Dekaf's own documented floor, for its group consumers, is Kafka 4.0, which is Dekaf's. The driver needs Dekaf 1.30.0 or later (a Dekaf of the same major
/// is loaded as the host's own): the first release that can turn off client telemetry, which every client this driver builds does (thomhurst/Dekaf#4221, D37), and that reads a <c>LogAppendTime</c> record's broker timestamp (#4220, D38).
/// </remarks>
public static class KafkaDekafExtensions
{
    /// <summary>
    /// Reads Kafka with Dekaf. Needed once; called again, it changes nothing but the options it is given.
    /// </summary>
    /// <param name="options">The Kafka module's options: <c>services.AddKafka(k =&gt; k.UseDekaf())</c>.</param>
    /// <param name="configure">The driver's options.</param>
    /// <returns>These options.</returns>
    /// <exception cref="InvalidOperationException">Another driver was chosen, DataStudio.Kafka.Core is not the build this DataStudio.Kafka.Dekaf was built with, or the Dekaf this application loads is below this build's floor or of another major version.</exception>
    public static KafkaEngineOptions UseDekaf(this KafkaEngineOptions options, Action<KafkaDekafOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Names only KafkaEngineOptions, which is public: everything of DataStudio.Kafka.Core's internals is behind the guard (KafkaDekafVersionGuardTests).
        KafkaDekafVersionGuard.Ensure();

        // The Dekaf the host loaded, which no package pin reaches: refused with a sentence, before any Dekaf member this driver uses is touched (#109 2).
        DekafClientGuard.Ensure();

        return Choose(options, configure);
    }

    /// <summary>
    /// Adds a cluster from the client-neutral connection whose studio clients also authenticate with Dekaf's own settings (a client certificate, OAuth bearer, AWS MSK IAM or GSSAPI), and reads Kafka with Dekaf:
    /// it chooses the Dekaf driver, as <c>UseDekaf()</c> does. The authentication runs on every client the driver builds for the cluster, after the connection and before the studio's own settings, behind the driver's read-only check
    /// (D37); nothing connects at startup.
    /// </summary>
    /// <param name="options">The Kafka module's options.</param>
    /// <param name="key">The cluster's key: lower-case letters, digits and hyphens, at most 63 characters. It travels in the address.</param>
    /// <param name="connection">How to reach the cluster: servers, client id, TLS, and PLAIN or SCRAM; copied now. It has no SASL mechanism when the authentication sets one.</param>
    /// <param name="authentication">
    /// Dekaf's own authentication settings for the cluster; its references are taken now. A variable that is <see langword="null" /> throws; a literal
    /// <see langword="null" /> binds to the engine's <c>AddCluster(key, connection, configure)</c> instead, which adds the cluster with no authentication and chooses no driver.
    /// </param>
    /// <param name="configure">Describes the cluster and its topics.</param>
    /// <returns>These options.</returns>
    /// <exception cref="ArgumentException">The authentication sets nothing, sets two SASL mechanisms, sets one beside a SASL mechanism of the connection, or holds a <c>GssapiConfig</c> with a <c>KeytabPath</c>.</exception>
    /// <exception cref="InvalidOperationException">Another driver was chosen, DataStudio.Kafka.Core is not the build this DataStudio.Kafka.Dekaf was built with, or the Dekaf this application loads is below this build's floor or of another major version.</exception>
    public static KafkaEngineOptions AddCluster(this KafkaEngineOptions options, string key, KafkaConnection connection, KafkaDekafAuthentication authentication, Action<KafkaClusterBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(authentication);

        KafkaDekafVersionGuard.Ensure();
        DekafClientGuard.Ensure();

        return Add(options, key, connection, authentication, configure);
    }

    /// <summary>The body below names the engine's internals, so it runs only after the version guard has passed.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static KafkaEngineOptions Add(KafkaEngineOptions options, string key, KafkaConnection connection, KafkaDekafAuthentication authentication, Action<KafkaClusterBuilder>? configure)
    {
        Choose(options, configure: null);

        DekafAuthentication taken = DekafAuthentication.Take(authentication, connection);

        return options.AddRegistration(key, taken.Connection(connection), configure);
    }

    /// <summary>The body below names the engine's internals, so it runs only after the version guard has passed.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static KafkaEngineOptions Choose(KafkaEngineOptions options, Action<KafkaDekafOptions>? configure)
    {
        DekafDriver driver = (DekafDriver)options.UseDriver(new DekafDriver());
        configure?.Invoke(driver.Options);
        return options;
    }
}
