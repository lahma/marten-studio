using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;
using DataStudio.Marten.Tests.Support;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Kafka.Tests.Services;

/// <summary>
/// Packet 960-H, D35: a cluster or capability policy that cannot answer has allowed nothing. A question about one cluster, topic or capability is
/// "not authorized" - logged as 9612 once per window per cluster and kind of failure, naming no topic, tenant, user or capability - while a listing
/// keeps raising to its caller, which shows its neutral failure sentence and lists nothing. A cancellation is not a failure.
/// </summary>
public class KafkaAuthorizationPolicyFailureTests
{
    private const string Secret = "SENTINEL-kafka-handler-secret-91c2";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cluster_policy_handler_that_throws_is_a_refusal_logged_once_as_9612()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics");
        harness.Authorization.AllowKafka(static _ => throw new InvalidOperationException(Secret));
        Rig rig = new(harness);

        (await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, "orders.v1", null, Ct)).Should().BeFalse();

        CapturedLogEntry entry = rig.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9612).Which;
        entry.Level.Should().Be(LogLevel.Warning);
        entry.Message.Should().Contain("cluster policy").And.Contain("Kafka cluster primary");
        entry.Message.Should().NotContain("orders.v1", "a topic name is not in the line").And.NotContain(Secret, "the exception is attached, never worded");
    }

    [Fact]
    public async Task A_capability_policy_handler_that_throws_is_a_refusal_and_says_it_was_the_capability_policy()
    {
        using KafkaHarness harness = new(static o =>
        {
            o.ClusterAuthorizationPolicy = "kafka-topics";
            o.CapabilityAuthorizationPolicy = "kafka-search";
        });
        harness.Authorization.AllowKafka(static r => r.Capability is null ? true : throw new InvalidOperationException(Secret));
        Rig rig = new(harness);

        (await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, "orders.v1", KafkaCapability.SearchRecords, Ct)).Should().BeFalse();

        rig.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9612).Which.Message
            .Should().Contain("capability policy").And.NotContain("SearchRecords");
    }

    [Fact]
    public async Task The_same_cause_on_a_cluster_is_Debug_after_the_first_and_another_cause_or_cluster_is_a_Warning()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics", KafkaHarness.Primary, KafkaHarness.Secondary);
        Exception failure = new InvalidOperationException(Secret);
        harness.Authorization.AllowKafka(_ => throw failure);
        Rig rig = new(harness);

        await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, null, null, Ct);
        await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, "orders.v1", null, Ct);
        await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Secondary, null, null, Ct);

        failure = new TimeoutException(Secret);
        await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, null, null, Ct);

        rig.Logs.Entries.Where(static x => x.EventId.Id == 9612).Select(static x => x.Level)
            .Should().Equal([LogLevel.Warning, LogLevel.Debug, LogLevel.Warning, LogLevel.Warning]);
    }

    [Fact]
    public async Task An_authentication_state_provider_that_throws_is_a_refusal_too()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics");
        Rig rig = new(harness, new ThrowingProvider());

        (await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, null, null, Ct)).Should().BeFalse();

        rig.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9612);
        harness.Authorization.KafkaCalls.Should().BeEmpty("no policy could be asked without a visitor");
    }

    [Fact]
    public async Task A_cancellation_is_not_a_failure_and_propagates()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics");
        harness.Authorization.AllowKafka(static _ => throw new OperationCanceledException());
        Rig rig = new(harness);

        Func<Task> ask = async () => await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, null, null, Ct);

        await ask.Should().ThrowAsync<OperationCanceledException>();
        rig.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9612);
    }

    [Fact]
    public async Task A_listing_still_raises_to_its_caller_and_lists_nothing()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics");
        harness.Authorization.AllowKafka(static _ => throw new InvalidOperationException(Secret));
        Rig rig = new(harness);

        Func<Task> topics = async () => await rig.Authorization.FilterTopicsAsync(KafkaHarness.Primary, ["orders.v1"], null, null, Ct);
        Func<Task> clusters = async () => await rig.Authorization.FilterClustersAsync([KafkaHarness.Primary], null, Ct);

        await topics.Should().ThrowAsync<InvalidOperationException>();
        await clusters.Should().ThrowAsync<InvalidOperationException>();
        rig.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9612, "a listing's failure is its caller's to word");
    }

    [Fact]
    public async Task A_whole_request_naming_topics_is_refused_when_a_handler_throws_for_one()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics");
        harness.Authorization.AllowKafka(static r => r.Topic == "payments.v1" ? throw new InvalidOperationException(Secret) : true);
        Rig rig = new(harness);

        (await rig.Authorization.AreAllAuthorizedAsync(KafkaHarness.Primary, ["orders.v1", "payments.v1"], KafkaCapability.SearchRecords, Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task With_no_policy_nothing_is_asked_and_everything_passes()
    {
        using KafkaHarness harness = new();
        harness.Authorization.AllowKafka(static _ => throw new InvalidOperationException(Secret));
        Rig rig = new(harness);

        (await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, "orders.v1", KafkaCapability.SearchRecords, Ct)).Should().BeTrue();
        harness.Authorization.KafkaCalls.Should().BeEmpty();
    }

    /// <summary>The authorization service over the harness's options, policies and visitor, on a log and a window of the test's own.</summary>
    private sealed class Rig
    {
        public Rig(KafkaHarness harness, Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider? visitor = null)
        {
            Authorization = new KafkaAuthorization(
                Options.Create(harness.Options),
                harness.Authorization,
                visitor ?? harness.Visitor,
                Logs.CreateFactory().CreateLogger<KafkaAuthorization>(),
                new KafkaLogOnce(TimeProvider.System));
        }

        public KafkaAuthorization Authorization { get; }

        public CapturingLoggerProvider Logs { get; } = new();
    }

    private sealed class ThrowingProvider : Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider
    {
        public override Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState> GetAuthenticationStateAsync() =>
            throw new InvalidOperationException(Secret);
    }
}
