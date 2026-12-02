using System.Net;
using System.Text;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;
using DataStudio.Marten.Tests.Support;

using Dekaf.Networking;

using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Integration.Tests.Wolverine;

/// <summary>
/// 370-D decision 5 on Kafka 4.4, plaintext: a SOCKS5 proxy a builder callback sets (<c>WithProxy</c>, Dekaf 1.31.0) is carried by the clients the Dekaf driver builds, with no code of the driver's own: the built admin client and
/// scan consumer connect to the broker through the proxy, which authenticates them (RFC 1929) and counts what it relays. The relay is in-process (<see cref="Socks5Relay" />), and the proof that it is the <b>only</b> route
/// is made in the tests (370-D2, review F8 of 370-D): with the relay stopped, a client built then cannot read, with it listening again the same read succeeds and the relay counts the CONNECTs, and a cluster whose
/// <i>consumer</i> alone carries the proxy has every CONNECT after its plan made by the consumer. A proxy's address and credentials are never worded, even when the credentials are in the proxy's URI (the form
/// Dekaf's own documentation warns about).
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class WolverineCallbackProxyLiveTests(Kafka4Fixture fixture)
{
    private const string ProxyUser = "proxy-user";
    private const string ProxyPassword = "proxy-secret";
    private const int Records = 6;

    /// <summary>A short request timeout, so that a read that cannot reach the cluster says so within seconds.</summary>
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(5);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ProxyConfig ProxyOf(Socks5Relay relay) =>
        new(new Uri("socks5h://127.0.0.1:" + relay.Port)) { Credentials = new NetworkCredential(ProxyUser, ProxyPassword) };

    /// <summary>The proxy with its credentials in the URI's user info, which <c>ProxyConfig.Uri</c> keeps whole.</summary>
    private static ProxyConfig ProxyWithUserInfo(Socks5Relay relay) =>
        new(new Uri($"socks5h://{ProxyUser}:{ProxyPassword}@127.0.0.1:{relay.Port}"));

    private LiveScanEngine EngineOf(ProxyConfig? admin, ProxyConfig? consumer) => LiveScanEngine.Create(
        fixture,
        "admin",
        configure: static options => options.RequestTimeout = ShortTimeout,
        driver: KafkaDriverKind.Dekaf,
        consumerCallback: b => ConfigureConsumer(b, consumer),
        adminCallback: b => ConfigureAdmin(b, admin));

    private static void ConfigureConsumer(global::Dekaf.ConsumerBuilder<string, byte[]> builder, ProxyConfig? proxy)
    {
        if (proxy is not null)
        {
            builder.WithProxy(proxy);
        }
    }

    private static void ConfigureAdmin(global::Dekaf.Admin.AdminClientBuilder builder, ProxyConfig? proxy)
    {
        if (proxy is not null)
        {
            builder.WithProxy(proxy);
        }
    }

    [KafkaFact]
    public async Task A_proxy_a_callback_sets_carries_the_metadata_read_and_a_scan_of_the_dekaf_driver_and_nothing_goes_around_it()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await using LiveContractCluster seed = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = seed.NewTopic("proxy");
        await seed.CreateTopicAsync(topic, 1);
        await seed.ProduceAsync(topic, 0, [.. Enumerable.Range(0, Records).Select(static i => LiveRecords.At(i, "k-" + i, "v-" + i))]);

        await using Socks5Relay relay = new(ProxyUser, ProxyPassword);
        ProxyConfig proxy = ProxyOf(relay);

        // With the relay stopped, a client built now has no way to the broker but the relay: the metadata read finds no cluster, and the relay counts nothing.
        relay.Pause();

        await using (LiveScanEngine stopped = EngineOf(proxy, proxy))
        {
            KafkaScanPlan unreachable = await stopped.PlanAsync(LiveScanEngine.Request([topic]), Token);

            unreachable.Ranges.Should().BeEmpty("with the proxy down, the admin client cannot read the cluster, and it has no other route");
            relay.Connects.Should().Be(0, "nothing reached the relay while it was stopped");
        }

        relay.Resume();

        // With it listening again, the same read answers, through it.
        await using LiveScanEngine engine = EngineOf(proxy, proxy);
        KafkaScanPlan plan = await engine.PlanAsync(LiveScanEngine.Request([topic]), Token);

        plan.Errors.Should().BeEmpty();
        plan.Ranges.Should().NotBeEmpty("the metadata read answers through the relay");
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
    public async Task A_consumer_that_alone_carries_the_proxy_reads_through_it_and_cannot_read_when_it_is_down()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await using LiveContractCluster seed = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = seed.NewTopic("proxy-consumer");
        await seed.CreateTopicAsync(topic, 1);
        await seed.ProduceAsync(topic, 0, [.. Enumerable.Range(0, Records).Select(static i => LiveRecords.At(i, "k-" + i, "v-" + i))]);

        await using Socks5Relay relay = new(ProxyUser, ProxyPassword);

        // The admin client has no proxy and reads the cluster directly, so every CONNECT the relay sees is a consumer's.
        await using LiveScanEngine engine = EngineOf(admin: null, consumer: ProxyOf(relay));
        KafkaScanPlan plan = await engine.PlanAsync(LiveScanEngine.Request([topic]), Token);

        plan.Errors.Should().BeEmpty();
        plan.Ranges.Should().NotBeEmpty("the admin client reads the broker directly");

        // The admin client has no proxy, so whatever the relay counted so far (the plan's offset reads use a consumer too) was a consumer's.
        int afterPlan = relay.Connects;

        // With the relay stopped the consumer has no route: the scan does not complete and reads nothing, and the relay counts nothing more.
        relay.Pause();

        KafkaScanStart refused = engine.Scanner.Start(plan, engine.Owner, confirmed: true);
        refused.Refusal.Should().BeNull();

        await using (KafkaScanHandle handle = refused.Handle!)
        {
            KafkaScanResult failed = await handle.Result.WaitAsync(TimeSpan.FromMinutes(3), Token);

            failed.StopReason.Should().NotBe(KafkaScanStopReason.Completed, "the scan consumer has only the proxy to reach the broker by");
            handle.Matches.Should().BeEmpty();
        }

        relay.Connects.Should().Be(afterPlan, "nothing reached the relay while it was stopped");

        // Listening again, the same scan reads every record, and every CONNECT the relay counted is the consumer's, for the broker.
        relay.Resume();

        KafkaScanStart started = engine.Scanner.Start(plan, engine.Owner, confirmed: true);
        started.Refusal.Should().BeNull();

        await using KafkaScanHandle second = started.Handle!;
        KafkaScanResult result = await second.Result.WaitAsync(TimeSpan.FromMinutes(3), Token);

        result.StopReason.Should().Be(KafkaScanStopReason.Completed);
        second.Matches.Should().HaveCount(Records);
        relay.Connects.Should().BeGreaterThan(afterPlan, "the consumer's connections went through the proxy");
        relay.Targets.Should().OnlyContain(target => target.EndsWith(":" + fixture.Bootstrap.Split(':').Last(), StringComparison.Ordinal));
        relay.AuthFailures.Should().Be(0);
    }

    [KafkaFact]
    public async Task A_proxys_credentials_in_its_uri_are_never_in_a_log_line_a_note_a_setting_or_an_error_of_the_driver()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await using LiveContractCluster seed = LiveContractCluster.Open(fixture, driver: KafkaDriverKind.Dekaf);
        string topic = seed.NewTopic("proxy-secret");
        await seed.CreateTopicAsync(topic, 1);
        await seed.ProduceAsync(topic, 0, [LiveRecords.At(0, "k", "v")]);

        await using Socks5Relay relay = new(ProxyUser, ProxyPassword);
        ProxyConfig proxy = ProxyWithUserInfo(relay);

        StringBuilder seen = new();

        // A proxy that is down: the read fails, and every error, note and log line it writes is collected.
        relay.Pause();

        await using (LiveScanEngine down = EngineOf(proxy, proxy))
        {
            KafkaScanPlan unreachable = await down.PlanAsync(LiveScanEngine.Request([topic]), Token);

            unreachable.Ranges.Should().BeEmpty();
            Collect(seen, down, unreachable, result: null);
        }

        relay.Resume();

        // A proxy that is up: the read succeeds, and the same is collected, with the cluster's settings as the page shows them.
        await using LiveScanEngine engine = EngineOf(proxy, proxy);
        (KafkaScanPlan plan, KafkaScanResult result, IReadOnlyList<KafkaMatch> matches) = await engine.RunAsync(LiveScanEngine.Request([topic]), Token);

        result.StopReason.Should().Be(KafkaScanStopReason.Completed);
        matches.Should().ContainSingle();
        Collect(seen, engine, plan, result);

        KafkaClusterSettingsView view = engine.Provider.GetRequiredService<IKafkaClusterSettingsReader>().Read(engine.Provider.GetRequiredService<KafkaClusterRegistry>().Get(EngineHarness.ClusterKey));

        foreach (KafkaSettingRow row in view.Host)
        {
            seen.AppendLine(row.Key + " " + row.Shown);
        }

        foreach (KafkaSettingOverride setting in view.Overrides)
        {
            seen.AppendLine(setting.Key + " " + setting.EngineValue + " " + setting.Why);
        }

        string everything = seen.ToString();

        everything.Should().NotBeEmpty("something was collected");
        everything.Should().NotContain(ProxyPassword, "the proxy's password is the callback's secret, in a URI as anywhere");
        everything.Should().NotContain(ProxyUser, "so is the user info");
        everything.Should().NotContain(ProxyUser + ":" + ProxyPassword);
    }

    private static void Collect(StringBuilder seen, LiveScanEngine engine, KafkaScanPlan plan, KafkaScanResult? result)
    {
        foreach (CapturedLogEntry entry in engine.Logs.Entries)
        {
            seen.AppendLine(entry.Message);
        }

        foreach (DataStudio.Kafka.Core.Windows.WindowNote note in plan.Notes)
        {
            seen.AppendLine(note.Text);
        }

        foreach (DataStudio.Kafka.Core.Windows.WindowNote note in result?.Notes ?? [])
        {
            seen.AppendLine(note.Text);
        }
    }
}
