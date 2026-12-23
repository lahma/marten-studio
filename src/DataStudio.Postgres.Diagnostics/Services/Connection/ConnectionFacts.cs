using System.Globalization;
using System.Runtime.ExceptionServices;
using DataStudio.Database.Services.Health;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Postgres.Services.Sources;
using DataStudio.Postgres.Internal.Sql;
using DataStudio.Postgres.Services.Database;
using DataStudio.Postgres.Services.Health;

using Npgsql;

namespace DataStudio.Postgres.Services.Connection;

/// <summary>
/// This database's session statistics, for C17: how long a session lasts on average when pooling is off.
/// </summary>
/// <param name="Sessions"><c>pg_stat_database.sessions</c>: sessions established since the statistics were reset (PostgreSQL 14 and later).</param>
/// <param name="SessionTimeMs"><c>session_time</c>: the time spent in those sessions, in milliseconds.</param>
/// <param name="StatsReset"><c>stats_reset</c>, or <see langword="null" /> when they never were.</param>
internal sealed record ConnectionSessionStatistics(long? Sessions, double? SessionTimeMs, DateTimeOffset? StatsReset)
{
    /// <summary>The average session length in milliseconds, or <see langword="null" /> when the server counts none or is older than 14.</summary>
    public double? AverageSessionMs => Sessions is > 0 && SessionTimeMs is { } time ? time / Sessions.Value : null;
}

/// <summary>
/// How many Npgsql pools in this process point at this database's host, port, database and login (C18), counted from the
/// pool names Npgsql reports to its meter. Counts and sums only: a pool name is a connection string and is parsed and dropped,
/// never kept or shown.
/// </summary>
/// <remarks>
/// A pool whose name is not a connection string - a data source the host gave a <c>Name</c> - is identified through the data
/// sources the studio resolves (<see cref="NamedPoolIdentities" />) and counted like an unnamed one, <b>when exactly one data
/// source reports under the name</b>: several reporters under one name (a factory that names every tenant's data source alike,
/// a multi-host data source whose every per-host pool reports its name) cannot be told apart, and are not judged. A pool the
/// studio cannot identify is counted in <paramref name="UnparsedNames" /> and judged by nobody.
/// </remarks>
/// <param name="Pools">How many pools share the data source's identity, this one included.</param>
/// <param name="SumMaxPoolSize">
/// The sum of the <c>Maximum Pool Size</c> of those of them whose ceiling is known (issue #91), or <see langword="null" /> when none
/// reported one: a pool without a ceiling is counted in <paramref name="PoolsWithoutCeiling" />, never made to hide the sum of the rest.
/// </param>
/// <param name="UnparsedNames">
/// How many <b>pools</b> stay unidentified and are not judged: the name is not a connection string and no data source the studio
/// resolves has it (a data source named with <c>NpgsqlDataSourceBuilder.Name</c> that the studio does not know), or several data
/// sources report under it, or it is a connection string that names no host.
/// </param>
/// <param name="NoHost">Of those, how many have a name that is a connection string naming no host (Npgsql does not read <c>PGHOST</c>).</param>
/// <param name="CutOff">Of those, how many the studio might have identified had its walk not been cut off by its time bound or its cap.</param>
/// <param name="PoolsWithoutCeiling">
/// Of <paramref name="Pools" />, how many reported no <c>Maximum Pool Size</c> to the meter in the pass that read them, so that
/// <paramref name="SumMaxPoolSize" /> does not include them. Npgsql's meter reports every pooling data source's ceiling, and from Npgsql 10 the usage
/// of every data source, so a reading under Npgsql 10's instruments without a ceiling is an unpooled data source
/// (<paramref name="Unpooled" />), never a pool without a ceiling. A pool lacks one, then, only under the older instruments (Npgsql 8 and
/// 9, whose meter has no reading of an unpooled data source at all), where it is a data source created between the meter's two callbacks.
/// </param>
/// <param name="SharedOwnName">
/// How many <b>other</b> pools of this process report under the same name as the data source's own pool, when that name is no
/// connection string (Npgsql 11 names a pool after its <c>Application Name</c> when it has one): the reporters cannot be told apart,
/// so the own pool is among <paramref name="UnparsedNames" /> and not judged, and the verdict says so (REVIEW-202-A F1). Zero when
/// the own pool is alone under its name, or is counted. The own pool is <b>not</b> among <paramref name="Pools" /> then.
/// </param>
/// <param name="OwnHosts">
/// How many pools the data source itself accounts for under its name: one, or one for each host of a multi-host data source (Npgsql
/// reports each host's pool under the data source's name, and the multi-host data source itself reports none). Read from the host
/// list of the identity; only the words about <paramref name="SharedOwnName" /> use it, to tell a data source's own hosts from other data sources.
/// </param>
/// <param name="Unpooled">
/// How many data sources of this process, counted by reporters, are not pools: they reported their connections to Npgsql's meter and no
/// ceiling, under Npgsql 10's instruments, which publish the usage of every data source and a ceiling only for a pooling one (issue
/// #251). A data source with <c>Pooling=false</c> is one - Npgsql reports an <c>UnpooledDataSource</c>'s usage and never a ceiling, which
/// only a <c>PoolingDataSource</c> has. They are decided one reading at a time, so a host whose every data source is unpooled has only
/// these. They are counted wherever they connect (a named one cannot be compared) and are in none of the other counts or in the sum. A name
/// that also has a ceiling is a pool: a pooled and an unpooled data source sharing a name cannot be told apart. A pooled data source created
/// between the meter's two callbacks reports no ceiling in that one pass, so it is counted here until the next. Under the older
/// instruments a reading without a ceiling stays a pool without one (<paramref name="PoolsWithoutCeiling" />).
/// </param>
/// <param name="UnpooledConnections">
/// The <c>Idle + Used</c> connections those <paramref name="Unpooled" /> data sources reported (for several reporters under one name, the
/// reading's numbers once for each reporter, as the ceilings are added up), or <see langword="null" /> when the reporters under a name
/// disagreed: the observer keeps the last value under a name, so no number was reported.
/// </param>
internal sealed record ConnectionPoolSiblings(int Pools, int? SumMaxPoolSize, int UnparsedNames, int NoHost = 0, int CutOff = 0, int PoolsWithoutCeiling = 0, int SharedOwnName = 0, int OwnHosts = 1, int Unpooled = 0, int? UnpooledConnections = 0)
{
    /// <summary>
    /// The identity two pools must share to be one database's pools: the sorted, lower-cased <c>host:port</c> list, the database
    /// and the login of a connection string, or <see langword="null" /> when <paramref name="connectionString" /> does not parse
    /// or names no host.
    /// </summary>
    /// <param name="connectionString">A data source's connection string or a pool's name.</param>
    public static string? IdentityOf(string? connectionString) => Classify(connectionString).Identity;

    private static (string? Identity, bool NoHost) Classify(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return (null, false);
        }

        try
        {
            NpgsqlConnectionStringBuilder builder = new(connectionString);

            if (string.IsNullOrEmpty(builder.Host))
            {
                return (null, true);
            }

            string endpoints = string.Join(',', DataSourceEndpoints.Parse(builder.Host, builder.Port)
                .Select(static x => x.Host.ToLowerInvariant() + ":" + x.Port.ToString(CultureInfo.InvariantCulture))
                .Order(StringComparer.Ordinal));

            return (endpoints + "|" + (builder.Database ?? string.Empty) + "|" + (builder.Username ?? string.Empty), false);
        }
        catch (Exception exception) when (exception is ArgumentException or KeyNotFoundException or FormatException)
        {
            return (null, false);
        }
    }

    /// <summary>
    /// The pool names among <paramref name="readings" /> that are not a connection string - the pools a host named, which only a
    /// data source can identify. A connection string that names no host is not among them: no data source is named like one.
    /// </summary>
    /// <param name="readings">Every pool the meter reports.</param>
    public static HashSet<string> NamedPools(IEnumerable<NpgsqlPoolReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);

        return [.. readings.Where(static x => !IsUnpooled(x) && Classify(x.PoolName) is (null, false)).Select(static x => x.PoolName)];
    }

    /// <summary>
    /// Whether <paramref name="reading" /> is an unpooled data source (<see cref="Unpooled" />): no ceiling under Npgsql 10's instruments,
    /// which publish the usage of every data source and a ceiling only for a pooling one. Under the older ones an unpooled data source
    /// is not read at all, so a reading without a ceiling is a pooling data source whose ceiling was not read in the same pass.
    /// </summary>
    private static bool IsUnpooled(NpgsqlPoolReading reading) =>
        reading.Max is null && reading.Instruments == NpgsqlPoolInstruments.FromNpgsql10;

    /// <summary>The number of hosts in an <see cref="IdentityOf" /> (its sorted <c>host:port</c> list is the part before the first bar).</summary>
    private static int OwnHostsOf(string identity)
    {
        int bar = identity.IndexOf('|', StringComparison.Ordinal);

        return Math.Max(1, (bar < 0 ? identity : identity[..bar]).Count(static c => c == ',') + 1);
    }

    /// <summary>Counts the pools of <paramref name="readings" /> that have <paramref name="identity" />.</summary>
    /// <param name="identity">The data source's <see cref="IdentityOf" />.</param>
    /// <param name="readings">Every pool the meter reports.</param>
    /// <param name="named">
    /// The identity of each named pool the studio could identify, by the pool's name (<see cref="NamedPoolIdentities" />), or
    /// <see langword="null" /> when none was asked for. A pool name in it counts like an unnamed pool with that identity, when one
    /// data source reports under it.
    /// </param>
    /// <param name="cutOff">Whether the walk that built <paramref name="named" /> was cut off before it had looked everywhere.</param>
    /// <param name="ownPoolName">
    /// The name Npgsql reports the data source's own pool under (<see cref="NamedPoolIdentities.NameOf" />), or <see langword="null" />
    /// when it cannot be read. Only used to tell, when that pool is not identified, that its name is shared (<see cref="SharedOwnName" />).
    /// </param>
    public static ConnectionPoolSiblings Count(
        string identity,
        IEnumerable<NpgsqlPoolReading> readings,
        IReadOnlyDictionary<string, string>? named = null,
        bool cutOff = false,
        string? ownPoolName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(identity);
        ArgumentNullException.ThrowIfNull(readings);

        int unpooled = 0;
        int? unpooledConnections = 0;
        int pools = 0;
        int unparsed = 0;
        int noHost = 0;
        int notInTime = 0;
        int sum = 0;
        int withoutCeiling = 0;
        int sharedOwn = 0;

        foreach (NpgsqlPoolReading reading in readings)
        {
            if (IsUnpooled(reading))
            {
                // Issue #251: usage with no ceiling, under the instruments that publish a ceiling for every pool, is a data source with
                // Pooling=false: not a pool, so it is in no name's count and no sum, however it is named. Reporters that disagree left
                // no number: the observer keeps the last value under a name.
                unpooled += reading.Reporters;
                unpooledConnections = reading.Disagree ? null : unpooledConnections + (reading.Idle + reading.Used) * reading.Reporters;
                continue;
            }

            (string? other, bool hostless) = Classify(reading.PoolName);

            if (hostless)
            {
                unparsed += reading.Reporters;
                noHost += reading.Reporters;
                continue;
            }

            if (other is null)
            {
                // A name only a data source can identify. Several data sources under one name are one tally in the meter that cannot
                // be told apart (a factory naming every tenant alike, a multi-host data source's per-host pools): not judged.
                if (named is not null && named.TryGetValue(reading.PoolName, out string? identified) && reading.Reporters == 1)
                {
                    other = identified;
                }
                else
                {
                    unparsed += reading.Reporters;

                    if (reading.Reporters > 1 && ownPoolName is not null && string.Equals(reading.PoolName, ownPoolName, StringComparison.Ordinal))
                    {
                        sharedOwn = reading.Reporters - 1;
                    }

                    if (cutOff && (named is null || !named.ContainsKey(reading.PoolName)))
                    {
                        notInTime += reading.Reporters;
                    }

                    continue;
                }
            }

            if (string.Equals(other, identity, StringComparison.Ordinal))
            {
                // More than one data source reporting under one name is that many pools with one connection string.
                pools += reading.Reporters;

                if (reading.Max is { } max)
                {
                    sum += max * reading.Reporters;
                }
                else
                {
                    withoutCeiling += reading.Reporters;
                }
            }
        }

        return new ConnectionPoolSiblings(pools, pools > withoutCeiling ? sum : null, unparsed, noHost, notInTime, withoutCeiling, sharedOwn, sharedOwn > 0 ? OwnHostsOf(identity) : 1, unpooled, unpooledConnections);
    }
}

/// <summary>
/// What the connection checks and the Connection page read about one database, once per sweep (NP-DESIGN §1, §4): the
/// redacted settings, what the server saw of the studio's connection, the platform, and the two facts only the process or
/// the statistics know.
/// </summary>
/// <remarks>
/// <para>
/// <b>About the database, never about a visitor</b>, like every health fact: no gate is applied here. Each check and the page
/// apply D29's <see cref="HealthGate.Database" /> to what they show (NP-DESIGN §7, §8).
/// </para>
/// <para>
/// <b>The connection string is read and dropped inside <see cref="ReadAsync" />.</b> Only
/// <see cref="ConnectionSettings" /> - redacted rows and non-secret values - and the observed values leave it.
/// </para>
/// <para>
/// <b>A failed read is a value.</b> The settings need no connection, so a server that cannot be reached still yields them,
/// with <see cref="ObservedNotRead" /> saying why the rest is missing. The page shows them; the checks do not judge them
/// when the server never answered (<see cref="ObservedFailure" />), because a sweep that reached nothing must not find a
/// database in good order.
/// </para>
/// </remarks>
internal sealed record ConnectionFacts
{
    /// <summary>The redacted settings, with the hints evaluated against what the server saw.</summary>
    public required ConnectionSettings Settings { get; init; }

    /// <summary>
    /// When the facts were read (the sweep's or the page's own read), by the clock the context was given - not when somebody looked
    /// at them, which can be up to a <c>HealthInterval</c> later.
    /// </summary>
    public DateTimeOffset ReadAt { get; init; }

    /// <summary>What the server saw, or <see langword="null" /> when it was not read (see <see cref="ObservedNotRead" />).</summary>
    public ConnectionObserved? Observed { get; init; }

    /// <summary>Why <see cref="Observed" /> is <see langword="null" />, or <see langword="null" /> when it was read.</summary>
    public string? ObservedNotRead { get; init; }

    /// <summary>
    /// The failure behind <see cref="ObservedNotRead" /> when the server never answered the read - a connection that could not be
    /// opened (a login refused included: Npgsql raises those as a <see cref="PostgresException" />, which
    /// <c>PostgresFailure.OpenAsync</c> marks as a connection failure), a data source that was disposed, a timeout, the studio's own
    /// share of the pool in use - or <see langword="null" /> when it was read or Postgres answered a statement with an error of its
    /// own (a missing grant). Captured once; the connection checks throw it again (<c>ConnectionCheckSupport.ReadAsync</c>), so the
    /// sweep classifies it as it does every other check's and one trace is not extended check after check. It is never shown or
    /// logged by the facts themselves.
    /// </summary>
    public ExceptionDispatchInfo? ObservedFailure { get; init; }

    /// <summary>Who runs the server; <see cref="PostgresPlatform.SelfHosted" /> when it could not be told.</summary>
    public PostgresPlatform Platform { get; init; } = PostgresPlatform.SelfHosted;

    /// <summary>The database's session statistics, read only when pooling is off (C17).</summary>
    public ConnectionSessionStatistics? Sessions { get; init; }

    /// <summary>The pools in this process that share this data source's identity (C18), or <see langword="null" /> when the process's pools cannot be observed.</summary>
    public ConnectionPoolSiblings? Siblings { get; init; }

    /// <summary>
    /// Why <see cref="Siblings" /> is <see langword="null" /> when the cause is the data source and not the meter - its own host, database
    /// and login could not be read from its connection string, so there is nothing to compare pool names with - or <see langword="null" />
    /// when the cause is the meter or there is none.
    /// </summary>
    public string? SiblingsNotObserved { get; init; }

    internal const string NoIdentityReason =
        "The data source's own host, database and login could not be read from its connection string (it names no Host, or does not parse), "
        + "so there is no identity to compare the process's Npgsql pool names with and its pools are not counted.";

    /// <summary>Whether the data source names a host that is neither a socket nor loopback.</summary>
    public bool HasRemoteHost => Settings.RemoteEndpoints.Count > 0;

    /// <summary>
    /// Google's Cloud SQL Auth Proxy: a Cloud SQL server reached through a socket or a loopback host. The proxy wraps its leg to
    /// the instance in TLS itself, so the server sees no SSL from the application, and S05 and S11 stand down
    /// (<i>Cloud SQL Auth Proxy</i>, Google Cloud docs: the proxy "wraps the connection in a SSL/TLS layer that's authorized for a
    /// Cloud SQL instance"; note that the leg from the application to the proxy is not encrypted).
    /// </summary>
    public bool IsCloudSqlProxyCase =>
        Platform.Kind == PostgresPlatformKind.CloudSql && Settings.Endpoints.Count > 0 && !HasRemoteHost;

    /// <summary>The sweep's one read of it, shared by every check and the page that ask first (<see cref="HealthCheckContextBase.Shared{T}" />).</summary>
    /// <param name="context">The sweep's context.</param>
    public static Task<ConnectionFacts> SharedAsync(HealthCheckContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Shared(ConnectionObservedQueries.FactsKey, token => ReadAsync(context, token));
    }

    /// <summary>Reads the database's settings and what the server saw.</summary>
    /// <param name="context">The sweep's context.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public static async Task<ConnectionFacts> ReadAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        IProcessEnvironment environment = context.Services.GetService<IProcessEnvironment>() ?? ProcessEnvironment.Instance;

        // The connection string lives in these locals and nowhere else.
        string? connectionString = context.Target.DataSource?.ConnectionString;
        IReadOnlyList<string> optionNames = NpgsqlSettingsReader.OptionNames(connectionString, environment);
        string? identity = ConnectionPoolSiblings.IdentityOf(connectionString);

        (ConnectionObserved? observed, string? notRead, ExceptionDispatchInfo? failure) = await ReadObservedAsync(context, optionNames, cancellationToken).ConfigureAwait(false);
        PostgresPlatform platform = await ReadPlatformAsync(context).ConfigureAwait(false);

        ConnectionReadContext read = new()
        {
            Environment = environment,
            ServerSettingNames = observed?.KnownOptionNames,
            Platform = platform.Kind,
            Observed = observed,
        };

        ConnectionSettings settings = NpgsqlSettingsReader.Read(connectionString, read);
        connectionString = null;

        ConnectionSessionStatistics? sessions = settings.Readable && !settings.Values.Pooling
            ? await ReadSessionsAsync(context, cancellationToken).ConfigureAwait(false)
            : null;

        return new ConnectionFacts
        {
            Settings = settings,
            ReadAt = context.Now,
            Observed = observed,
            ObservedNotRead = notRead,
            ObservedFailure = failure,
            Platform = platform,
            Sessions = sessions,
            Siblings = identity is null ? null : await ObserveSiblingsAsync(context, identity, cancellationToken).ConfigureAwait(false),
            SiblingsNotObserved = identity is null ? NoIdentityReason : null,
        };
    }

    private static async Task<(ConnectionObserved? Observed, string? NotRead, ExceptionDispatchInfo? Failure)> ReadObservedAsync(
        HealthCheckContext context,
        IReadOnlyList<string> optionNames,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<ConnectionObserved> rows = await context.Sql
                .QueryAsync(ConnectionObservedQueries.Observed(optionNames), MapObserved, cancellationToken)
                .ConfigureAwait(false);

            if (rows.Count != 1)
            {
                return (null, "the server answered " + rows.Count.ToString(CultureInfo.InvariantCulture) + " rows to the connection read", null);
            }

            // The parameters the server reported at start-up are on the open connection already: no statement.
            IReadOnlyDictionary<string, string> reported = await context.Sql
                .ReportedParametersAsync(cancellationToken)
                .ConfigureAwait(false);

            return (rows[0] with { ReportedParameters = reported }, null, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (exception is HealthSweepRuleException)
            {
                throw;
            }

            // Postgres answered a statement with an error of its own: the database was reached, and the settings stand on their own.
            // Anything else - no connection, a disposed data source, a timeout, a login the server refused (a PostgresException too,
            // raised while the connection opened and marked so) - is the server not answering, which the checks must not read as a
            // database in good order.
            return (
                null,
                "the connection read failed (" + (PostgresOf(exception) is { } postgres ? "SQLSTATE " + postgres.SqlState : exception.GetType().Name) + ")",
                ServerDidNotAnswer(exception) ? ExceptionDispatchInfo.Capture(exception) : null);
        }
    }

    private static PostgresException? PostgresOf(Exception exception) => exception as PostgresException ?? exception.InnerException as PostgresException;

    /// <summary>
    /// Whether the server never answered the read: anything but a Postgres error to a statement. A login the server refused
    /// (28P01, 28000, 3D000, 53300, 57P03) is a <see cref="PostgresException" /> too - Npgsql raises it from the connection's
    /// open - and is marked as a connection failure by <c>PostgresFailure.OpenAsync</c>, so it is told from a statement's error
    /// (42501, a missing grant) by that mark.
    /// </summary>
    /// <param name="exception">What the connection read threw.</param>
    internal static bool ServerDidNotAnswer(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return PostgresOf(exception) is null || PostgresFailure.IsConnectionFailure(exception);
    }

    private static async Task<PostgresPlatform> ReadPlatformAsync(HealthCheckContext context)
    {
        try
        {
            return (await PostgresServerFacts.SharedAsync(context).ConfigureAwait(false)).Platform;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return PostgresPlatform.SelfHosted;
        }
    }

    private static async Task<ConnectionSessionStatistics?> ReadSessionsAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<ConnectionSessionStatistics> rows = await context.Sql
                .QueryAsync(
                    ConnectionObservedQueries.Sessions(),
                    static reader => new ConnectionSessionStatistics(
                        reader.IsDBNull(0) ? null : reader.GetInt64(0),
                        reader.IsDBNull(1) ? null : reader.GetDouble(1),
                        reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2)),
                    cancellationToken)
                .ConfigureAwait(false);

            return rows.Count == 1 ? rows[0] : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException && exception is not HealthSweepRuleException)
        {
            return null;
        }
    }

    private static async Task<ConnectionPoolSiblings?> ObserveSiblingsAsync(HealthCheckContext context, string identity, CancellationToken cancellationToken)
    {
        if (context.Services.GetService<SessionPoolObserver>() is not { } observer)
        {
            return null;
        }

        IReadOnlyList<NpgsqlPoolReading> readings;

        try
        {
            using SessionPoolLease lease = observer.Lease();
            readings = lease.Read();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }

        // Only the pools whose name is not a connection string need a data source to be told apart (issue #56); the lease is
        // given back before the studio's sources are asked, which may wait on a host.
        HashSet<string> named = ConnectionPoolSiblings.NamedPools(readings);
        NamedPoolIdentification? identified = null;

        if (named.Count > 0)
        {
            identified = await NamedPoolIdentities.ReadAsync(context, named, cancellationToken).ConfigureAwait(false);
        }

        string? ownPoolName = context.Target.NpgsqlDataSource() is { } own ? NamedPoolIdentities.NameOf(own) : null;

        return ConnectionPoolSiblings.Count(identity, readings, identified?.Identities, identified?.CutOff ?? false, ownPoolName);
    }

    private static ConnectionObserved MapObserved(NpgsqlDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        Text(reader, 3),
        reader.IsDBNull(4) ? null : reader.GetInt32(4),
        reader.GetBoolean(5),
        Text(reader, 6),
        Text(reader, 7),
        Text(reader, 8),
        Text(reader, 9),
        Long(reader, 10),
        Long(reader, 11),
        Long(reader, 12),
        Long(reader, 13),
        Text(reader, 14),
        reader.IsDBNull(15) ? null : reader.GetBoolean(15),
        Text(reader, 16),
        Text(reader, 17),
        reader.IsDBNull(18) ? null : reader.GetInt32(18),
        reader.IsDBNull(19) ? null : reader.GetBoolean(19),
        reader.IsDBNull(20) ? null : reader.GetBoolean(20),
        new HashSet<string>(reader.IsDBNull(21) ? [] : reader.GetFieldValue<string[]>(21), StringComparer.OrdinalIgnoreCase))
    {
        ClientAddress = Text(reader, 22),
    };

    private static string? Text(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static long? Long(NpgsqlDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
}
