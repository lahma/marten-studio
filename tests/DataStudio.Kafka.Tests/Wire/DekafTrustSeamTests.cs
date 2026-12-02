using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Wire;
using DataStudio.Kafka.Dekaf.Wire;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// The Dekaf driver trusts a CA of the live suite's own only through an internal seam (310-E, #109 10): <c>KafkaDekafOptions.TrustedRoots</c>, applied to every client the driver builds and never public, never set by
/// configuration. A host's trust stays Dekaf's default, the system's, which these tests prove by what the settings hand Dekaf.
/// </summary>
public class DekafTrustSeamTests
{
    private static readonly Guid ScanId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static KafkaClusterDefinition Definition(bool useTls)
    {
        KafkaEngineOptions options = new();
        options.UseDekaf();
        options.AddCluster("main", new KafkaConnection { BootstrapServers = "broker:9093", UseTls = useTls, SaslMechanism = KafkaSaslMechanism.Plain, SaslUsername = "u", SaslPassword = "p" });
        return new KafkaClusterRegistry(options).Get("main");
    }

    private static X509Certificate2Collection Roots()
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = new("CN=DataStudio test CA", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));

        return [request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1))];
    }

    /// <summary>The TLS configuration the admin client the driver builds from these settings holds, read from the built client (nothing connects).</summary>
    private static global::Dekaf.Security.TlsConfig? BuiltTlsConfig(DekafAdminSettings settings)
    {
        using DekafAdminReads reads = new(settings, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        return DekafBuilt.AdminOptions(reads.Current).TlsConfig;
    }

    [Fact]
    public void The_seam_is_internal_so_no_host_and_no_configuration_can_reach_it()
    {
        PropertyInfo[] options = typeof(KafkaDekafOptions).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        options.Should().ContainSingle(static x => x.Name == "TrustedRoots");
        options.Single(static x => x.Name == "TrustedRoots").GetMethod!.IsPublic.Should().BeFalse();
        options.Single(static x => x.Name == "TrustedRoots").SetMethod!.IsPublic.Should().BeFalse();
        typeof(KafkaDekafOptions).GetProperties(BindingFlags.Instance | BindingFlags.Public).Should().BeEmpty("a host has nothing to set on the Dekaf driver's options today");
    }

    [Fact]
    public void With_no_roots_every_client_uses_dekafs_default_which_is_the_systems_trust()
    {
        KafkaClusterDefinition tls = Definition(useTls: true);
        DekafAdminSettings admin = DekafClientSettings.Admin(tls, TimeSpan.FromSeconds(10));
        DekafConsumerSettings consumer = DekafClientSettings.Consumer(tls, new WireReaderOptions(ScanId, WireIsolation.ReadCommitted, new KafkaScanLimits()), TimeSpan.FromSeconds(10));

        DekafTrust.ConfigFor(admin.Endpoint, admin.TrustedRoots).Should().BeNull();
        BuiltTlsConfig(admin).Should().BeNull();
        DekafTrust.ConfigFor(consumer.Endpoint, consumer.TrustedRoots).Should().BeNull();
    }

    [Fact]
    public void With_roots_the_admin_client_and_the_scan_consumer_both_trust_them()
    {
        X509Certificate2Collection roots = Roots();
        KafkaClusterDefinition tls = Definition(useTls: true);
        DekafAdminSettings admin = DekafClientSettings.Admin(tls, TimeSpan.FromSeconds(10), roots);
        DekafConsumerSettings consumer = DekafClientSettings.Consumer(tls, new WireReaderOptions(ScanId, WireIsolation.ReadCommitted, new KafkaScanLimits()), TimeSpan.FromSeconds(10), roots);

        BuiltTlsConfig(admin)!.CaCertificateCollection.Should().BeSameAs(roots);
        BuiltTlsConfig(admin)!.ValidateServerCertificate.Should().BeTrue("the roots are added to the system's, they do not switch validation off");
        BuiltTlsConfig(admin)!.ValidateServerCertificateHostName.Should().BeTrue();
        DekafTrust.ConfigFor(consumer.Endpoint, consumer.TrustedRoots)!.CaCertificateCollection.Should().BeSameAs(roots);
    }

    [Fact]
    public void A_connection_without_tls_is_never_given_a_trust()
    {
        KafkaClusterDefinition plain = Definition(useTls: false);

        BuiltTlsConfig(DekafClientSettings.Admin(plain, TimeSpan.FromSeconds(10), Roots())).Should().BeNull();
        DekafTrust.ConfigFor(DekafClientSettings.AdminEndpoint(plain), Roots()).Should().BeNull();
    }
}
