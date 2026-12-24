using System.Net;

using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Services.Health.Checks;

/// <summary>
/// F13: the studio's own connection crosses the network unencrypted. It is made from the application's connection string, so the application's connections cross
/// the same way. Firebird says whether a wire is encrypted from 4.0.
/// </summary>
[FirebirdHealthCheck("F13", HealthCostTier.Catalog, "The connection is not encrypted", Reads = HealthCheckAttributeBase.ReadsActivity)]
internal sealed class WireEncryptionCheck : FirebirdHealthCheck<FirebirdActivitySnapshot>
{
    /// <inheritdoc />
    public override async Task<FirebirdActivitySnapshot> GatherAsync(FirebirdHealthContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        FirebirdActivitySnapshot snapshot = await context.ActivityAsync().ConfigureAwait(false);

        // The embedded engine: the server names no protocol, for there is no network to encrypt.
        if (snapshot.OwnWire is { Protocol: null })
        {
            throw new HealthCheckNotApplicableException(FirebirdWords.HealthNoWire);
        }

        return snapshot.OwnWire is { Encrypted: null }
            ? throw new HealthCheckNotApplicableException(FirebirdWords.HealthEncryptionNotSaid)
            : snapshot;
    }

    /// <inheritdoc />
    public override HealthVerdict Evaluate(FirebirdActivitySnapshot facts, FirebirdHealthEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (facts.OwnWire is not { Encrypted: false, Protocol: { } protocol } wire
            || !protocol.StartsWith("TCP", StringComparison.OrdinalIgnoreCase)
            || IsLoopback(wire.Address))
        {
            return new HealthVerdict([], null);
        }

        List<HealthEvidence> evidence = [new("Protocol", protocol), new("Wire encryption", "off")];

        if (wire.Address is { Length: > 0 } address)
        {
            evidence.Add(new HealthEvidence("Address the server sees", address, HealthGate.Activity));
        }

        return HealthVerdict.Of(new HealthFinding
        {
            Code = "F13",
            Severity = HealthSeverity.Warning,
            Title = "The connection to the database is not encrypted",
            WhyItMatters =
                "Statements, their values and every row cross the network as they are, for anything on the way to read and change.",
            Evidence = evidence,
            Remedy = HealthRemedy.ForServerSetting(
                "WireCrypt = Required",
                "In firebird.conf; restart the server for it to take effect. It holds for every client: the server then refuses one that does not encrypt, and one "
                + "that logs in with Legacy_Auth cannot, so it is refused. Remove \"wire crypt=disabled\" from the application's connection string first."),
            Reference = FirebirdReferences.WireCrypt,
        });
    }

    /// <summary>Whether the server sees the address as the machine itself; an address is written alone or with a port after a slash.</summary>
    /// <param name="address">The address.</param>
    internal static bool IsLoopback(string? address)
    {
        if (address is null)
        {
            return false;
        }

        int slash = address.IndexOf('/', StringComparison.Ordinal);
        string host = slash < 0 ? address : address[..slash];

        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out IPAddress? parsed) && IPAddress.IsLoopback(parsed));
    }
}
