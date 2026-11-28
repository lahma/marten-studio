namespace DataStudio.Kafka;

/// <summary>What the Confluent.Kafka driver of the Kafka engine takes beyond the engine's own options (AGENTS.md D36): <c>kafka.UseConfluent(o =&gt; ...)</c>.</summary>
public sealed class KafkaConfluentOptions
{
    /// <summary>The prefix of the group id every scan consumer gets, followed by the scan's id. Default <c>data-studio-</c>.</summary>
    public string GroupIdPrefix { get; set; } = "data-studio-";
}
