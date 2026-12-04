using DataStudio.Database.Services.Sources;

using Npgsql;

namespace DataStudio.Postgres.Services.Sources;

/// <summary>
/// The Postgres code's only way from the neutral database seam (<see cref="IStudioDatabase" />) to Npgsql.
/// </summary>
internal static class PostgresStudioDatabase
{
    /// <summary>
    /// A new, unopened Npgsql connection to <paramref name="database" />. Every database a Postgres or Marten source hands out is an
    /// Npgsql one, so the cast cannot fail there.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <param name="usage">Which pool, where the source tells them apart.</param>
    public static NpgsqlConnection CreateNpgsqlConnection(this IStudioDatabase database, StudioConnectionUsage usage) =>
        (NpgsqlConnection) database.CreateConnection(usage);

    /// <summary>The Npgsql data source behind <paramref name="database" />, or <see langword="null" /> when it exposes none.</summary>
    /// <param name="database">The database.</param>
    public static NpgsqlDataSource? NpgsqlDataSource(this IStudioDatabase database) => database.DataSource as NpgsqlDataSource;
}
