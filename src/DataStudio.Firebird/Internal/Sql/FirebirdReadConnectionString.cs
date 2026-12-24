using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using DataStudio.Firebird.Services.Firebird;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// The connection string of the studio's own connections (D58): where the host's database is and how to log in to it, and the studio's own settings for everything else.
/// An embedded source's keeps its server type and client library (<see cref="FirebirdConnectionSettings.Kept" />).
/// </summary>
/// <remarks>
/// It holds the password, so it is never logged, shown or put into an exception. Dialect 3; for each connection an application name of its own
/// (<see cref="Marked" />); no garbage collection; <b>no pooling</b>, so that the studio leaves no idle connection on the host's server, no session state passes from one visitor to the
/// next, and no connection outlives a value the provider cannot decode (a <c>NUMERIC</c> beyond <see cref="decimal" />, a time zone given as an offset), after which
/// it answers every statement with "invalid request handle"; no enlisting in a transaction of the host's; a connect timeout of at most ten seconds, which bounds the TCP
/// connection and not the attach; the time limit as the command timeout; and, unless the server refused it, the application's database triggers off.
/// </remarks>
internal static class FirebirdReadConnectionString
{
    /// <summary>The longest the studio waits for a connection to open, in seconds.</summary>
    internal const int MaxConnectTimeoutSeconds = 10;

    /// <summary>What the name the server's monitoring tables show for a connection of the studio starts with.</summary>
    internal const string ApplicationName = "Data Studio";

    /// <summary>The studio's connection string for the database <paramref name="host" /> names.</summary>
    /// <param name="host">The host's connection string.</param>
    /// <param name="limit">The longest a read may run.</param>
    /// <param name="databaseTriggersOff">Whether to ask the server not to run the database's triggers for the connection.</param>
    /// <exception cref="FirebirdOpenException">The string leaves a semicolon out before a password, or holds a value no connection string can carry. The message holds no value.</exception>
    public static string Create(string host, TimeSpan limit, bool databaseTriggersOff = true) =>
        Create(FirebirdConnectionSettings.Parse(host), limit, databaseTriggersOff);

    /// <summary>The studio's connection string over settings already read.</summary>
    /// <param name="settings">The host's settings.</param>
    /// <param name="limit">The longest a read may run.</param>
    /// <param name="databaseTriggersOff">Whether to ask the server not to run the database's triggers for the connection.</param>
    /// <exception cref="FirebirdOpenException">A value of the settings held a password, or is one no connection string can carry.</exception>
    public static string Create(FirebirdConnectionSettings settings, TimeSpan limit, bool databaseTriggersOff = true)
    {
        Accept(settings);

        int seconds = Seconds(limit);
        StringBuilder result = new();

        foreach ((string key, string value) in settings.Kept())
        {
            Append(result, key, value);
        }

        Append(result, "dialect", "3");
        Append(result, "pooling", "false");
        Append(result, "enlist", "false");

        // Cleaning up old versions of rows works out the keys their indexes had, and an expression index runs its expression to do that: a read would advance a sequence.
        Append(result, "no garbage collect", "true");
        Append(result, "connection timeout", Math.Min(seconds, MaxConnectTimeoutSeconds).ToString(CultureInfo.InvariantCulture));
        Append(result, "command timeout", seconds.ToString(CultureInfo.InvariantCulture));

        if (databaseTriggersOff)
        {
            Append(result, "no db triggers", "true");
        }

        return result.ToString();
    }

    /// <summary>Refuses settings the studio opens no connection with, for a read or for the statistics service.</summary>
    /// <param name="settings">The host's settings.</param>
    /// <exception cref="FirebirdOpenException">
    /// A value of the settings held a password, or they ask for the embedded engine and name a server. The message holds no value.
    /// </exception>
    internal static void Accept(FirebirdConnectionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.RunsTogether)
        {
            throw new FirebirdOpenException(FirebirdWords.ConnectionStringRunsTogether);
        }

        // The provider would open a local file of that path, and the host means a server's.
        if (settings is { IsEmbedded: true, DatabaseNamesServer: true })
        {
            throw new FirebirdOpenException(FirebirdWords.EmbeddedNamesServer);
        }
    }

    /// <summary>
    /// Whether <paramref name="exception" /> is what the provider throws for a value it cannot read (<c>Compression=maybe</c>, a <c>Crypt Key</c> that is not Base64,
    /// <c>Port=1 Password=…</c>), when a connection is made or opened. Its words quote the value, so neither they nor the exception go any further.
    /// </summary>
    /// <param name="exception">The failure.</param>
    internal static bool IsUnreadable(Exception exception) => exception is FormatException or ArgumentException or OverflowException or NotSupportedException;

    /// <summary>
    /// <paramref name="connectionString" />, as <see cref="Create(string, TimeSpan, bool)" /> gave it, for one connection: with an application name of its own,
    /// <see cref="ApplicationName" /> and sixteen random hexadecimal digits. It tells the studio's connections from the host's in the monitoring tables, and one of them
    /// from every other, on this server and on any: a stop knows its own connection by it.
    /// </summary>
    /// <returns>The string, and the name it gives.</returns>
    public static (string ConnectionString, string Mark) Marked(string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);

        string mark = ApplicationName + " " + RandomNumberGenerator.GetHexString(16, lowercase: true);
        StringBuilder result = new(connectionString);
        Append(result, "application name", mark);

        return (result.ToString(), mark);
    }

    /// <summary>The limit in whole seconds, rounded up and at least one, as the provider counts a command timeout.</summary>
    internal static int Seconds(TimeSpan limit) => (int) Math.Clamp(Math.Ceiling(limit.TotalSeconds), 1, int.MaxValue / 1000);

    /// <summary>One pair, written so that the provider's pattern reads back exactly <paramref name="value" />.</summary>
    internal static void Append(StringBuilder result, string key, string value)
    {
        result.Append(key).Append('=');

        if (value.Contains(';', StringComparison.Ordinal) || value[0] is '"' or '\'')
        {
            char quote = !value.Contains('"', StringComparison.Ordinal) ? '"'
                : !value.Contains('\'', StringComparison.Ordinal) ? '\''
                : throw new FirebirdOpenException(FirebirdWords.ConnectionStringNotCarried);

            result.Append(quote).Append(value).Append(quote);
        }
        else
        {
            result.Append(value);
        }

        result.Append(';');
    }
}
