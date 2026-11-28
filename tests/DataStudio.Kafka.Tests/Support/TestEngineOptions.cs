using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Tests.Support;

namespace DataStudio.Kafka.Tests;

/// <summary>What a fast test needs to give the engine a cluster source with no client: the fake driver, unless the test chose a driver of its own (AGENTS.md D36).</summary>
internal static class TestEngineOptions
{
    /// <summary>Chooses <see cref="FakeKafkaDriver" /> when no driver was chosen, then adds the source.</summary>
    /// <param name="options">The engine options.</param>
    /// <param name="source">The source's factory.</param>
    public static KafkaEngineOptions AddSourceForTest(this KafkaEngineOptions options, Func<IServiceProvider, IKafkaClusterSource> source)
    {
        if (options.Driver is null)
        {
            options.UseDriver(new FakeKafkaDriver());
        }

        options.ClusterSources.Add(source);
        return options;
    }
}
