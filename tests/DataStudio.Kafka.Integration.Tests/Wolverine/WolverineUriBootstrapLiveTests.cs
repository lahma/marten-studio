using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

using DataStudio.Marten.Tests.Support;

using JasperFx.CodeGeneration;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Wolverine;
using Wolverine.Kafka;

namespace DataStudio.Kafka.Integration.Tests.Wolverine;

/// <summary>
/// #146 on Kafka 4.4: a Wolverine 7 application whose bootstrap servers are a URI (<c>plaintext://host:port/</c>, what Testcontainers' <c>GetBootstrapAddress()</c> returns), read by the studio's Dekaf driver. Dekaf normalizes
/// every entry to <c>host:port</c> when it builds a client, so the driver does the same once and every client it builds, and the callback check, see one text. The cluster is listed with a consumer and an admin callback that
/// do nothing, the group of the application's listener shows its member through <see cref="IKafkaDiagnostics" /> (the second symptom of #146: every group read with no member, and event 9654 logged), and nothing is logged
/// as unreachable. The Confluent driver is asked the same metadata and group read with the same address, to say whether librdkafka accepts the form: it does, with the scheme the listener speaks. With <c>plaintext://</c> against this SASL listener it answered <c>Local_Transport</c> (measured): librdkafka refuses an entry whose scheme is not the connection's <c>security.protocol</c> (<c>rd_kafka_broker_name_parse</c>, "Enforce protocol"), logs a warning and adds no broker. That is the address's own mismatch and is not tested.
/// </summary>
[Collection(KafkaCollections.V4)]
public sealed class WolverineUriBootstrapLiveTests(Kafka4Fixture broker)
{
    private const int UnreachableEvent = 9654;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [KafkaFact]
    public Task A_uri_form_address_with_no_callback_is_listed_and_its_group_member_is_read_by_the_dekaf_driver() =>
        RunAsync("plaintext://", KafkaDriverKind.Dekaf, callbacks: false);

    [KafkaFact]
    public Task A_uri_form_address_with_callbacks_that_do_nothing_is_listed_and_its_group_member_is_read_by_the_dekaf_driver() =>
        RunAsync("plaintext://", KafkaDriverKind.Dekaf, callbacks: true);

    [KafkaFact]
    public Task An_uppercase_scheme_is_listed_and_its_group_member_is_read_by_the_dekaf_driver() =>
        RunAsync("SASL_PLAINTEXT://", KafkaDriverKind.Dekaf, callbacks: true);

    [KafkaFact]
    public Task The_confluent_driver_reads_the_same_uri_form_address_when_its_scheme_is_the_listeners_security_protocol() =>
        RunAsync("sasl_plaintext://", KafkaDriverKind.Confluent, callbacks: false);

    private async Task RunAsync(string scheme, KafkaDriverKind driver, bool callbacks)
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        string uri = scheme + broker.Bootstrap + "/";
        string service = "wolv-uri-" + broker.RunId + "-" + Guid.NewGuid().ToString("N")[..6];

        await using LiveContractCluster admin = LiveContractCluster.Open(broker);
        string listen = admin.NewTopic("wolvuri");
        await admin.CreateTopicAsync(listen, 1);

        CapturingLoggerProvider logs = new();
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        builder.Logging.AddProvider(logs);
        builder.Services.AddWolverine(options =>
        {
            options.ServiceName = service;

            KafkaTransportExpression kafka = options.UseKafka(uri).ConfigureClient(client =>
            {
                client.BootstrapServers = uri;
                client.SaslMechanism = global::Dekaf.Security.Sasl.SaslMechanism.Plain;
                client.SaslUsername = "admin";
                client.SaslPassword = KafkaFixture.Password("admin");
            });

            if (callbacks)
            {
                _ = kafka.ConfigureConsumerBuilders(static _ => { }).ConfigureAdminClientBuilders(static _ => { });
            }

            options.ListenToKafkaTopic(listen);
            options.Durability.Mode = DurabilityMode.Solo;
            options.Discovery.DisableConventionalDiscovery();
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
        });
        builder.Services.AddDataStudio().AddKafka(kafka =>
        {
            _ = driver == KafkaDriverKind.Dekaf ? kafka.UseDekaf() : kafka.UseConfluent();
            kafka.UseWolverineKafka();
        });

        await using WebApplication app = builder.Build();
        await app.StartAsync(Token);

        try
        {
            KafkaClusterRegistry registry = app.Services.GetRequiredService<KafkaClusterRegistry>();

            registry.Notes.Should().BeEmpty("the cluster is listed, whatever the form of its address: " + string.Join(" | ", registry.Notes));

            KafkaClusterDefinition cluster = registry.Get("wolverine");
            cluster.Descriptor(listen).Discovered!.ConsumerGroup.Should().Be(service);

            IKafkaDiagnostics diagnostics = app.Services.GetRequiredService<IKafkaDiagnostics>();
            KafkaClusterStatus status = await diagnostics.GetClusterAsync("wolverine", [listen], Token);

            status.Problem.Should().BeNull();
            status.BrokerCount.Should().BeGreaterThan(0);

            KafkaGroupStatus group = await WaitForMemberAsync(diagnostics, service, listen);

            group.Problem.Should().BeNull();
            group.Members.Should().ContainSingle("the one node of the application");

            logs.Entries.Where(static x => x.EventId.Id == UnreachableEvent).Should().BeEmpty("nothing the engine read was unreachable");
        }
        finally
        {
            await app.StopAsync(Token);
        }
    }

    private static async Task<KafkaGroupStatus> WaitForMemberAsync(IKafkaDiagnostics diagnostics, string group, string topic)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));

        using PeriodicTimer poll = new(TimeSpan.FromMilliseconds(500));
        KafkaGroupStatus? last = null;

        try
        {
            do
            {
                last = await diagnostics.GetGroupAsync("wolverine", group, [topic], deadline.Token);

                if (last.Members.Count > 0)
                {
                    return last;
                }
            }
            while (await poll.WaitForNextTickAsync(deadline.Token));
        }
        catch (OperationCanceledException) when (!Token.IsCancellationRequested)
        {
            // The deadline: fall through to the report below.
        }

        throw new TimeoutException("Wolverine's group " + group + " has no member; the last read said: problem " + (last?.Problem?.ToString() ?? "none") + ", members " + (last?.Members.Count ?? -1) + ".");
    }
}
