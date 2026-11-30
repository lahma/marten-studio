using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Integration.Tests.Support;
using DataStudio.Kafka.Tests.Contract;

namespace DataStudio.Kafka.Integration.Tests.Wire;

/// <summary>
/// The wire contract over SASL/PLAIN on a TLS listener (310-E, #109 10), Kafka 4.4.0: the broker's certificate is signed by a CA this process generated (<c>TlsTestCertificates</c>, <c>CertificateRequest</c> and no
/// package) and the broker reads it as a PEM keystore. The Confluent driver trusts that CA by its native <c>ssl.ca.location</c>; the Dekaf driver by its internal seam (<c>KafkaDekafOptions.TrustedRoots</c>), applied to its admin
/// client, its fresh-metadata pool and its scan consumers, which the whole contract exercises. Plaintext stays as <c>WireContractLiveTests</c> runs it.
/// </summary>
[Collection(KafkaCollections.V4Tls)]
public sealed class WireContractLiveTestsTls4(TlsKafka4Fixture fixture) : WireContractLiveTests(fixture);

/// <summary><see cref="WireContractLiveTestsTls4" /> through the Dekaf driver.</summary>
[Collection(KafkaCollections.V4Tls)]
public sealed class WireContractLiveTestsTlsDekaf4(TlsKafka4Fixture fixture) : WireContractLiveTests(fixture, KafkaDriverKind.Dekaf);

/// <summary>What the TLS broker proves beside the contract: that TLS is what ran, and that the test's trust is the only reason it did.</summary>
[Collection(KafkaCollections.V4Tls)]
public sealed class TlsTrustLiveTests(TlsKafka4Fixture fixture)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_dekaf_driver_without_the_test_CA_refuses_the_brokers_certificate()
    {
        // The internal seam is what makes the contract above pass, not a switched-off validation: the same connection without it is refused, as a value, and no read succeeds.
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        await using EngineHarness engine = EngineHarness.ForDekaf(
            fixture.Connection("admin"),
            configure: static options => options.RequestTimeout = TimeSpan.FromSeconds(5));

        WireResult<WireMetadata> metadata = await engine.Wire.GetMetadataAsync(Token);

        metadata.IsOk.Should().BeFalse("the broker's certificate is signed by a CA the system does not trust");
        metadata.Error.Should().BeOfType<WireError.AuthenticationFailed>("a certificate the system does not trust is a failed authentication, as measured on Kafka 4.4.0, and not a timeout");
    }

    [Fact]
    public async Task The_dekaf_driver_with_the_test_CA_reads_through_TLS_and_a_plaintext_client_cannot()
    {
        Assert.SkipUnless(DockerAvailability.IsAvailable, DockerAvailability.SkipReason);
        await using EngineHarness engine = EngineHarness.ForDekaf(fixture.Connection("admin"), trustedRoots: fixture.DekafTrust);

        WireResult<WireMetadata> metadata = await engine.Wire.GetMetadataAsync(Token);

        metadata.Error.Should().BeNull();
        metadata.Value.Brokers.Should().NotBeEmpty();

        // The same listener asked in plaintext: a client that does not speak TLS cannot read from it, so the contract above ran over TLS.
        await using EngineHarness plain = EngineHarness.ForDekaf(
            new KafkaConnection { BootstrapServers = fixture.Bootstrap, UseTls = false, SaslMechanism = KafkaSaslMechanism.Plain, SaslUsername = "admin", SaslPassword = KafkaFixture.Password("admin") },
            configure: static options => options.RequestTimeout = TimeSpan.FromSeconds(5));

        (await plain.Wire.GetMetadataAsync(Token)).IsOk.Should().BeFalse();
    }
}
