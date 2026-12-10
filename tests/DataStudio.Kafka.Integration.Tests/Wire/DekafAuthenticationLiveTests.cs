using DataStudio.Kafka.Core.Scanning;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

namespace DataStudio.Kafka.Integration.Tests.Wire;

/// <summary>What both authentication brokers prove the same way: the studio reads as the principal the authentication names, and without the authentication the cluster does not read.</summary>
internal static class DekafAuthenticationProof
{
    private const int Records = 12;

    /// <summary>
    /// Seeds, as <c>admin</c>, a <c>ks.</c> topic with a known number of records and a topic outside <c>ks.</c>; reads the cluster as <c>reader</c> through the Dekaf driver's own authentication: the metadata lists the <c>ks.</c> topic and not the
    /// other (so the principal is <c>reader</c>, not a super user), and a scan of the <c>ks.</c> topic returns every record and ends at the window's end.
    /// </summary>
    /// <param name="fixture">The broker.</param>
    /// <param name="cancellationToken">The test's token.</param>
    public static async Task ReadsAndScansAsReaderAsync(KafkaFixture fixture, CancellationToken cancellationToken)
    {
        await using LiveContractCluster seed = LiveContractCluster.Open(fixture);
        string topic = seed.NewTopic("dekafauth");
        string outside = "other." + fixture.RunId + "." + Guid.NewGuid().ToString("N")[..6];

        await seed.CreateTopicAsync(topic, 3);
        await seed.CreateTopicAsync(outside, 1);

        for (int i = 0; i < Records; i++)
        {
            await seed.ProduceAsync(topic, i % 3, [LiveRecords.At(i, "k-" + i, "v-" + i)]);
        }

        await seed.ProduceAsync(outside, 0, [LiveRecords.At(0, "k", "v")]);

        await using EngineHarness engine = EngineHarness.ForDekaf(fixture.Connection("reader"), authentication: fixture.DekafAuthentication("reader"));

        WireResult<WireMetadata> metadata = await engine.Wire.GetMetadataAsync(cancellationToken);

        metadata.Error.Should().BeNull();
        metadata.Value.Topics.Select(static x => x.Name).Should().Contain(topic).And.NotContain(outside, "the principal is `reader` (the token's sub, the certificate's CN), who may read ks. and nothing else");

        await using LiveScanEngine scan = LiveScanEngine.Create(fixture, "reader", driver: KafkaDriverKind.Dekaf);
        (_, KafkaScanResult result, IReadOnlyList<KafkaMatch> matches) = await scan.RunAsync(LiveScanEngine.Request([topic]), cancellationToken);

        matches.Should().HaveCount(Records);
        result.StopReason.Should().Be(KafkaScanStopReason.Completed);
    }

    /// <summary>The cluster as <paramref name="connection" /> alone describes it does not answer: the metadata is not OK within the request timeout.</summary>
    /// <param name="connection">The connection without the authentication.</param>
    /// <param name="trustedRoots">The roots the Dekaf driver trusts for the broker's certificate, or <see langword="null" />.</param>
    /// <param name="cancellationToken">The test's token.</param>
    public static async Task DoesNotReadWithoutTheAuthenticationAsync(KafkaConnection connection, System.Security.Cryptography.X509Certificates.X509Certificate2Collection? trustedRoots, CancellationToken cancellationToken)
    {
        // Measured on Kafka 4.4.0: neither a PLAIN-less client on the OAuth listener nor a client with the CA and no certificate on the mutual-TLS listener gets an answer before the deadline, so the error's kind is not asserted.
        await using EngineHarness engine = EngineHarness.ForDekaf(
            connection,
            configure: static options => options.RequestTimeout = TimeSpan.FromSeconds(5),
            trustedRoots: trustedRoots);

        WireResult<WireMetadata> metadata = await engine.Wire.GetMetadataAsync(cancellationToken);

        metadata.IsOk.Should().BeFalse();
    }
}

/// <summary>
/// #187 on Kafka 4.4: a cluster declared without Wolverine whose Dekaf clients authenticate with a token from the host's own provider (SASL/OAUTHBEARER, Kafka's unsecured validator: the token's <c>sub</c> is the principal).
/// </summary>
[Collection(KafkaCollections.V4OAuth)]
public sealed class DekafOAuthBearerLiveTests(OAuthKafka4Fixture fixture)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [KafkaFact]
    public async Task The_studio_reads_and_scans_a_cluster_whose_clients_authenticate_with_an_OAuth_token_as_reader()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await DekafAuthenticationProof.ReadsAndScansAsReaderAsync(fixture, Token);

        fixture.ProviderCalls.Should().BeGreaterThan(0, "the clients asked the host's provider for their tokens");
    }

    [KafkaFact]
    public async Task Without_the_authentication_the_cluster_does_not_read()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await DekafAuthenticationProof.DoesNotReadWithoutTheAuthenticationAsync(new KafkaConnection { BootstrapServers = fixture.Bootstrap }, trustedRoots: null, Token);
    }
}

/// <summary>
/// #187 on Kafka 4.4: a cluster declared without Wolverine whose Dekaf clients authenticate with a client certificate (a listener that requires one: the certificate's common name is the principal). The certificate is a PKCS#12
/// round trip, the form that works on Windows.
/// </summary>
[Collection(KafkaCollections.V4MutualTls)]
public sealed class DekafClientCertificateLiveTests(MutualTlsKafka4Fixture fixture)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [KafkaFact]
    public async Task The_studio_reads_and_scans_a_cluster_whose_clients_present_a_client_certificate_as_reader()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        await DekafAuthenticationProof.ReadsAndScansAsReaderAsync(fixture, Token);
    }

    [KafkaFact]
    public async Task Without_the_authentication_the_cluster_does_not_read()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        DockerAvailability.ThrowIfMissingOnContinuousIntegration();

        // The CA alone, through the live suite's internal trust seam: the broker's certificate is trusted, and no client certificate is offered.
        await DekafAuthenticationProof.DoesNotReadWithoutTheAuthenticationAsync(fixture.Connection("reader"), fixture.DekafTrust, Token);
    }
}
