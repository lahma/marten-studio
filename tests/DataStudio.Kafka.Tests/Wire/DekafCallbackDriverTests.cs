using Dekaf.Admin;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Drivers;
using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf;
using DataStudio.Kafka.Dekaf.Wire;

using Microsoft.Extensions.Logging.Abstractions;

using DekafBuilder = Dekaf.ConsumerBuilder<string, byte[]>;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// 360-C on the Dekaf driver's seams: <c>Validate</c> lists a cluster whose callback is allowed and says, in kinds only, why it did not list one whose callback was refused; a mechanism only a callback completes is
/// accepted with a callback and refused without; a refused scan consumer ends the scan with the engine's failure reason before anything connects; a refused admin read is <c>Unavailable</c> with the refusal as its code.
/// </summary>
public class DekafCallbackDriverTests
{
    private static KafkaNeutralEndpoint Side(Delegate? callback, string? mechanism = null) =>
        new("127.0.0.1:1", "host") { ClientCallback = callback, MechanismInCallbacks = mechanism };

    private static List<string> Validate(KafkaNeutralEndpoint consumer, KafkaNeutralEndpoint? admin = null)
    {
        List<string> problems = [];

        new DekafDriver().Validate("Cluster 'main'", new KafkaNeutralConnection(consumer, admin ?? consumer), problems);
        return problems;
    }

    [Fact]
    public void A_cluster_whose_callback_is_allowed_is_listed_and_the_callback_ran()
    {
        int consumerRuns = 0;
        int adminRuns = 0;

        List<string> problems = Validate(
            Side(new Action<DekafBuilder>(b =>
            {
                consumerRuns++;
                b.WithSaslScramSha256("u", "p");
            })),
            Side(new Action<AdminClientBuilder>(b =>
            {
                adminRuns++;
                b.WithSaslScramSha256("u", "p");
            })));

        problems.Should().BeEmpty();
        consumerRuns.Should().Be(1, "the probe runs the callback once; the reference is built with none");
        adminRuns.Should().Be(1);
    }

    [Fact]
    public void A_cluster_with_no_callback_runs_nothing_and_is_listed()
    {
        Validate(Side(callback: null)).Should().BeEmpty();
    }

    [Fact]
    public void A_refused_callback_leaves_the_cluster_unlisted_and_the_sentence_names_a_kind_only()
    {
        List<string> problems = Validate(Side(new Action<DekafBuilder>(static b => b.WithGroupId("secret-group-name"))), Side(callback: null));

        problems.Should().ContainSingle().Which.Should().Be("Cluster 'main': a builder callback of its consumer sets a consumer group id, which Data Studio's read-only clients never carry, so it was not listed.");
        problems[0].Should().NotContain("secret-group-name");
    }

    [Fact]
    public void An_admin_callback_that_names_other_servers_leaves_the_cluster_unlisted()
    {
        List<string> problems = Validate(Side(callback: null), Side(new Action<AdminClientBuilder>(static b => b.WithBootstrapServers("elsewhere:9092"))));

        problems.Should().ContainSingle().Which.Should().Contain("its admin client").And.Contain("connects to other servers than the cluster's options name");
    }

    [Fact]
    public void A_callback_that_throws_is_named_by_its_exception_type_and_never_by_its_message()
    {
        List<string> problems = Validate(Side(new Action<DekafBuilder>(static _ => throw new InvalidOperationException("token=s3cr3t"))), Side(callback: null));

        problems.Should().ContainSingle().Which.Should().Be("Cluster 'main': a builder callback of its consumer threw (InvalidOperationException), so it was not listed.");
    }

    [Fact]
    public void A_callback_of_the_wrong_type_is_a_validation_problem()
    {
        List<string> problems = Validate(Side(new Action<string>(static _ => { })), Side(callback: null));

        problems.Should().ContainSingle().Which.Should().Contain("is not one of the builders the Dekaf driver runs");
    }

    [Fact]
    public void A_mechanism_only_a_callback_completes_is_accepted_with_a_callback_and_refused_without()
    {
        Validate(
            Side(new Action<DekafBuilder>(static _ => { }), "OAuthBearer"),
            Side(new Action<AdminClientBuilder>(static _ => { }), "OAuthBearer")).Should().BeEmpty();

        List<string> problems = Validate(Side(callback: null, mechanism: "OAuthBearer"));

        problems.Should().Contain(static x => x.Contains("authenticates with OAuthBearer, which only a builder callback completes", StringComparison.Ordinal));
    }

    [Fact]
    public void A_scan_consumer_whose_callback_is_refused_ends_the_scan_with_the_failure_reason_and_never_connects()
    {
        DekafConsumerSettings settings = DekafClientSettings.ConsumerProbe(Side(new Action<DekafBuilder>(static b => b.WithGroupId("hostile"))), null);

        Action open = () => new DekafScanReader(settings, "c", new DekafClientLoggers(new KafkaEngineLoggers(NullLoggerFactory.Instance))).Dispose();

        WireError error = open.Should().Throw<WireException>().Which.Error;

        error.Should().BeOfType<WireError.Failed>().Which.Should().Be(new WireError.Failed("CallbackRefusedGroup", IsFatal: true), "the engine's failure stop reason: fatal, never retried");
    }

    [Fact]
    public void A_refused_admin_callback_is_an_unavailable_read_with_the_refusal_as_its_code()
    {
        DekafAdminSettings settings = DekafClientSettings.AdminProbe(Side(new Action<AdminClientBuilder>(static b => b.WithBootstrapServers("elsewhere:9092"))), null);

        Action build = () => _ = new DekafAdminReads(settings, NullLoggerFactory.Instance);
        DekafCallbackRefusedException exception = build.Should().Throw<DekafCallbackRefusedException>().Which;

        DekafErrors.Map(exception, WireCall.Metadata).Should().Be(new WireError.Unavailable("CallbackRefusedOtherServers", Retriable: false));
    }

    [Fact]
    public void The_Confluent_driver_refuses_a_mechanism_only_a_callback_completes_and_ignores_a_callback_beside_plain_or_scram()
    {
        KafkaEngineOptions engine = new();
        engine.UseConfluent();
        IKafkaDriver driver = engine.Driver!;
        List<string> refused = [];
        List<string> ignored = [];

        driver.Validate("Cluster 'main'", new KafkaNeutralConnection(Side(new Action<DekafBuilder>(static _ => { }), "OAuthBearer"), Side(new Action<AdminClientBuilder>(static _ => { }), "OAuthBearer")), refused);
        driver.Validate("Cluster 'main'", new KafkaNeutralConnection(Side(new Action<DekafBuilder>(static _ => throw new InvalidOperationException("never run")))), ignored);

        refused.Should().ContainSingle().Which.Should().Be("Cluster 'main': it authenticates with OAuthBearer, which only a builder callback completes, and the Confluent driver runs none, so it was not listed.");
        ignored.Should().BeEmpty("a callback beside PLAIN or SCRAM is ignored, as it always was, and never run: the cluster is listed");
    }

    [Fact]
    public void Every_refusal_kind_has_a_sentence_that_names_no_value()
    {
        foreach (DekafRefusalKind kind in Enum.GetValues<DekafRefusalKind>())
        {
            string sentence = KafkaDekafText.CallbackRefused("Cluster 'main'", "consumer", kind, kind == DekafRefusalKind.Threw ? "InvalidOperationException" : "SomeSetting", "1.30.0");

            sentence.Should().StartWith("Cluster 'main': ").And.EndWith("was not listed.");
        }
    }

    [Fact]
    public void The_neutral_endpoint_prints_a_callback_as_set_and_never_as_a_value()
    {
        KafkaNeutralEndpoint endpoint = Side(new Action<DekafBuilder>(static _ => { }), "OAuthBearer");

        endpoint.ToString().Should().Contain("ClientCallback = set").And.Contain("MechanismInCallbacks = OAuthBearer").And.NotContain("Action");
    }
}
