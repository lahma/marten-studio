using System.Reflection;

using Dekaf.Admin;
using Dekaf.Networking;
using Dekaf.Security;
using Dekaf.Security.Sasl;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Dekaf.Wire;

using DekafSaslMechanism = Dekaf.Security.Sasl.SaslMechanism;
using DekafClientDnsLookup = Dekaf.Networking.ClientDnsLookup;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// D38 on the Dekaf driver's own metadata connection: one all-topics request serves the calls that wait together and never a call that began after it did not begin before, a failure is
/// shared by the calls that joined it, a call's cancellation ends its wait only, and the connection is made from the admin client's own options without drifting from them.
/// </summary>
public class DekafFreshMetadataTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DekafMetadataView View(string marker) => new([], [], marker, 0);

    /// <summary>A source that sends nothing: each request is a gate the test opens, with its own answer.</summary>
    private sealed class Requests
    {
        private readonly List<TaskCompletionSource<DekafMetadataView>> sent = [];
        private readonly Lock gate = new();

        public int Count
        {
            get
            {
                lock (gate)
                {
                    return sent.Count;
                }
            }
        }

        public Task<DekafMetadataView> Send(CancellationToken token)
        {
            TaskCompletionSource<DekafMetadataView> source = new(TaskCreationOptions.RunContinuationsAsynchronously);
            token.Register(static state => ((TaskCompletionSource<DekafMetadataView>) state!).TrySetCanceled(), source);

            lock (gate)
            {
                sent.Add(source);
            }

            return source.Task;
        }

        /// <summary>Waits until the <paramref name="count" />th request was sent (a condition, not a delay).</summary>
        public async Task SentAsync(int count)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(30);

            while (Count < count)
            {
                end.Should().BeAfter(DateTime.UtcNow, $"request {count} should have been sent");
                await Task.Yield();
            }
        }

        public void Answer(int number, DekafMetadataView view)
        {
            lock (gate)
            {
                sent[number - 1].TrySetResult(view);
            }
        }

        public void Fail(int number, Exception exception)
        {
            lock (gate)
            {
                sent[number - 1].TrySetException(exception);
            }
        }
    }

    private static DekafFreshMetadata Source(Requests requests) => new(requests.Send, TimeSpan.FromSeconds(30));

    [Fact]
    public async Task Calls_that_wait_for_a_running_request_share_exactly_one_further_request_and_none_takes_the_running_ones_answer()
    {
        Requests requests = new();
        using DekafFreshMetadata fresh = Source(requests);

        Task<DekafMetadataView> first = fresh.ReadAsync(Token);
        await requests.SentAsync(1);

        // Seven calls begin while request 1 is in flight: each began after it did, so none may take its answer.
        Task<DekafMetadataView>[] waiting = [.. Enumerable.Range(0, 7).Select(_ => fresh.ReadAsync(Token))];

        requests.Answer(1, View("one"));
        (await first).ClusterId.Should().Be("one");
        await requests.SentAsync(2);
        requests.Answer(2, View("two"));

        foreach (Task<DekafMetadataView> call in waiting)
        {
            (await call).ClusterId.Should().Be("two", "a request that began after the call is the one it takes");
        }

        // Nothing else was sent: seven calls cost one request, not seven.
        await Task.Yield();
        requests.Count.Should().Be(2);
    }

    [Fact]
    public async Task A_call_after_the_requests_ended_starts_a_request_of_its_own()
    {
        Requests requests = new();
        using DekafFreshMetadata fresh = Source(requests);

        Task<DekafMetadataView> first = fresh.ReadAsync(Token);
        await requests.SentAsync(1);
        requests.Answer(1, View("one"));
        (await first).ClusterId.Should().Be("one");

        Task<DekafMetadataView> second = fresh.ReadAsync(Token);
        await requests.SentAsync(2);
        requests.Answer(2, View("two"));

        (await second).ClusterId.Should().Be("two", "the answer of an earlier request is never reused");
        requests.Count.Should().Be(2);
    }

    [Fact]
    public async Task A_failure_is_shared_by_the_calls_that_joined_that_request_and_the_next_call_starts_afresh()
    {
        Requests requests = new();
        using DekafFreshMetadata fresh = Source(requests);

        Task<DekafMetadataView> running = fresh.ReadAsync(Token);
        await requests.SentAsync(1);
        Task<DekafMetadataView> joinedA = fresh.ReadAsync(Token);
        Task<DekafMetadataView> joinedB = fresh.ReadAsync(Token);

        requests.Answer(1, View("one"));
        (await running).ClusterId.Should().Be("one");
        await requests.SentAsync(2);

        InvalidOperationException boom = new("the broker went away");
        requests.Fail(2, boom);

        (await Assert.ThrowsAsync<InvalidOperationException>(() => joinedA)).Should().BeSameAs(boom);
        (await Assert.ThrowsAsync<InvalidOperationException>(() => joinedB)).Should().BeSameAs(boom);

        Task<DekafMetadataView> after = fresh.ReadAsync(Token);
        await requests.SentAsync(3);
        requests.Answer(3, View("three"));

        (await after).ClusterId.Should().Be("three", "a failure is not remembered");
    }

    [Fact]
    public async Task A_calls_own_cancellation_ends_its_wait_and_never_the_request_another_call_waits_for()
    {
        Requests requests = new();
        using DekafFreshMetadata fresh = Source(requests);
        using CancellationTokenSource cancel = new();

        Task<DekafMetadataView> running = fresh.ReadAsync(Token);
        await requests.SentAsync(1);
        Task<DekafMetadataView> impatient = fresh.ReadAsync(cancel.Token);
        Task<DekafMetadataView> patient = fresh.ReadAsync(Token);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);

        requests.Answer(1, View("one"));
        (await running).ClusterId.Should().Be("one");
        await requests.SentAsync(2);
        requests.Answer(2, View("two"));

        (await patient).ClusterId.Should().Be("two");
    }

    // ---- the connection is the admin client's

    /// <summary>
    /// What <see cref="ConnectionOptions" /> holds that Dekaf's <c>AdminClient</c> does not set from its own options either, so that both paths leave it at the default (<c>AdminClient.cs</c> at v1.30.0, lines 72 to 97),
    /// each with the reason. Every authentication setting is mapped since a builder callback can set it (360-C): a connection that lacked a credential provider would hang until its deadline.
    /// </summary>
    private static readonly Dictionary<string, string> LeftAtDefault = new(StringComparer.Ordinal)
    {
        ["SaslReauthenticationConfig"] = "AdminClient sets none either: re-authentication is the pool's own default on both paths",
        ["SendBufferSize"] = "AdminClient sets none either: the socket default on both paths",
        ["ReceiveBufferSize"] = "AdminClient sets none either: the socket default on both paths",
        ["MinimumSegmentSize"] = "AdminClient sets none either: the pipe default on both paths",
        ["MinimumReadSize"] = "AdminClient sets none either: the pipe default on both paths",
    };

    /// <summary>The settable properties of <see cref="ConnectionOptions" /> the driver maps from <see cref="AdminClientOptions" />, with a non-default value to prove each is carried.</summary>
    private static AdminClientOptions NonDefault() => new()
    {
        BootstrapServers = ["broker:9092"],
        UseTls = true,
        TlsConfig = new TlsConfig(),
        RemoteCertificateValidationCallback = static (_, _, _, _) => false,
        ConnectionTimeout = TimeSpan.FromSeconds(11),
        ConnectionTimeoutMax = TimeSpan.FromSeconds(22),
        EnableTcpKeepAlive = false,
        TcpKeepAliveTime = TimeSpan.FromSeconds(33),
        TcpKeepAliveInterval = TimeSpan.FromSeconds(44),
        TcpKeepAliveRetryCount = 5,
        RequestTimeoutMs = 6_000,
        ReconnectBackoffMs = 70,
        ReconnectBackoffMaxMs = 8_000,
        ConnectionsMaxIdleMs = 90_000,
        SaslMechanism = DekafSaslMechanism.ScramSha512,
        SaslUsername = "user",
        SaslPassword = "password",
        SaslCredentialProvider = static _ => default,
        SaslScramTokenAuth = true,
        SaslScramMaxIterations = 5_000,
        GssapiConfig = Instance<GssapiConfig>(),
        OAuthBearerConfig = Instance<OAuthBearerConfig>(),
        OAuthBearerTokenProvider = static _ => default,
        OAuthBearerToken = Instance<OAuthBearerToken>(),
        AwsMskIamConfig = Instance<AwsMskIamConfig>(),
        ClientDnsLookup = DekafClientDnsLookup.ResolveCanonicalBootstrapServersOnly,
    };

    /// <summary>A non-null instance of a configuration class whose constructor a test need not satisfy: only that it is carried is read.</summary>
    private static T Instance<T>()
        where T : class => (T) System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));

    [Fact]
    public void Every_property_of_the_connection_options_is_mapped_from_the_admin_clients_or_left_at_a_default_for_a_reason()
    {
        AdminClientOptions source = NonDefault();
        ConnectionOptions built = DekafFreshMetadata.ConnectionOptionsOf(source);
        ConnectionOptions plain = new();

        PropertyInfo[] settable = [.. typeof(ConnectionOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(static x => x.SetMethod is { IsPublic: true })];
        List<string> unaccounted = [];

        foreach (PropertyInfo property in settable)
        {
            bool carried = !Equals(property.GetValue(built), property.GetValue(plain));

            if (!carried && !LeftAtDefault.ContainsKey(property.Name))
            {
                unaccounted.Add(property.Name);
            }
        }

        unaccounted.Should().BeEmpty(
            "every public setting of Dekaf's ConnectionOptions is either mapped from AdminClientOptions by DekafFreshMetadata.ConnectionOptionsOf or in the list of defaults with its reason. "
            + "A new one means the authentication hook (plan step 3) must extend the mapping, or the fresh-metadata connection would reach the cluster without what the admin client has");

        // And what is listed as left at the default really is: nothing mapped is also listed.
        LeftAtDefault.Keys.Where(name => settable.All(x => x.Name != name)).Should().BeEmpty("a name on the list that Dekaf no longer has is taken off it");
        settable.Where(x => LeftAtDefault.ContainsKey(x.Name) && !Equals(x.GetValue(built), x.GetValue(plain))).Should().BeEmpty("a property that is mapped is not also listed as left at its default");
    }

    [Fact]
    public void The_mapped_values_are_read_back_from_the_admin_clients_options()
    {
        AdminClientOptions source = NonDefault();
        ConnectionOptions built = DekafFreshMetadata.ConnectionOptionsOf(source);

        built.UseTls.Should().BeTrue();
        built.TlsConfig.Should().BeSameAs(source.TlsConfig);
        built.RemoteCertificateValidationCallback.Should().BeSameAs(source.RemoteCertificateValidationCallback);
        built.ConnectionTimeout.Should().Be(TimeSpan.FromSeconds(11));
        built.ConnectionTimeoutMax.Should().Be(TimeSpan.FromSeconds(22));
        built.EnableTcpKeepAlive.Should().BeFalse();
        built.TcpKeepAliveTime.Should().Be(TimeSpan.FromSeconds(33));
        built.TcpKeepAliveInterval.Should().Be(TimeSpan.FromSeconds(44));
        built.TcpKeepAliveRetryCount.Should().Be(5);
        built.RequestTimeout.Should().Be(TimeSpan.FromSeconds(6));
        built.ReconnectBackoff.Should().Be(TimeSpan.FromMilliseconds(70));
        built.ReconnectBackoffMax.Should().Be(TimeSpan.FromSeconds(8));
        built.ConnectionsMaxIdleMs.Should().Be(90_000);
        built.SaslMechanism.Should().Be(DekafSaslMechanism.ScramSha512);
        built.SaslUsername.Should().Be("user");
        built.SaslPassword.Should().Be("password");
        built.SaslCredentialProvider.Should().BeSameAs(source.SaslCredentialProvider);
        built.SaslScramTokenAuth.Should().BeTrue();
        built.SaslScramMaxIterations.Should().Be(5_000);
        built.GssapiConfig.Should().BeSameAs(source.GssapiConfig);
        built.OAuthBearerConfig.Should().BeSameAs(source.OAuthBearerConfig);
        built.OAuthBearerTokenProvider.Should().BeSameAs(source.OAuthBearerTokenProvider);
        built.OAuthBearerToken.Should().BeSameAs(source.OAuthBearerToken);
        built.AwsMskIamConfig.Should().BeSameAs(source.AwsMskIamConfig);
        built.ClientDnsLookup.Should().Be(DekafClientDnsLookup.ResolveCanonicalBootstrapServersOnly);
    }

    [Fact]
    public async Task The_mapping_is_what_the_admin_clients_own_constructor_maps()
    {
        // 310-D3's test, extended by 360-C: the connection options Dekaf's own AdminClient builds its pool with (read from the private `_connectionPool`, test code only) are compared with the driver's mapping property by
        // property, for every setting an admin client maps. A ConnectionOptions property a later Dekaf adds to AdminClient's mapping and this one lacks fails here, naming it.
        AdminClientOptions source = NonDefault();

        await using AdminClient client = new(source, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        object pool = typeof(AdminClient).GetField("_connectionPool", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(client)
            ?? throw new InvalidOperationException("Dekaf's AdminClient has no _connectionPool: the floor moved, so read its source again.");
        ConnectionOptions own = (ConnectionOptions) (pool.GetType().GetProperty("EffectiveConnectionOptions", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(pool)
            ?? throw new InvalidOperationException("Dekaf's ConnectionPool has no EffectiveConnectionOptions: the floor moved, so read its source again."));
        ConnectionOptions ours = DekafFreshMetadata.ConnectionOptionsOf(source);
        ConnectionOptions plain = new();
        List<string> missing = [];

        foreach (PropertyInfo property in typeof(ConnectionOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(static x => x.SetMethod is { IsPublic: true }))
        {
            bool adminMaps = !Equals(property.GetValue(own), property.GetValue(plain));
            bool weMap = !Equals(property.GetValue(ours), property.GetValue(plain));

            if (adminMaps && !weMap)
            {
                missing.Add(property.Name);
            }
        }

        missing.Should().BeEmpty("every ConnectionOptions setting AdminClient's own constructor maps is mapped by DekafFreshMetadata.ConnectionOptionsOf: a fresh connection that lacks one reaches the cluster without what the admin client has");
    }

    [Fact]
    public void The_drivers_own_admin_options_reach_the_fresh_connection()
    {
        KafkaEngineOptions engine = new();
        engine.UseDekaf();
        engine.AddCluster("c", new KafkaConnection { BootstrapServers = "b:9092", UseTls = true, SaslMechanism = KafkaSaslMechanism.Plain, SaslUsername = "u", SaslPassword = "p" });
        DekafAdminSettings settings = DekafClientSettings.Admin(new KafkaClusterRegistry(engine).Get("c"), TimeSpan.FromSeconds(7));

        ConnectionOptions built = DekafFreshMetadata.ConnectionOptionsOf(settings.ToOptions());

        (built.UseTls, built.SaslMechanism, built.SaslUsername, built.SaslPassword, built.RequestTimeout).Should().Be((true, DekafSaslMechanism.Plain, "u", "p", TimeSpan.FromSeconds(7)));
    }
}
