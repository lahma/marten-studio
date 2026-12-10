using Dekaf.Admin;
using Dekaf.Security;
using Dekaf.Security.Sasl;

using DataStudio.Kafka.Core.Clusters;

using DekafConsumerBuilder = Dekaf.ConsumerBuilder<string, byte[]>;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// The authentication a host gave to the Dekaf driver's <c>AddCluster</c> (<see cref="KafkaDekafAuthentication" />), as a snapshot of its five references taken once. It reaches the builders as each side's
/// <c>ClientCallback</c>, so it runs on the one path every cluster is built on (the neutral connection, then this, then the driver's overrides) and behind the same read-only check (D37); it is five values applied with
/// Dekaf's <c>UseTls(TlsConfig)</c>, <c>WithOAuthBearer</c>, <c>WithAwsMskIam</c> and <c>WithGssapi</c> and nothing else, and runs no host builder delegate (hard rule 17).
/// </summary>
internal sealed class DekafAuthentication
{
    private readonly TlsConfig? tls;
    private readonly OAuthBearerConfig? oAuthBearer;
    private readonly Func<CancellationToken, ValueTask<OAuthBearerToken>>? tokenProvider;
    private readonly AwsMskIamConfig? awsMskIam;
    private readonly GssapiConfig? gssapi;

    private DekafAuthentication(KafkaDekafAuthentication authentication, string? mechanism)
    {
        tls = authentication.Tls;
        oAuthBearer = authentication.OAuthBearer;
        tokenProvider = authentication.OAuthBearerTokenProvider;
        awsMskIam = authentication.AwsMskIam;
        gssapi = authentication.Gssapi;
        Mechanism = mechanism;
    }

    /// <summary>Dekaf's <c>SaslMechanism</c> member name of the one mechanism set, or <see langword="null" /> when only TLS is set.</summary>
    public string? Mechanism { get; }

    /// <summary>The authentication whose callback this is, or <see langword="null" /> for any other callback (a cluster source's).</summary>
    /// <param name="callback">A side's builder callback.</param>
    public static DekafAuthentication? Of(Delegate? callback) => callback?.Target as DekafAuthentication;

    /// <summary>Validates the authentication against the connection it is given beside, and takes a snapshot of it.</summary>
    /// <param name="authentication">The host's authentication.</param>
    /// <param name="connection">The host's connection.</param>
    /// <exception cref="ArgumentException">The authentication sets nothing, two mechanisms, a mechanism beside the connection's own, or a keytab.</exception>
    public static DekafAuthentication Take(KafkaDekafAuthentication authentication, KafkaConnection connection)
    {
        ArgumentNullException.ThrowIfNull(authentication);
        ArgumentNullException.ThrowIfNull(connection);

        if (authentication.Tls is null && authentication.OAuthBearer is null && authentication.OAuthBearerTokenProvider is null && authentication.AwsMskIam is null && authentication.Gssapi is null)
        {
            throw new ArgumentException(KafkaDekafText.AuthenticationEmpty, nameof(authentication));
        }

        List<(string Name, string Mechanism)> mechanisms = [];

        if (authentication.OAuthBearer is not null)
        {
            mechanisms.Add((nameof(KafkaDekafAuthentication.OAuthBearer), SaslMechanism.OAuthBearer.ToString()));
        }

        if (authentication.OAuthBearerTokenProvider is not null)
        {
            mechanisms.Add((nameof(KafkaDekafAuthentication.OAuthBearerTokenProvider), SaslMechanism.OAuthBearer.ToString()));
        }

        if (authentication.AwsMskIam is not null)
        {
            mechanisms.Add((nameof(KafkaDekafAuthentication.AwsMskIam), SaslMechanism.AwsMskIam.ToString()));
        }

        if (authentication.Gssapi is not null)
        {
            mechanisms.Add((nameof(KafkaDekafAuthentication.Gssapi), SaslMechanism.Gssapi.ToString()));
        }

        if (mechanisms.Count > 1)
        {
            throw new ArgumentException(KafkaDekafText.AuthenticationTwoWays(mechanisms[0].Name, mechanisms[1].Name), nameof(authentication));
        }

        if (mechanisms.Count == 1 && connection.SaslMechanism != KafkaSaslMechanism.None)
        {
            throw new ArgumentException(KafkaDekafText.AuthenticationBesideConnectionSasl(connection.SaslMechanism.ToString(), mechanisms[0].Name), nameof(connection));
        }

        if (authentication.Gssapi?.KeytabPath is not null)
        {
            throw new ArgumentException(KafkaDekafText.GssapiKeytabRefused, nameof(authentication));
        }

        return new DekafAuthentication(authentication, mechanisms.Count == 1 ? mechanisms[0].Mechanism : null);
    }

    /// <summary>Applies the authentication to an admin client's builder.</summary>
    /// <param name="builder">The builder.</param>
    public void Apply(AdminClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (tls is not null)
        {
            builder.UseTls(tls);
        }

        if (oAuthBearer is not null)
        {
            builder.WithOAuthBearer(oAuthBearer);
        }
        else if (tokenProvider is not null)
        {
            builder.WithOAuthBearer(tokenProvider);
        }
        else if (awsMskIam is not null)
        {
            builder.WithAwsMskIam(awsMskIam);
        }
        else if (gssapi is not null)
        {
            builder.WithGssapi(gssapi);
        }
    }

    /// <summary>Applies the authentication to a scan consumer's builder.</summary>
    /// <param name="builder">The builder.</param>
    public void Apply(DekafConsumerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (tls is not null)
        {
            builder.UseTls(tls);
        }

        if (oAuthBearer is not null)
        {
            builder.WithOAuthBearer(oAuthBearer);
        }
        else if (tokenProvider is not null)
        {
            builder.WithOAuthBearer(tokenProvider);
        }
        else if (awsMskIam is not null)
        {
            builder.WithAwsMskIam(awsMskIam);
        }
        else if (gssapi is not null)
        {
            builder.WithGssapi(gssapi);
        }
    }

    /// <summary>The cluster's neutral connection: the host's own, with TLS on when the authentication has a TLS configuration, the mechanism named, and this authentication as each side's callback.</summary>
    /// <param name="connection">The host's connection.</param>
    public KafkaNeutralConnection Connection(KafkaConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        KafkaNeutralEndpoint side = KafkaNeutralEndpoint.From(connection) with { UseTls = connection.UseTls || tls is not null, MechanismInCallbacks = Mechanism };

        return new KafkaNeutralConnection(
            side with { ClientCallback = new Action<DekafConsumerBuilder>(Apply) },
            side with { ClientCallback = new Action<AdminClientBuilder>(Apply) });
    }
}
