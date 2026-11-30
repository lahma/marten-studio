using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace DataStudio.Kafka.Integration.Tests.Support;

/// <summary>
/// A certificate authority and a broker certificate it signed, generated in the test process with <see cref="CertificateRequest" /> (310-E, #109 10: no package, no file kept): the CA's public certificate is what the
/// clients trust, and the broker's private key and chain are one PEM file for the broker's PEM keystore.
/// </summary>
internal sealed class TlsTestCertificates : IDisposable
{
    private readonly X509Certificate2 ca;
    private readonly string caFile;

    private readonly X509Certificate2Collection roots;

    private TlsTestCertificates(X509Certificate2 ca, byte[] brokerKeystore, string caFile)
    {
        this.ca = ca;
        roots = [X509CertificateLoader.LoadCertificate(ca.RawData)];
        BrokerKeystore = brokerKeystore;
        this.caFile = caFile;
    }

    /// <summary>The broker's private key (PKCS#8), its certificate and the CA's, as the PEM file the broker's keystore reads.</summary>
    public byte[] BrokerKeystore { get; }

    /// <summary>The CA's certificate as a file: librdkafka's <c>ssl.ca.location</c>.</summary>
    public string CaFile => caFile;

    /// <summary>The CA's public certificate alone, for a client that takes certificates and not a file (the Dekaf driver's internal seam): made once, and disposed with these certificates.</summary>
    public X509Certificate2Collection Roots => roots;

    /// <summary>Makes a CA and a broker certificate that names the given hosts.</summary>
    /// <param name="hosts">The host names and addresses the broker is reached by: each is a subject alternative name.</param>
    public static TlsTestCertificates Create(IEnumerable<string> hosts)
    {
        DateTimeOffset notBefore = DateTimeOffset.UtcNow.AddDays(-1);
        DateTimeOffset notAfter = DateTimeOffset.UtcNow.AddDays(30);

        using RSA caKey = RSA.Create(2048);
        CertificateRequest caRequest = new("CN=Data Studio live test CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));
        caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        caRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(caRequest.PublicKey, critical: false));
        X509Certificate2 caCertificate = caRequest.CreateSelfSigned(notBefore, notAfter);

        using RSA brokerKey = RSA.Create(2048);
        CertificateRequest brokerRequest = new("CN=broker", brokerKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        SubjectAlternativeNameBuilder names = new();

        foreach (string host in hosts.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (IPAddress.TryParse(host, out IPAddress? address))
            {
                names.AddIpAddress(address);
            }
            else
            {
                names.AddDnsName(host);
            }
        }

        brokerRequest.CertificateExtensions.Add(names.Build());
        brokerRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: false, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));
        brokerRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));
        brokerRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        brokerRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(brokerRequest.PublicKey, critical: false));

        byte[] serial = new byte[8];
        RandomNumberGenerator.Fill(serial);
        serial[0] &= 0x7F;
        using X509Certificate2 brokerCertificate = brokerRequest.Create(caCertificate, notBefore, notAfter, serial);

        StringBuilder keystore = new();
        keystore.Append(brokerKey.ExportPkcs8PrivateKeyPem()).Append('\n');
        keystore.Append(brokerCertificate.ExportCertificatePem()).Append('\n');
        keystore.Append(caCertificate.ExportCertificatePem()).Append('\n');

        string caFile = Path.Combine(Path.GetTempPath(), "data-studio-live-ca-" + Guid.NewGuid().ToString("N") + ".pem");
        File.WriteAllText(caFile, caCertificate.ExportCertificatePem() + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        return new TlsTestCertificates(caCertificate, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(keystore.ToString()), caFile);
    }

    /// <summary>Deletes the CA's file and releases its certificate.</summary>
    public void Dispose()
    {
        foreach (X509Certificate2 root in roots)
        {
            root.Dispose();
        }

        ca.Dispose();

        try
        {
            File.Delete(caFile);
        }
        catch (IOException)
        {
            // A file the OS still holds goes with the temp folder.
        }
    }
}
