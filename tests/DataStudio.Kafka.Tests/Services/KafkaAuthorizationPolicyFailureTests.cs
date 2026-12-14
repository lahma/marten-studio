using DataStudio.Kafka.Core.Logging;
using DataStudio.Kafka.Services;
using DataStudio.Kafka.Tests.Support;
using DataStudio.Marten.Tests.Support;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataStudio.Kafka.Tests.Services;

/// <summary>
/// Packet 960-H, D35: a cluster or capability policy that cannot answer has allowed nothing. A question about one cluster, topic or capability is
/// "not authorized" - logged as 9612 once per window per cluster and kind of failure, naming no topic, tenant, user or capability - and so is an entry of a
/// listing, which is dropped, the others listed. When the caller's own token is cancelled the question is abandoned and the cancellation propagates,
/// whatever was thrown; when it is not, a handler's own cancellation is a refusal. The name an entry is written under never throws.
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

    /// <summary>When the token is not the caller's, a handler's own cancellation or timeout is a policy that could not answer.</summary>
    [Fact]
    public async Task A_handlers_own_cancellation_while_the_callers_token_is_not_cancelled_is_a_refusal()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics");
        harness.Authorization.AllowKafka(static _ => throw new TaskCanceledException("the handler's own timeout"));
        Rig rig = new(harness);

        (await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, null, null, Ct)).Should().BeFalse();

        rig.Logs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9612);
    }

    /// <summary>When the caller's token is cancelled the question is abandoned, whatever was thrown: not a failure, not a refusal, not a 9612.</summary>
    [Theory]
    [InlineData(typeof(ObjectDisposedException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task A_question_abandoned_by_its_caller_propagates_the_cancellation_whatever_was_thrown(Type thrown)
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics");
        using CancellationTokenSource caller = new();
        harness.Authorization.AllowKafka(_ =>
        {
            caller.Cancel();
            throw (Exception) Activator.CreateInstance(thrown, ["a scoped service of the handler, disposed with the circuit"])!;
        });
        Rig rig = new(harness);

        Func<Task> ask = async () => await rig.Authorization.IsAuthorizedAsync(KafkaHarness.Primary, null, null, caller.Token);

        await ask.Should().ThrowAsync<OperationCanceledException>();
        rig.Logs.Entries.Should().NotContain(static x => x.EventId.Id == 9612);
    }

    /// <summary>A listing's entry whose question throws is not allowed, like a false: dropped, the others listed, 9612 once, nothing of the handler's words.</summary>
    [Fact]
    public async Task A_listing_drops_the_topic_and_the_cluster_whose_question_throws_and_lists_the_others()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics", KafkaHarness.Primary, KafkaHarness.Secondary);
        harness.Authorization.AllowKafka(static r => r.Topic == "payments.v1" || r.Cluster == "secondary" ? throw new InvalidOperationException(Secret) : true);
        Rig rig = new(harness);

        IReadOnlyList<string> topics = await rig.Authorization.FilterTopicsAsync(KafkaHarness.Primary, ["orders.v1", "payments.v1", "audit.v1"], null, null, Ct);
        IReadOnlyList<KafkaClusterEntry> clusters = await rig.Authorization.FilterClustersAsync([KafkaHarness.Primary, KafkaHarness.Secondary], null, Ct);

        topics.Should().Equal("orders.v1", "audit.v1");
        clusters.Should().Equal(KafkaHarness.Primary);
        rig.Logs.Entries.Where(static x => x.EventId.Id == 9612 && x.Level == LogLevel.Warning).Should().HaveCount(2, "once for the primary cluster's topic, once for the secondary cluster");
        rig.Logs.Entries.Should().NotContain(static x => x.Message.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_listing_with_no_visitor_lists_nothing_and_a_whole_request_is_not_all_authorized()
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics");
        Rig rig = new(harness, new ThrowingProvider());

        (await rig.Authorization.FilterTopicsAsync(KafkaHarness.Primary, ["orders.v1"], null, null, Ct)).Should().BeEmpty();
        (await rig.Authorization.FilterClustersAsync([KafkaHarness.Primary], null, Ct)).Should().BeEmpty();
        (await rig.Authorization.AreAllAuthorizedAsync(KafkaHarness.Primary, ["orders.v1"], KafkaCapability.SearchRecords, Ct)).Should().BeFalse();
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

    /// <summary>The name an entry is written under is asked for on the refusal path and never throws, whether the provider fails in the call or in its task.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_name_of_a_visitor_the_provider_cannot_name_is_unknown_and_never_an_exception(bool synchronously)
    {
        using KafkaHarness harness = new(static o => o.ClusterAuthorizationPolicy = "kafka-topics");
        Rig rig = new(harness, new ThrowingProvider(synchronously));

        (await rig.Authorization.UserNameAsync()).Should().Be("(unknown)");
    }

    /// <summary>Through a service: a refusal for a provider that cannot answer is written as 9603, under the name the provider could not give.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refusal_for_a_provider_that_cannot_answer_is_written_as_9603_under_unknown(bool synchronously)
    {
        await using KafkaSearchRig rig = new(
            studio: static o => o.ClusterAuthorizationPolicy = "kafka-topics",
            services: container =>
            {
                container.RemoveAll<AuthenticationStateProvider>();
                container.AddSingleton<AuthenticationStateProvider>(new ThrowingProvider(synchronously));
            },
            traceCircuit: true);

        KafkaCatalogService catalog = rig.Studio.Context.Services.GetRequiredService<KafkaCatalogService>();

        var view = await catalog.GetSettingsAsync(rig.Entry, Ct);

        view.Should().BeNull("a visitor nobody could name has been allowed nothing");
        CapturedLogEntry refused = rig.CircuitLogs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9603).Which;
        refused.Message.Should().Contain("(unknown)");
        rig.CircuitLogs.Entries.Should().ContainSingle(static x => x.EventId.Id == 9612);
    }

    /// <summary>A topic whose question throws is absent from the catalog's listing, the others are listed, and nothing of the handler's words is on it.</summary>
    [Fact]
    public async Task The_catalogs_topic_listing_omits_the_topic_whose_question_throws()
    {
        await using KafkaSearchRig rig = new(traceCircuit: true);
        rig.Cluster.CreateTopic("orders", 1);
        rig.Cluster.CreateTopic("payments", 1);
        rig.Studio.Authorization.AllowKafka(static r => r.Topic == "payments" ? throw new InvalidOperationException(Secret) : true);
        KafkaCatalogService catalog = rig.Studio.Context.Services.GetRequiredService<KafkaCatalogService>();

        KafkaTopicListing? listing = await catalog.ListTopicsAsync(rig.Entry, null, Ct);

        listing.Should().NotBeNull();
        listing!.RefusalText.Should().BeNull();
        listing.Rows.Select(static x => x.Name).Should().Equal("orders");
        System.Text.Json.JsonSerializer.Serialize(listing).Should().NotContain(Secret);
        rig.CircuitLogs.Entries.Where(static x => x.EventId.Id == 9612).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    /// <summary>The authorization service over the harness's options, policies and visitor, on a log and a window of the test's own.</summary>
    private sealed class Rig
    {
        public Rig(KafkaHarness harness, AuthenticationStateProvider? visitor = null)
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

    private sealed class ThrowingProvider(bool synchronously = false) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            synchronously ? throw new InvalidOperationException(Secret) : Task.FromException<AuthenticationState>(new InvalidOperationException(Secret));
    }
}
