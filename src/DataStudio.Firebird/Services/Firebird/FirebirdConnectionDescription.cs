using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

using DataStudio.Database.Components.Shared;
using DataStudio.Firebird.Internal.Sql;

using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Services.Firebird;

/// <summary>
/// The application's connection string as the connection page lists it: every keyword the studio knows of the provider's, with the value the host set and the provider's
/// default. <b>The string itself is never shown</b>, a password and an encryption key are only "set" or "not set", and of a keyword the provider does not know
/// not even the name is shown: a password written with a semicolon and no quotes ends in what reads as one. A value is shown only where it reads as what its keyword takes
/// (<see cref="Shown" />), for the same mistake, or a semicolon left out, puts a password into it.
/// </summary>
internal static partial class FirebirdConnectionDescription
{
    /// <summary>One keyword of the provider's: the name the page shows, the spellings a string may use for it, and the provider's default.</summary>
    /// <param name="Name">The name the page shows.</param>
    /// <param name="Spellings">Every spelling the provider takes for it.</param>
    /// <param name="Default">The provider's default, read off an empty builder.</param>
    /// <param name="Secret">Whether only "set" or "not set" is ever shown of it.</param>
    /// <param name="IsName">Whether its value is one word: a user, a role, a server or a character set.</param>
    internal sealed record Known(string Name, string[] Spellings, Func<FbConnectionStringBuilder, object?> Default, bool Secret = false, bool IsName = false);

    /// <summary>The keywords, in the order the page lists them.</summary>
    internal static IReadOnlyList<Known> Keywords { get; } =
    [
        new("Data Source", ["data source", "datasource", "server", "host"], static d => d.DataSource, IsName: true),
        new("Port", ["port number", "port"], static d => d.Port),
        new("Database", ["initial catalog", "database"], static d => d.Database),
        new("User ID", ["user id", "userid", "uid", "user", "user name", "username"], static d => d.UserID, IsName: true),
        new("Password", ["password", "user password", "userpassword"], static _ => null, Secret: true),
        new("Role", ["role name", "role"], static d => d.Role, IsName: true),
        new("Dialect", ["dialect"], static d => d.Dialect),
        new("Character Set", ["character set", "charset"], static d => d.Charset, IsName: true),
        new("Packet Size", ["packet size", "packetsize"], static d => d.PacketSize),
        new("Connection Timeout", ["connection timeout", "connectiontimeout", "timeout"], static d => d.ConnectionTimeout),
        new("Command Timeout", ["command timeout", "commandtimeout"], static d => d.CommandTimeout),
        new("Pooling", ["pooling"], static d => d.Pooling),
        new("Connection Lifetime", ["connection lifetime", "connectionlifetime"], static d => d.ConnectionLifeTime),
        new("Min Pool Size", ["min pool size", "minpoolsize"], static d => d.MinPoolSize),
        new("Max Pool Size", ["max pool size", "maxpoolsize"], static d => d.MaxPoolSize),
        new("Fetch Size", ["fetch size", "fetchsize"], static d => d.FetchSize),
        new("Server Type", ["server type", "servertype"], static d => d.ServerType),
        new("Isolation Level", ["isolation level", "isolationlevel"], static d => d.IsolationLevel),
        new("Records Affected", ["records affected"], static d => d.ReturnRecordsAffected),
        new("Enlist", ["enlist"], static d => d.Enlist),
        new("Client Library", ["client library", "clientlibrary"], static d => d.ClientLibrary),
        new("Cache Pages", ["cache pages", "cachepages", "pagebuffers", "page buffers"], static d => d.DbCachePages),
        new("No Database Triggers", ["no db triggers", "nodbtriggers", "no dbtriggers", "no database triggers", "nodatabasetriggers"], static d => d.NoDatabaseTriggers),
        new("No Garbage Collect", ["no garbage collect", "nogarbagecollect"], static d => d.NoGarbageCollect),
        new("Compression", ["compression", "wire compression"], static d => d.Compression),
        new("Crypt Key", ["crypt key", "cryptkey"], static _ => null, Secret: true),
        new("Wire Crypt", ["wire crypt", "wirecrypt"], static d => d.WireCrypt),
        new("Application Name", ["application name", "applicationname", "app"], static d => d.ApplicationName),
        new("Parallel Workers", ["parallel workers", "parallelworkers", "parallel"], static d => d.ParallelWorkers),
    ];

    /// <summary>The keyword rows of <paramref name="connectionString" />, read as the provider reads it (<see cref="FirebirdConnectionSettings.Pairs" />).</summary>
    /// <param name="connectionString">The host's connection string.</param>
    public static IReadOnlyList<ConnectionKeywordRow> Describe(string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);

        List<(string Name, string Value)> pairs = [.. FirebirdConnectionSettings.Pairs(connectionString)];
        FbConnectionStringBuilder defaults = new();
        List<ConnectionKeywordRow> rows = [];
        HashSet<string> listed = new(StringComparer.Ordinal);

        foreach (Known keyword in Keywords)
        {
            listed.UnionWith(keyword.Spellings);

            // The last one the string wrote, under whichever spelling, is the one the provider takes.
            string? set = pairs.Where(x => keyword.Spellings.Contains(x.Name, StringComparer.Ordinal)).Select(static x => x.Value).LastOrDefault();

            object? standard = keyword.Default(defaults);

            string value = set is null ? FirebirdWords.KeywordNotSet
                : keyword.Secret ? FirebirdWords.KeywordSet
                : Shown(set, standard, keyword.IsName);

            string fallback = keyword.Secret ? FirebirdWords.KeywordNotSet : Display(standard);
            rows.Add(new ConnectionKeywordRow(keyword.Name, value, set is not null, fallback));
        }

        if (pairs.Any(x => !listed.Contains(x.Name)))
        {
            rows.Add(new ConnectionKeywordRow(FirebirdWords.KeywordUnnamed, FirebirdWords.KeywordWithheld, true, FirebirdWords.KeywordNotSet));
        }

        return rows;
    }

    /// <summary>A user or a server of the string as a page may name it: itself where it is one word, and otherwise that it is withheld.</summary>
    /// <param name="name">The value, or <see langword="null" /> when the string has none.</param>
    [return: NotNullIfNotNull(nameof(name))]
    public static string? ShownName(string? name) => string.IsNullOrEmpty(name) || Name().IsMatch(name) ? name : FirebirdWords.KeywordWithheld;

    /// <summary>
    /// <paramref name="set" /> as the page shows it, or that it is withheld: a number, a yes or no, or one of a list is shown where it reads as one, a name where it is one
    /// word, and any other text where it holds no <c>=</c>, no word a password's keyword could be, and no <c>user:password@</c>.
    /// </summary>
    private static string Shown(string set, object? standard, bool isName)
    {
        bool plain = standard switch
        {
            int => int.TryParse(set, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
            bool => bool.TryParse(set, out _),
            Enum choice => Enum.TryParse(choice.GetType(), set, ignoreCase: true, out object? parsed) && Enum.IsDefined(choice.GetType(), parsed),
            _ when isName => Name().IsMatch(set),
            _ => !SecretBeside().IsMatch(set),
        };

        return plain ? set : FirebirdWords.KeywordWithheld;
    }

    // One word: "db-1.example", "DOMAIN\user", "app@example"; or an IPv6 address, "[::1]" and "::1".
    [GeneratedRegex(@"^([\w$.@\\-]+|\[?[0-9A-Fa-f]*(:[0-9A-Fa-f.]*){2,}\]?)\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"=|passw|pwd|\b(pass|pw)\b|:[^/\\:@]+@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretBeside();

    private static string Display(object? value) => value switch
    {
        null => FirebirdWords.KeywordNotSet,
        string { Length: 0 } => FirebirdWords.KeywordNotSet,
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}
