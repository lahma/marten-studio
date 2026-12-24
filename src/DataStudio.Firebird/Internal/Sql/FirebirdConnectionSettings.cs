using System.Globalization;
using System.Text.RegularExpressions;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>
/// What a host's connection string says, read <b>as the provider reads it</b> (10.3.4, <c>FirebirdSql.Data.Common.ConnectionString</c>): the same pattern for a keyword and its
/// value, the same synonyms, the last one winning, and the same forms of a <c>Database</c> that carries its own host and port.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why not <c>FbConnectionStringBuilder</c>.</b> It parses by ADO.NET's rules, which are not the provider's, and it writes a setting to whichever synonym of a keyword it
/// finds first, while the provider takes the last: a string that says a keyword twice under two names would keep the host's own value where the studio had set one. So the
/// studio reads the host's string with the provider's own rules and writes a new one that holds nothing but what it means to (<see cref="FirebirdReadConnectionString" />).
/// <c>FirebirdConnectionSettingsTests</c> compares what is read here with what the provider reads.
/// </para>
/// <para>
/// <b>A semicolon left out</b> runs one keyword into the value before it: <c>User=app Password=…</c> is a user named <c>app Password=…</c>, which pages show and exceptions
/// quote. Such a value is not kept, and the settings say so (<see cref="RunsTogether" />), so that nothing is opened with them: the provider cannot log in with them either.
/// </para>
/// <para>
/// <b>It holds a password.</b> It is a class with a <see cref="ToString" /> of its own, never a record, so that nothing prints its members.
/// </para>
/// </remarks>
internal sealed partial class FirebirdConnectionSettings
{
    private const string DataSourceKey = "data source";
    private const string PortKey = "port number";
    private const string DatabaseKey = "initial catalog";
    private const string UserKey = "user id";
    private const string PasswordKey = "password";
    private const string RoleKey = "role name";
    private const string CharsetKey = "character set";
    private const string WireCryptKey = "wire crypt";
    private const string CompressionKey = "compression";
    private const string CryptKeyKey = "crypt key";
    private const string ServerTypeKey = "server type";
    private const string ClientLibraryKey = "client library";

    /// <summary>The port a Firebird server listens on when nothing says another.</summary>
    internal const int DefaultPort = 3050;

    private static readonly Dictionary<string, string> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["data source"] = DataSourceKey, ["datasource"] = DataSourceKey, ["server"] = DataSourceKey, ["host"] = DataSourceKey,
        ["port"] = PortKey, ["port number"] = PortKey,
        ["database"] = DatabaseKey, ["initial catalog"] = DatabaseKey,
        ["user id"] = UserKey, ["userid"] = UserKey, ["uid"] = UserKey, ["user"] = UserKey, ["user name"] = UserKey, ["username"] = UserKey,
        ["password"] = PasswordKey, ["user password"] = PasswordKey, ["userpassword"] = PasswordKey,
        ["role"] = RoleKey, ["role name"] = RoleKey,
        ["character set"] = CharsetKey, ["charset"] = CharsetKey,
        ["wire crypt"] = WireCryptKey, ["wirecrypt"] = WireCryptKey,
        ["compression"] = CompressionKey, ["wire compression"] = CompressionKey,
        ["crypt key"] = CryptKeyKey, ["cryptkey"] = CryptKeyKey,
        ["server type"] = ServerTypeKey, ["servertype"] = ServerTypeKey,
        ["client library"] = ClientLibraryKey, ["clientlibrary"] = ClientLibraryKey,
    };

    private readonly Dictionary<string, string> values;

    private FirebirdConnectionSettings(Dictionary<string, string> values, bool runsTogether)
    {
        this.values = values;
        RunsTogether = runsTogether;
        (Host, Port, Database, DatabaseNamesServer) = Effective(values);
    }

    /// <summary>The server's host as the provider will connect to it, or empty when the string names none.</summary>
    public string Host { get; }

    /// <summary>The server's port as the provider will connect to it.</summary>
    public int Port { get; }

    /// <summary>The database's path or alias on that server, or empty when the string names none.</summary>
    public string Database { get; }

    /// <summary>Whether <c>Database</c> itself says which server (<c>host:path</c>), rather than <c>Data Source</c>.</summary>
    public bool DatabaseNamesServer { get; }

    /// <summary>The login's user name, or <see langword="null" />.</summary>
    public string? User => Value(UserKey);

    /// <summary>Whether the login has a password.</summary>
    public bool HasPassword => values.ContainsKey(PasswordKey);

    /// <summary>The character set the string names, or <see langword="null" />. The studio's own connections do not use it (<see cref="Kept" />).</summary>
    public string? CharacterSet => Value(CharsetKey);

    /// <summary>Whether a value of the string held a password or a key of its own, so that a semicolon is missing. That value is not kept.</summary>
    public bool RunsTogether { get; }

    /// <summary>
    /// Whether the string asks for <c>ServerType=Embedded</c>: Firebird's engine then runs in this process. The provider ignores <c>Data Source</c> and <c>Port</c> for it,
    /// and takes a server that <c>Database</c> names off the path: it opens the local file of that path (<see cref="FirebirdReadConnectionString.Accept" />).
    /// </summary>
    public bool IsEmbedded =>
        Value(ServerTypeKey) is { } type && Enum.TryParse(type, ignoreCase: true, out FbServerType parsed) && parsed == FbServerType.Embedded;

    /// <summary>The client library the provider loads for the embedded engine: the string's, or the provider's default name.</summary>
    public string ClientLibrary => Value(ClientLibraryKey) ?? ProviderClientLibrary;

    private static string ProviderClientLibrary { get; } = new FbConnectionStringBuilder().ClientLibrary;

    /// <summary>Reads <paramref name="connectionString" />; never throws, and a string that says nothing gives settings that say nothing.</summary>
    /// <param name="connectionString">The host's connection string.</param>
    public static FirebirdConnectionSettings Parse(string? connectionString)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        bool runsTogether = false;

        foreach ((string name, string value) in Pairs(connectionString))
        {
            string? key = Synonyms.GetValueOrDefault(name);

            // Of a keyword the module does not use, too: the password is then missing where it belongs, and the provider's words can quote the value.
            if (key is not (PasswordKey or CryptKeyKey) && HoldsSecret(value))
            {
                runsTogether = true;

                if (key is not null)
                {
                    values.Remove(key);
                }

                continue;
            }

            if (key is null)
            {
                continue;
            }

            values[key] = value;
        }

        return new FirebirdConnectionSettings(values, runsTogether);
    }

    /// <summary>
    /// The keywords of <paramref name="connectionString" /> with their values, in the order it writes them and as the provider reads them: a keyword in lower case, and
    /// none whose value is empty, which the provider does not take. <b>A value can be a password.</b>
    /// </summary>
    /// <param name="connectionString">The host's connection string.</param>
    public static IEnumerable<(string Name, string Value)> Pairs(string? connectionString)
    {
        foreach (Match match in Pair().Matches(connectionString ?? string.Empty))
        {
            string name = First(match, 2, 4, 6).Trim().ToLowerInvariant();
            string value = First(match, 3, 5, 7).Trim();

            if (name.Length > 0 && value.Length > 0)
            {
                yield return (name, value);
            }
        }
    }

    /// <summary>Whether a value that is no secret holds what looks like a password or a key: a semicolon left out runs one keyword into the next.</summary>
    /// <param name="value">The value of a keyword that is neither the password nor the encryption key.</param>
    public static bool HoldsSecret(string value) => SecretInside().IsMatch(value);

    /// <summary>
    /// These settings with <paramref name="login" />'s user, password and role in place of these ones - and no role at all where <paramref name="login" /> names none.
    /// </summary>
    /// <param name="login">The settings whose login is taken; nothing else of them is.</param>
    public FirebirdConnectionSettings WithLoginOf(FirebirdConnectionSettings login)
    {
        ArgumentNullException.ThrowIfNull(login);

        Dictionary<string, string> replaced = new(values, StringComparer.Ordinal);

        foreach (string key in (string[]) [UserKey, PasswordKey, RoleKey])
        {
            replaced.Remove(key);

            if (login.values.TryGetValue(key, out string? value))
            {
                replaced[key] = value;
            }
        }

        return new FirebirdConnectionSettings(replaced, RunsTogether || login.RunsTogether);
    }

    /// <summary>
    /// Whether <paramref name="other" /> names the same server: the same host, ignoring case, and the same port. The embedded engine is a server of its own, whose users
    /// are not those of a server on the same machine.
    /// </summary>
    /// <param name="other">The settings to compare with.</param>
    public bool IsSameServer(FirebirdConnectionSettings other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return IsEmbedded == other.IsEmbedded && Port == other.Port && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The keywords of the studio's own connections that the host's string decides, with their values as the host wrote them: where the database is, the login, the role,
    /// and how the wire is encrypted and compressed; for the embedded engine, that it is the embedded engine and which client library holds it; and the character set,
    /// which is UTF8 whatever the string says. With any other, .NET writes a character the set lacks as the nearest it has (U+2019 as a quote) after the statement check
    /// has read the statement, and the server runs what nothing checked. Everything else - the pool, the triggers, the isolation level, the timeouts - is the studio's to
    /// set.
    /// </summary>
    public IEnumerable<KeyValuePair<string, string>> Kept() =>
    [
        .. Written(DataSourceKey, PortKey, DatabaseKey, UserKey, PasswordKey, RoleKey),
        new(CharsetKey, "UTF8"),

        // The provider reads neither for a server.
        .. IsEmbedded ? Written(ServerTypeKey, ClientLibraryKey) : [],
        .. Written(WireCryptKey, CompressionKey, CryptKeyKey),
    ];

    /// <summary>Never a value: the settings hold a password.</summary>
    public override string ToString() => "FirebirdConnectionSettings";

    private string? Value(string key) => values.GetValueOrDefault(key);

    private IEnumerable<KeyValuePair<string, string>> Written(params string[] keys) =>
        keys.Where(values.ContainsKey).Select(x => new KeyValuePair<string, string>(x, values[x]));

    private static string First(Match match, int first, int second, int third) =>
        match.Groups[first].Success ? match.Groups[first].Value
        : match.Groups[second].Success ? match.Groups[second].Value
        : match.Groups[third].Success ? match.Groups[third].Value
        : string.Empty;

    /// <summary>The host, port and database the provider will use: a <c>Database</c> that carries a host and port of its own wins over <c>Data Source</c> and <c>Port</c>.</summary>
    private static (string Host, int Port, string Database, bool DatabaseNamesServer) Effective(Dictionary<string, string> values)
    {
        string host = values.GetValueOrDefault(DataSourceKey, string.Empty);
        int port = int.TryParse(values.GetValueOrDefault(PortKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out int named) ? named : DefaultPort;
        string database = values.GetValueOrDefault(DatabaseKey, string.Empty);

        if (database.Length == 0)
        {
            return (host, port, database, false);
        }

        foreach (Regex form in (Regex[]) [InetBracket(), InetPort(), Inet(), InetLocal(), SlashesBracket(), SlashesPort(), Slashes(), Drive(), SlashPort(), Colon()])
        {
            Match match = form.Match(database);

            if (!match.Success)
            {
                continue;
            }

            string found = match.Groups["host"].Success ? match.Groups["host"].Value : "localhost";

            if (match.Groups["port"].Success && int.TryParse(match.Groups["port"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int inName))
            {
                port = inName;
            }

            return (found, port, match.Groups["database"].Value, true);
        }

        return (host, port, database, false);
    }

    [GeneratedRegex("(([\\w\\s\\d]*)\\s*?=\\s*?\"([^\"]*)\"|([\\w\\s\\d]*)\\s*?=\\s*?'([^']*)'|([\\w\\s\\d]*)\\s*?=\\s*?([^\"';][^;]*))")]
    private static partial Regex Pair();

    [GeneratedRegex(@"(pass\w*|pwd?|crypt\s*key)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretInside();

    [GeneratedRegex(@"^inet://\[(?<host>[A-Za-z0-9:]{2,})\]:(?<port>\d+)/(?<database>.+)$")]
    private static partial Regex InetBracket();

    [GeneratedRegex(@"^inet://(?<host>[A-Za-z0-9\.-]{2,}):(?<port>\d+)/(?<database>.+)$")]
    private static partial Regex InetPort();

    [GeneratedRegex(@"^inet://(?<host>[A-Za-z0-9\.:-]{2,})/(?<database>.+)$")]
    private static partial Regex Inet();

    [GeneratedRegex(@"^inet:///(?<database>.+)$")]
    private static partial Regex InetLocal();

    [GeneratedRegex(@"^//\[(?<host>[A-Za-z0-9:]{2,})\]:(?<port>\d+)/(?<database>.+)$")]
    private static partial Regex SlashesBracket();

    [GeneratedRegex(@"^//(?<host>[A-Za-z0-9\.-]{2,}):(?<port>\d+)/(?<database>.+)$")]
    private static partial Regex SlashesPort();

    [GeneratedRegex(@"^//(?<host>[A-Za-z0-9\.:-]{2,})/(?<database>.+)$")]
    private static partial Regex Slashes();

    [GeneratedRegex(@"^(?<host>[A-Za-z0-9\.:-]{2,}):(?<database>[A-Za-z]:\\.+)$")]
    private static partial Regex Drive();

    [GeneratedRegex(@"^(?<host>[A-Za-z0-9\.:-]{2,})/(?<port>\d+):(?<database>.+)$")]
    private static partial Regex SlashPort();

    [GeneratedRegex(@"^(?<host>[A-Za-z0-9\.:-]{2,}):(?<database>.+)$")]
    private static partial Regex Colon();
}
