using DataStudio.Postgres.Services.Sources;
using DataStudio.Database.Services.Sources;
using DataStudio.Postgres.Services.Connection;

using Npgsql;

namespace DataStudio.Postgres.Services.Database;

/// <summary>
/// What a database's own connection pool is configured to be, read from its <c>NpgsqlDataSource</c>'s
/// connection string - without opening a connection.
/// </summary>
/// <param name="Pooling">Whether the data source pools at all (<c>Pooling=false</c> opens a physical connection each time).</param>
/// <param name="MaxPoolSize">Its <c>Max Pool Size</c>: Npgsql's default is 100.</param>
/// <param name="ServerKey">
/// The server it points at, as <c>host:port</c> in lower case - what C02 groups a store's databases by. Two
/// spellings of one server ("localhost" and "127.0.0.1") are two keys, which errs towards a smaller sum.
/// </param>
/// <param name="DatabaseName">The Postgres database it connects to.</param>
internal sealed record DatabasePoolSettings(bool Pooling, int MaxPoolSize, string ServerKey, string? DatabaseName)
{
    /// <summary>
    /// The role its connection string logs in as (<c>Username</c>), or <see langword="null" /> when it names none - Npgsql then
    /// takes it from <c>PGUSER</c> or the operating system's user at connect time, one answer for the whole process.
    /// </summary>
    public string? Username { get; init; }

    /// <summary>
    /// The pool settings of <paramref name="database" />, or <see langword="null" /> when its data source is not
    /// one the studio can read (a source that exposes no <see cref="IStudioDatabase.DataSource" />, or a
    /// connection string Npgsql will not parse).
    /// </summary>
    /// <remarks>
    /// <see cref="IStudioDatabase.DataSource" /> is the data source every connection of that database comes from -
    /// for a Marten store, Weasel's <c>PostgresqlDatabase.DataSource</c>, which the async daemon's leadership lock
    /// uses too (<c>ProjectionCoordinator</c> builds its <c>AdvisoryLock</c> on the same <c>DataSource</c>, read at
    /// Marten V9.39.0). Its <see cref="NpgsqlDataSource.ConnectionString" /> is the connection string without the
    /// password, unless <c>Persist Security Info</c> is on; it is parsed here and never kept.
    /// </remarks>
    public static DatabasePoolSettings? Of(IStudioDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        if (database.NpgsqlDataSource() is not { } dataSource)
        {
            return null;
        }

        try
        {
            NpgsqlConnectionStringBuilder settings = new(dataSource.ConnectionString);

            return new DatabasePoolSettings(
                settings.Pooling,
                settings.MaxPoolSize,
                ((settings.Host ?? string.Empty) + ":" + settings.Port.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .ToLowerInvariant(),
                settings.Database)
            {
                Username = string.IsNullOrEmpty(settings.Username) ? null : settings.Username,
            };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether <paramref name="poolName" /> - Npgsql's pool name tag, <c>pool.name</c> (from Npgsql 10
    /// <c>db.client.connection.pool.name</c>) - is <paramref name="database" />'s
    /// pool. Npgsql names a data source after its connection string unless the host gave it a name of its own
    /// (<c>NpgsqlDataSourceBuilder.Name</c>, which Npgsql keeps internal), and reports its pool under that name (issue #86).
    /// </summary>
    /// <remarks>
    /// The data source's own name when it has one, and its connection string otherwise - the way C18 identifies a named pool since #56,
    /// through the one reader of the name (<see cref="NamedPoolIdentities.NameOf" />), applied to the data source the studio reads
    /// through. Two data sources with one connection string and different names are two pools, and are told apart by it. A name that
    /// cannot be read (a Npgsql that renamed the property) is the connection string, which is what Npgsql reports for an unnamed one.
    /// </remarks>
    public static bool IsPoolOf(IStudioDatabase database, string poolName)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(poolName);

        return database.NpgsqlDataSource() is { } dataSource
            && string.Equals(NamedPoolIdentities.NameOf(dataSource) ?? dataSource.ConnectionString, poolName, StringComparison.Ordinal);
    }
}
