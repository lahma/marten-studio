using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>
/// A bootstrap server entry as Dekaf reads it, so that every client the driver builds and the read-only check see one <c>host:port</c> text (#146). Dekaf's own rule is <c>Dekaf.BootstrapServerList.Parse</c> (internal,
/// identical at v1.31.0 and v1.32.1), applied by every builder's <c>WithBootstrapServers</c>: trim; drop a scheme (<c>letter (letter | digit | + | - | . | _)*</c> before <c>://</c>), which is syntax only (TLS and SASL stay
/// with their builder options); trim trailing <c>/</c>; read <c>host:port</c> or <c>[ipv6]:port</c>, the host a DNS name, an IPv4 address or a bracketed IPv6 address and the port 1 to 65535. The type is ported, never reached by reflection,
/// and <c>DekafBootstrapAddressTests</c> holds it to what a built Dekaf client reports at the floor and at the latest Dekaf.
/// </summary>
internal static class DekafServers
{
    /// <summary>Dekaf's normalized text of an entry, or the entry as written when Dekaf's rule cannot read it, so that Dekaf's own builder refuses it with its own <see cref="ArgumentException" />.</summary>
    /// <param name="entry">One entry of a cluster's servers.</param>
    public static string Normalize(string entry) => TryNormalize(entry, out string normalized) ? normalized : entry;

    /// <summary>Normalizes each entry of a comma-separated list, skipping empty entries.</summary>
    /// <param name="servers">The servers as the host wrote them.</param>
    public static IReadOnlyList<string> NormalizeList(string? servers) =>
    [
        .. (servers ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Normalize),
    ];

    /// <summary>
    /// Whether two server lists name the same servers, as sets of normalized entries. DNS names are case-insensitive and Dekaf keeps the case it was given, so the host is compared ignoring ASCII case (a port is digits).
    /// </summary>
    /// <param name="built">What a built client reports.</param>
    /// <param name="cluster">What the cluster's settings name, normalized by <see cref="NormalizeList" />.</param>
    public static bool Same(IReadOnlyList<string> built, IReadOnlyList<string> cluster) =>
        built.Select(static x => AsciiLower(Normalize(x))).ToHashSet(StringComparer.Ordinal).SetEquals(cluster.Select(static x => AsciiLower(Normalize(x))));

    /// <summary>Folds <c>A</c> to <c>Z</c> only: <c>OrdinalIgnoreCase</c> would also equate two different non-ASCII DNS names (<c>ς.example</c> and <c>σ.example</c> are two names under IDNA), which fails open.</summary>
    private static string AsciiLower(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                span[i] = char.IsAsciiLetterUpper(source[i]) ? (char) (source[i] | 0x20) : source[i];
            }
        });

    private static bool TryNormalize(string entry, out string normalized)
    {
        normalized = string.Empty;
        string value = entry.Trim();

        if (value.Length == 0)
        {
            return false;
        }

        int schemeSeparator = value.IndexOf("://", StringComparison.Ordinal);

        if (schemeSeparator >= 0)
        {
            if (!IsValidScheme(value.AsSpan(0, schemeSeparator)))
            {
                return false;
            }

            value = value[(schemeSeparator + 3)..];
        }

        value = value.TrimEnd('/');

        if (value.Length == 0)
        {
            return false;
        }

        string host;
        string portText;
        bool isIpv6 = value[0] == '[';

        if (isIpv6)
        {
            int closingBracket = value.IndexOf(']');

            if (closingBracket <= 1 || closingBracket + 2 >= value.Length || value[closingBracket + 1] != ':')
            {
                return false;
            }

            host = value.Substring(1, closingBracket - 1);

            if (!IPAddress.TryParse(host, out IPAddress? address) || address.AddressFamily != AddressFamily.InterNetworkV6)
            {
                return false;
            }

            portText = value[(closingBracket + 2)..];
        }
        else
        {
            int colonIndex = value.LastIndexOf(':');

            if (colonIndex <= 0 || colonIndex != value.IndexOf(':'))
            {
                return false;
            }

            host = value[..colonIndex];

            if (Uri.CheckHostName(host) is not (UriHostNameType.Dns or UriHostNameType.IPv4))
            {
                return false;
            }

            portText = value[(colonIndex + 1)..];
        }

        if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65_535)
        {
            return false;
        }

        normalized = isIpv6 ? $"[{host}]:{port}" : $"{host}:{port}";
        return true;
    }

    private static bool IsValidScheme(ReadOnlySpan<char> scheme)
    {
        if (scheme.IsEmpty || !char.IsLetter(scheme[0]))
        {
            return false;
        }

        for (int i = 1; i < scheme.Length; i++)
        {
            char character = scheme[i];

            if (!char.IsLetterOrDigit(character) && character is not ('+' or '-' or '.' or '_'))
            {
                return false;
            }
        }

        return true;
    }
}
