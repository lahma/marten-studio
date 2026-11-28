using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Tests.Support;

/// <summary>
/// A driver that is no client (AGENTS.md D36): the fast suite's seam for everything that needs a driver chosen and no broker reached. It makes the wire factory
/// the test gave it (the fake broker's), refuses nothing a neutral connection says, and refuses every native form: a connection of another driver's.
/// </summary>
internal sealed class FakeKafkaDriver(string name = "Fake", IKafkaWireFactory? factory = null) : IKafkaDriver
{
    /// <summary>Messages the driver was asked to validate, in order.</summary>
    public List<string> Validated { get; } = [];

    /// <inheritdoc />
    public string Name => name;

    /// <inheritdoc />
    public IKafkaWireFactory CreateWireFactory(IServiceProvider services) =>
        factory ?? throw new InvalidOperationException("The fake driver was given no wire factory.");

    /// <inheritdoc />
    public IKafkaClusterSettingsReader CreateSettingsReader(IServiceProvider services) =>
        new EmptySettingsReader();

    /// <inheritdoc />
    public void ValidateOptions(List<string> problems)
    {
    }

    /// <inheritdoc />
    public void Validate(string label, KafkaClusterConnection connection, List<string> problems)
    {
        Validated.Add(label);

        if (connection is not KafkaNeutralConnection)
        {
            problems.Add(label + ": the connection was made for another Kafka driver, and the fake driver cannot use it.");
        }
    }

    private sealed class EmptySettingsReader : IKafkaClusterSettingsReader
    {
        public KafkaClusterSettingsView Read(KafkaClusterDefinition definition) => new([], [], false);
    }
}
