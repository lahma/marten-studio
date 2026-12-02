using System.Net;

using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

using Dekaf.Networking;

namespace DataStudio.Kafka.Integration.Tests.Wolverine;

/// <summary>
/// 370-D decision 5 on Kafka 4.4, plaintext: a SOCKS5 proxy a builder callback sets (<c>WithProxy</c>, Dekaf 1.31.0) is carried by the clients the Dekaf driver builds, with no code of the driver's own: the built admin client and
/// scan consumer connect to the broker through the proxy, which authenticates them (RFC 1929) and counts what it relays. A metadata read (the window's resolution, which the admin client answers) and then one scan, which the
/// spike did not probe, both go through it, and the proxy's address and credentials are never worded. The relay is in-process (<see cref="Socks5Relay" />), so a connection that went around it is a connection it never counted.
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class WolverineCallbackProxyLiveTests(Kafka4Fixture fixture)
{
    private const string ProxyUser = "proxy-user";
    private const string ProxyPassword = "proxy-secret";
    private const int Records = 6;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ProxyConfig ProxyOf(Socks5Relay relay) =>
        new(new Uri("socks5h://127.0.0.1:" + relay.Port)) { Credentials = new NetworkCredential(ProxyUser, ProxyPassword) };

    [KafkaFact]
    public async Task A_proxy_a_callback_sets_carries_the_metadata_read_and_a_scan_of_the_dekaf_driver()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await using LiveContractCluster seed = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = seed.NewTopic("proxy");
        await seed.CreateTopicAsync(topic, 1);
        await seed.ProduceAsync(topic, 0, [.. Enumerable.Range(0, Records).Select(static i => LiveRecords.At(i, "k-" + i, "v-" + i))]);

        await using Socks5Relay relay = new(ProxyUser, ProxyPassword);
        ProxyConfig proxy = ProxyOf(relay);

        await using LiveScanEngine engine = LiveScanEngine.Create(
            fixture,
            "admin",
            driver: KafkaDriverKind.Dekaf,
            consumerCallback: b => b.WithProxy(proxy),
            adminCallback: b => b.WithProxy(proxy));

        // The plan resolves the window from the admin client's metadata and offsets: every connection of that read is the relay's.
        KafkaScanPlan plan = await engine.PlanAsync(LiveScanEngine.Request([topic]), Token);

        plan.Errors.Should().BeEmpty();
        relay.Connects.Should().BeGreaterThan(0, "the admin client's metadata read went through the proxy, not around it");
        relay.AuthFailures.Should().Be(0);

        int afterMetadata = relay.Connects;

        KafkaScanStart started = engine.Scanner.Start(plan, engine.Owner, confirmed: true);
        started.Refusal.Should().BeNull();

        await using KafkaScanHandle handle = started.Handle!;
        KafkaScanResult result = await handle.Result.WaitAsync(TimeSpan.FromMinutes(3), Token);

        result.StopReason.Should().Be(KafkaScanStopReason.Completed);
        handle.Matches.Should().HaveCount(Records, "the scan read every record through the proxy");
        relay.Connects.Should().BeGreaterThan(afterMetadata, "the scan consumer's own connections went through the proxy too");
        string brokerPort = ":" + fixture.Bootstrap.Split(':').Last();

        relay.Targets.Should().OnlyContain(target => target.EndsWith(brokerPort, StringComparison.Ordinal), "the proxy was asked for the broker and nothing else");
        relay.AuthFailures.Should().Be(0);
    }

    [KafkaFact]
    public async Task A_proxys_credentials_are_never_in_a_log_line_or_a_sentence_of_the_module()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await using LiveContractCluster seed = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = seed.NewTopic("proxy-secret");
        await seed.CreateTopicAsync(topic, 1);
        await seed.ProduceAsync(topic, 0, [LiveRecords.At(0, "k", "v")]);

        await using Socks5Relay relay = new(ProxyUser, ProxyPassword);
        ProxyConfig proxy = ProxyOf(relay);

        await using LiveScanEngine engine = LiveScanEngine.Create(
            fixture,
            "admin",
            driver: KafkaDriverKind.Dekaf,
            consumerCallback: b => b.WithProxy(proxy),
            adminCallback: b => b.WithProxy(proxy));

        (KafkaScanPlan _, KafkaScanResult result, IReadOnlyList<KafkaMatch> matches) = await engine.RunAsync(LiveScanEngine.Request([topic]), Token);

        result.StopReason.Should().Be(KafkaScanStopReason.Completed);
        matches.Should().ContainSingle();
        engine.Logs.Entries.Should().NotContain(entry => entry.Message.Contains(ProxyPassword, StringComparison.Ordinal) || entry.Message.Contains(ProxyUser, StringComparison.Ordinal), "the proxy's credentials are the callback's secret");
    }
}
