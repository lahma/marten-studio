using System.Text.RegularExpressions;

using Confluent.Kafka;

using DataStudio.Kafka.Confluent.Wire;
using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Confluent;

/// <summary>
/// The Confluent.Kafka driver (AGENTS.md D36): the wire over librdkafka, its admin pool, the offsets reader of the group-offsets read, the engine's client
/// handlers and the settings reader, made from the engine's options on first use and owned, as one disposable object, by the container that holds the factory.
/// </summary>
internal sealed partial class ConfluentDriver : IKafkaDriver
{
    /// <summary>The driver's name for messages.</summary>
    public const string DriverName = "Confluent.Kafka";

    private readonly KafkaConfluentOptions options = new();
    private string? groupIdPrefix;

    /// <inheritdoc />
    public string Name => DriverName;

    /// <summary>The driver's options, as <c>UseConfluent</c> writes them. Written until the options are first validated; the validation takes its copy.</summary>
    public KafkaConfluentOptions Options => options;

    /// <summary>
    /// The prefix of every scan consumer's group id: the options' value at the first validation, and never read from the live options afterwards, so that a write
    /// after validation reaches nothing (REVIEW-ENG-A 8).
    /// </summary>
    public string GroupIdPrefix => groupIdPrefix ?? options.GroupIdPrefix;

    /// <inheritdoc />
    public void ValidateOptions(List<string> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);

        string prefix = groupIdPrefix ?? options.GroupIdPrefix;

        if (prefix is null || !GroupIdPrefixPattern().IsMatch(prefix))
        {
            problems.Add(KafkaConfluentText.GroupIdPrefixInvalid);
        }

        groupIdPrefix ??= prefix;
    }

    /// <inheritdoc />
    public void Validate(string label, KafkaClusterConnection connection, List<string> problems)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(problems);

        if (connection is not (ConfluentConnection or KafkaNeutralConnection))
        {
            problems.Add(KafkaConfluentText.ConnectionForAnotherDriver(label));
        }

        // A mechanism only a builder callback completes (a Wolverine 7 host's OAuth bearer, MSK IAM or GSSAPI) needs a callback run on Dekaf's builders, which this driver cannot do: the cluster is refused here, and
        // the Dekaf driver lists it. A builder callback beside PLAIN or SCRAM is ignored, as it always was: the neutral connection reaches the cluster without it.
        if (connection is KafkaNeutralConnection neutral)
        {
            foreach (string mechanism in new[] { neutral.Consumer.MechanismInCallbacks, neutral.Admin.MechanismInCallbacks }.OfType<string>().Distinct(StringComparer.Ordinal))
            {
                problems.Add(KafkaConfluentText.MechanismInCallbacks(label, mechanism));
            }
        }
    }

    /// <inheritdoc />
    public IKafkaWireFactory CreateWireFactory(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        KafkaEngineSnapshot snapshot = services.GetRequiredService<KafkaEngineSnapshot>();
        TimeProvider time = services.GetRequiredService<KafkaEngineClock>().Time;
        KafkaEngineLoggers loggers = services.GetRequiredService<KafkaEngineLoggers>();
        ConfluentClientEvents events = new(loggers, services.GetRequiredService<KafkaLogOnce>(), time);
        string prefix = GroupIdPrefix;
        TimeSpan retiredWait = snapshot.RequestTimeout + TimeSpan.FromSeconds(1);

        KafkaAdminPool<IAdminClient> admin = new(
            cluster => ConfluentWireFactory.BuildAdminClient(cluster, events),
            "admin",
            time,
            snapshot.AdminIdleTimeout,
            loggers.Clients,
            retiredWait);

        // The group-offsets read's own handle: a consumer that is never subscribed, with an admin client over it (D36, librdkafka #5040).
        KafkaAdminPool<ConfluentOffsetsReader> offsets = new(
            cluster => new ConfluentOffsetsReader(cluster, prefix, events),
            "offsets",
            time,
            snapshot.AdminIdleTimeout,
            loggers.Clients,
            retiredWait);

        return new ConfluentWireFactory(admin, offsets, snapshot, prefix, events, loggers);
    }

    /// <inheritdoc />
    public IKafkaClusterSettingsReader CreateSettingsReader(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return new ConfluentSettingsReader(services.GetRequiredService<KafkaEngineSnapshot>(), GroupIdPrefix);
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{0,100}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex GroupIdPrefixPattern();
}
