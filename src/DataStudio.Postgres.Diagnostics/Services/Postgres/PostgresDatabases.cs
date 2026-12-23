using System.Data.Common;

using Npgsql;

using DataStudio.Postgres.Internal.Sql;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Postgres.Services.Postgres;

/// <summary>
/// One PostgreSQL database reached through the application's own <see cref="NpgsqlDataSource" />, named by its source:
/// a DI or <c>AddDataSource</c> source's registration name, or the name a host's <see cref="IPostgresDatabaseSource" />
/// lists it under (the design's identity amendment).
/// </summary>
/// <remarks>
/// <para>
/// <b>Never disposed here.</b> The data source is the application's; the studio opens connections from it and closes
/// them, and that is all. A record, so that two wrappers of one data source under one name are equal and a
/// <see cref="ResolvedSource" /> keeps value equality.
/// </para>
/// <para>
/// <see cref="Name" /> and <see cref="Server" /> are read from the data source's connection string, which Npgsql hands
/// back without the password unless <c>Persist Security Info</c> is set - and neither is ever a credential: the database
/// falls back to the user name, as Postgres does, and a multi-host string keeps Npgsql's comma list.
/// </para>
/// </remarks>
/// <param name="Identity">The source-defined identity.</param>
/// <param name="DataSource">The application's data source.</param>
internal sealed record DataSourceDatabase(string Identity, NpgsqlDataSource DataSource) : IStudioDatabase
{
    /// <summary>
    /// Issue #44: the studio's share of this data source's pool, as the source provider registered it - or, when nobody did,
    /// whatever this process's studio configured (<see cref="StudioConnectionPools.Of" />).
    /// </summary>
    public StudioConnectionPool? Pool { get; init; }

    private readonly (string Name, string Server) endpoint = Describe(DataSource);

    /// <inheritdoc />
    public string Name => endpoint.Name;

    /// <inheritdoc />
    public string Server => endpoint.Server;

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// One pool for both usages: a plain data source does not tell a read replica from the primary, and a multi-host one
    /// is not re-targeted - what answered is what a server read reports.
    /// </para>
    /// <para>
    /// Metered, open to close, for the studio's cost line (<see cref="StudioConnectionMeter" />, W5-Q1): every statement
    /// the studio issues here runs on a connection from this.
    /// </para>
    /// </remarks>
    public NpgsqlConnection CreateConnection(StudioConnectionUsage usage) =>
        StudioConnectionMeter.Attach(DataSource.CreateConnection(), pool: Pool ?? StudioConnectionPools.Of(DataSource));

    /// <inheritdoc />
    DbConnection IStudioDatabase.CreateConnection(StudioConnectionUsage usage) => CreateConnection(usage);

    /// <inheritdoc />
    DbDataSource? IStudioDatabase.DataSource => DataSource;

    private static (string Name, string Server) Describe(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        try
        {
            NpgsqlConnectionStringBuilder settings = new(dataSource.ConnectionString);
            return (settings.Database ?? settings.Username ?? string.Empty, settings.Host ?? string.Empty);
        }
        catch (ArgumentException)
        {
            return (string.Empty, string.Empty);
        }
    }
}
