using System.Text;

using Dekaf.Security;
using Dekaf.Security.Sasl;

namespace DataStudio.Kafka;

/// <summary>
/// How the Dekaf driver authenticates the studio's own clients beyond the neutral connection's PLAIN and SCRAM (AGENTS.md D36, D37), for a cluster declared without Wolverine: Dekaf's own settings, given to
/// <c>AddCluster(key, connection, authentication)</c>. Each is a value in a Dekaf type, which the driver applies to its admin client and to each scan consumer with Dekaf's own builder calls and nothing else, after the connection
/// and before the studio's own settings, behind the same read-only check as a Wolverine host's builder callbacks. Set at least one; at most one of <see cref="OAuthBearer" />, <see cref="OAuthBearerTokenProvider" />, <see cref="AwsMskIam" /> and <see cref="Gssapi" />,
/// and none of them beside a SASL mechanism of the connection. Nothing connects at startup.
/// </summary>
public sealed class KafkaDekafAuthentication
{
    /// <summary>
    /// TLS with this configuration (a client certificate, a CA of your own, revocation, protocols); TLS is then on for the cluster whatever <see cref="KafkaConnection.UseTls" /> says.
    /// On Windows the client certificate's key must not be ephemeral: load the certificate from a PFX with <c>X509CertificateLoader.LoadPkcs12</c>, or give <c>ClientCertificatePath</c> and <c>ClientKeyPath</c>.
    /// </summary>
    public TlsConfig? Tls { get; init; }

    /// <summary>SASL/OAUTHBEARER from a token endpoint: Dekaf asks the configuration's endpoint and refreshes the token. Each of the studio's clients asks for its own.</summary>
    public OAuthBearerConfig? OAuthBearer { get; init; }

    /// <summary>
    /// SASL/OAUTHBEARER with tokens from the host's code: called by each of the studio's clients when it connects and before its token expires, possibly concurrently.
    /// </summary>
    public Func<CancellationToken, ValueTask<OAuthBearerToken>>? OAuthBearerTokenProvider { get; init; }

    /// <summary>
    /// AWS MSK IAM: <c>new AwsMskIamConfig()</c> uses the AWS default credential chain and the region of the broker's name. MSK's IAM listener is TLS, so set <see cref="KafkaConnection.UseTls" />.
    /// </summary>
    public AwsMskIamConfig? AwsMskIam { get; init; }

    /// <summary>SASL/GSSAPI (Kerberos) with the process's own credentials: a <c>KeytabPath</c> is refused, because Dekaf would set <c>KRB5_CLIENT_KTNAME</c> for the whole process from it.</summary>
    public GssapiConfig? Gssapi { get; init; }

    /// <summary>Names what is set and never a value: a client secret, a key password or a token can be in them.</summary>
    /// <returns>For example <c>KafkaDekafAuthentication { Tls = set, OAuthBearer = set }</c>.</returns>
    public override string ToString()
    {
        StringBuilder text = new("KafkaDekafAuthentication { ");
        bool any = false;

        Name(text, nameof(Tls), Tls is not null, ref any);
        Name(text, nameof(OAuthBearer), OAuthBearer is not null, ref any);
        Name(text, nameof(OAuthBearerTokenProvider), OAuthBearerTokenProvider is not null, ref any);
        Name(text, nameof(AwsMskIam), AwsMskIam is not null, ref any);
        Name(text, nameof(Gssapi), Gssapi is not null, ref any);

        return text.Append(any ? " }" : "}").ToString();
    }

    private static void Name(StringBuilder text, string name, bool isSet, ref bool any)
    {
        if (!isSet)
        {
            return;
        }

        if (any)
        {
            text.Append(", ");
        }

        text.Append(name).Append(" = set");
        any = true;
    }
}
