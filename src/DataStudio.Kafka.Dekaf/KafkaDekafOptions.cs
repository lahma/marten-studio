using System.Security.Cryptography.X509Certificates;

namespace DataStudio.Kafka;

/// <summary>
/// What the Dekaf driver of the Kafka engine takes beyond the engine's own options (AGENTS.md D36): <c>kafka.UseDekaf(o =&gt; ...)</c>. It has no public setting today. It exists so
/// that the call can take one later without a change to its signature. The authentication (a client certificate, OAuth bearer, AWS MSK IAM or GSSAPI) is per cluster, on
/// <c>AddCluster(key, connection, KafkaDekafAuthentication)</c>.
/// </summary>
public sealed class KafkaDekafOptions
{
    /// <summary>
    /// The certificates a TLS connection trusts <b>in addition to</b> the system's roots (Dekaf accepts a certificate the system trusts, and builds this chain only when the system's validation reports a chain error), applied to every client the driver builds (the admin client, the fresh-metadata pool and each scan consumer): <b>internal on purpose</b>
    /// (310-E, #109 10), reached only by the live suite's test project through <c>InternalsVisibleTo</c>, which generates its own CA for a broker's TLS listener. It is not public API and no configuration
    /// reaches it: a host's trust is Dekaf's default, the system's, until a reviewed option says otherwise (<c>PublicApiTest_DataStudioKafkaDekaf</c> and <c>DekafTrustSeamTests</c>).
    /// </summary>
    internal X509Certificate2Collection? TrustedRoots { get; set; }
}
