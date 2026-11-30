using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Internal;
using DataStudio.Kafka.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DataStudio.Kafka.Tests.Registration;

/// <summary>D35: a capability that is on, with the shell's master switch off and no Kafka policy to answer for it, is refused at start - with no escape hatch.</summary>
public class KafkaStartupGuardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task Start(Action<DataStudioOptions> shell, Action<KafkaOptions> kafka)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddDataStudio(shell).AddKafka(kafka);
        ServiceProvider provider = services.BuildServiceProvider();

        return provider.GetServices<IHostedService>().OfType<KafkaStartupGuard>().Single().StartAsync(Ct);
    }

    private const string NoDriver = "No Kafka driver is configured: call UseConfluent() (package DataStudio.Kafka.Confluent) or UseDekaf() (package DataStudio.Kafka.Dekaf).";

    [Fact]
    public async Task A_cluster_source_and_no_driver_refuses_to_start_with_the_sentence()
    {
        // What UseWolverineKafka() adds, with no UseConfluent(): the upgrade mistake of a Wolverine host.
        Func<Task> start = () => Start(static _ => { }, static o => o.ClusterSources.Add(static _ => new FakeClusterSource(new KafkaClusterContribution([], []))));

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(NoDriver);
    }

    [Fact]
    public async Task A_cluster_and_no_driver_refuses_to_start_with_the_sentence()
    {
        Func<Task> start = () => Start(static _ => { }, static o => o.AddRegistration("main", new KafkaNeutralConnection(new KafkaNeutralEndpoint("broker:9092")), null));

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(NoDriver);
    }

    [Fact]
    public async Task A_cluster_and_a_driver_starts()
    {
        await Start(static _ => { }, static o =>
        {
            o.UseConfluent();
            o.AddRegistration("main", new KafkaNeutralConnection(new KafkaNeutralEndpoint("broker:9092")), null);
        });
    }

    [Fact]
    public async Task A_host_with_no_cluster_and_no_source_still_starts_without_a_driver()
    {
        await Start(static _ => { }, static _ => { });
    }

    [Fact]
    public async Task A_capability_with_no_policy_refuses_to_start()
    {
        Func<Task> start = () => Start(static _ => { }, static o => o.Capabilities.SearchRecords = true);

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be(
            "Data Studio has SearchRecords enabled and no policy decides who may use them: every visitor admitted to the studio could read the records "
            + "of every topic this application's credentials can read. Set KafkaOptions.CapabilityAuthorizationPolicy (asked for each "
            + "capability use, once per topic), or KafkaOptions.ClusterAuthorizationPolicy (asked for every read, once per topic), or turn the "
            + "capabilities off; DataStudioOptions.ReadOnly = true turns them all off.");
    }

    [Theory]
    [InlineData("ReadPayloads")]
    [InlineData("ExportRecords")]
    [InlineData("LiveTail")]
    public async Task Each_capability_alone_with_no_policy_refuses_to_start(string capability)
    {
        Func<Task> start = () => Start(
            static _ => { },
            o =>
            {
                typeof(KafkaCapabilities).GetProperty(capability)!.SetValue(o.Capabilities, true);

                // ReadPayloads on its own is refused by the options themselves (it needs SearchRecords); the two new flags are not.
                o.Capabilities.SearchRecords = capability == "ReadPayloads";
            });

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain(capability + " enabled and no policy decides");
    }

    [Theory]
    [InlineData("ExportRecords")]
    [InlineData("LiveTail")]
    public async Task A_new_capability_without_SearchRecords_but_with_a_policy_starts(string capability)
    {
        await Start(
            static _ => { },
            o =>
            {
                typeof(KafkaCapabilities).GetProperty(capability)!.SetValue(o.Capabilities, true);
                o.ClusterAuthorizationPolicy = "kafka-topics";
            });
    }

    [Fact]
    public async Task A_capability_under_ReadOnly_starts()
    {
        await Start(static o => o.ReadOnly = true, static o => o.Capabilities = KafkaCapabilities.All());
    }

    [Theory]
    [InlineData("cluster")]
    [InlineData("capability")]
    public async Task A_capability_with_either_policy_starts(string which)
    {
        await Start(
            static _ => { },
            o =>
            {
                o.Capabilities = KafkaCapabilities.All();
                if (which == "cluster")
                {
                    o.ClusterAuthorizationPolicy = "kafka-topics";
                }
                else
                {
                    o.CapabilityAuthorizationPolicy = "kafka-search";
                }
            });
    }

    [Fact]
    public async Task A_whitespace_policy_is_no_policy()
    {
        Func<Task> start = () => Start(static _ => { }, static o =>
        {
            o.Capabilities.SearchRecords = true;
            o.ClusterAuthorizationPolicy = "  ";
            o.CapabilityAuthorizationPolicy = string.Empty;
        });

        await start.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task No_capability_starts_without_a_policy()
    {
        await Start(static _ => { }, static _ => { });
    }
}
