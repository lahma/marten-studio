using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

using Npgsql;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Health;
using DataStudio.Postgres.Services.Settings;
using DataStudio.Postgres.Services.Sources;

namespace DataStudio.Postgres.Services.Postgres;

/// <summary>What the Overview shows of a database's server: its version and platform, or why there is none.</summary>
/// <param name="Facts">The server's version and platform, when they were read.</param>
/// <param name="Failure">Why they could not be, in a sentence for the page.</param>
internal sealed record PostgresServerRead(PostgresServerFacts? Facts, string? Failure);

/// <summary>Reads the server behind a scope for the Postgres module's Overview.</summary>
internal interface IPostgresServerReader
{
    /// <summary>
    /// The server's version and platform for <paramref name="scope" />'s database - asked of the source policy with no tenant, the
    /// <c>Database</c> gate and the question Database › Connection asks. Never throws but for cancellation and a refused scope.
    /// </summary>
    /// <param name="scope">The visitor's scope.</param>
    /// <param name="refresh">Read again whatever is remembered: the page's Refresh.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="StudioNotAuthorizedException">The visitor may not have the scope.</exception>
    Task<PostgresServerRead> ReadAsync(StudioScope scope, bool refresh = false, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="IPostgresServerReader" />: S01's own statement (<see cref="HealthServerQueries.Platform" />, a catalog read
/// that locks nothing it lists) in a read-only transaction under the studio's timeout and role, mapped by the same
/// detector the health checks use.
/// </summary>
/// <remarks>
/// Scoped: what it remembers is this circuit's, the way the Marten module's store overview remembers a store's version. A
/// version read is remembered until the page asks for a refresh; a failure only for <c>HealthInterval</c>, so a page that
/// polls does not ask an unreachable server again on every tick, and the server is asked again once it may be back -
/// event 9214, throttled across circuits.
/// </remarks>
internal sealed class PostgresServerReader : IPostgresServerReader
{
    private readonly StudioSourceResolver resolver;
    private readonly IStudioSettings settings;
    private readonly ILogger<PostgresServerReader> logger;
    private readonly StudioLogThrottle? throttle;
    private readonly TimeProvider timeProvider;
    private readonly Func<IStudioDatabase, CancellationToken, Task<PostgresServerFacts>> readFacts;
    private readonly ConcurrentDictionary<string, (PostgresServerRead Read, DateTimeOffset At)> read = new(StringComparer.OrdinalIgnoreCase);

    public PostgresServerReader(
        StudioSourceResolver resolver,
        IStudioSettings settings,
        ILogger<PostgresServerReader> logger,
        StudioLogThrottle? throttle = null,
        TimeProvider? timeProvider = null)
        : this(resolver, settings, logger, throttle, timeProvider, null)
    {
    }

    /// <summary>A reader whose server read a test replaces.</summary>
    internal PostgresServerReader(
        StudioSourceResolver resolver,
        IStudioSettings settings,
        ILogger<PostgresServerReader> logger,
        StudioLogThrottle? throttle,
        TimeProvider? timeProvider,
        Func<IStudioDatabase, CancellationToken, Task<PostgresServerFacts>>? readFacts)
    {
        this.resolver = resolver;
        this.settings = settings;
        this.logger = logger;
        this.throttle = throttle;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.readFacts = readFacts ?? ReadAsync;
    }

    /// <inheritdoc />
    public async Task<PostgresServerRead> ReadAsync(StudioScope scope, bool refresh = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        ResolvedSource resolved = await resolver.ResolveAsync(scope with { TenantId = null }, null, cancellationToken).ConfigureAwait(false);
        string key = resolved.Source.Key + "|" + resolved.Target.Identity;
        DateTimeOffset now = timeProvider.GetUtcNow();

        if (!refresh
            && read.TryGetValue(key, out (PostgresServerRead Read, DateTimeOffset At) known)
            && (known.Read.Facts is not null || now - known.At < settings.EffectiveHealthInterval))
        {
            return known.Read;
        }

        PostgresServerRead answer;

        try
        {
            answer = new PostgresServerRead(await readFacts(resolved.Target, cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogLevel level = StudioLogThrottle.LevelOrWarning(
                throttle, "Store.PostgresVersion", resolved.Source.Key, resolved.Target.Identity, StudioLogThrottle.KindOf(exception));
            logger.PostgresVersionUnreadable(level, exception, resolved.Source.Key);

            answer = new PostgresServerRead(null, "The server's version could not be read: " + StudioHostFailure.Words(exception, PostgresText.Instance, StudioLog.PostgresVersionUnreadableEvent));
        }

        read[key] = (answer, now);
        return answer;
    }

    private async Task<PostgresServerFacts> ReadAsync(IStudioDatabase database, CancellationToken cancellationToken)
    {
        ReadOnlySqlSession session = new(new ReadOnlySqlOptions
        {
            StatementTimeout = settings.QueryTimeout,
            Role = settings.SqlConsoleRole,
        });

        // A little past the server-side statement_timeout, which is what should fire: it produces 57014 with a message,
        // where a client-side timeout only breaks the connection.
        int commandTimeout = (int) Math.Ceiling(settings.QueryTimeout.TotalSeconds) + 5;

        await using NpgsqlConnection connection = database.CreateNpgsqlConnection(StudioConnectionUsage.Read);
        await PostgresFailure.OpenAsync(connection, cancellationToken).ConfigureAwait(false);

        ServerPlatformRow row = await session
            .InTransactionAsync(
                connection,
                (transaction, token) => OverviewServerQueries.ReadPlatformAsync(connection, transaction, commandTimeout, token),
                cancellationToken)
            .ConfigureAwait(false);

        PostgresPlatformMarkers markers = new(row.RdsSettings, row.AuroraVersionFunction, row.AuroraSettings, row.AzureExtensions, row.CloudSqlSettings, row.NeonSuperuserRole);
        PostgresPlatform platform = PostgresPlatform.Detect(markers, DataSourceEndpoints.Of(database)?.Hosts ?? []);
        // The instance an Aurora server names is database-wide information (D29), and this read is S01's, at the scope
        // policy alone: the Overview shows it from the Health report, through the database-wide gate, never from here.
        return new PostgresServerFacts(DateTimeOffset.UtcNow, row.VersionNumber, row.Version, platform)
        {
            InRecovery = row.InRecovery,
            StartedAt = row.StartedAt,
        };
    }
}
