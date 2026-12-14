using Dekaf.Diagnostics;
using Dekaf.Errors;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// The client-state listener of a client whose cluster carries a builder callback (D37). Dekaf calls a listener on a background task for every change of a client's broker connectivity and for its first fatal error;
/// a host's listener, shared with its own Wolverine clients, would run the host's code on the studio's clients, and the studio's clients come and go with every scan. The driver sets this one last on both
/// builders (<c>WithClientStateListener</c> replaces the listener, and Dekaf's own builder takes none that is null), so no listener of the host's is ever run. It does nothing.
/// </summary>
internal sealed class DekafNoClientState : IClientStateListener
{
    /// <summary>The one instance.</summary>
    public static readonly IClientStateListener Instance = new DekafNoClientState();

    private DekafNoClientState()
    {
    }

    /// <inheritdoc />
    public void OnBrokerStateChanged(BrokerStateChange change)
    {
    }

    /// <inheritdoc />
    public void OnConnectivityChanged(ClientConnectivityChange change)
    {
    }

    /// <inheritdoc />
    public void OnFatalError(KafkaException exception)
    {
    }
}
