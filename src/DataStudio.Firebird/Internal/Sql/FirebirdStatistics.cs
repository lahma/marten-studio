using System.Globalization;
using System.Text;

using DataStudio.Firebird.Services.Sources;

using FirebirdSql.Data.Services;

namespace DataStudio.Firebird.Internal.Sql;

/// <summary>What a measure asks the server: how big the database is, and then the statistics service's table and index statistics.</summary>
internal interface IFirebirdStatisticsRunner
{
    /// <summary>How big the database is, and where the server has it, read through the module's reader.</summary>
    /// <param name="database">A database of the module's.</param>
    Task<FirebirdDatabaseSize> SizeAsync(FirebirdDatabase database);

    /// <summary>
    /// Every line the statistics service writes for the data pages, index pages and record versions of <paramref name="settings" />' database. <b>It reads every page of
    /// the database and cannot be stopped</b>: the provider takes no cancel for it, so it ends when the server is done.
    /// </summary>
    /// <param name="settings">The database's settings, as the module read them.</param>
    Task<IReadOnlyList<string>> RunAsync(FirebirdConnectionSettings settings);
}

/// <summary><see cref="IFirebirdStatisticsRunner" /> over <see cref="FbStatistical" />, what <c>gstat</c> is, run by the server.</summary>
internal sealed class FirebirdStatisticsRunner(FirebirdReader reader) : IFirebirdStatisticsRunner
{
    /// <inheritdoc />
    public Task<FirebirdDatabaseSize> SizeAsync(FirebirdDatabase database) => reader.ReadAsync(database, FirebirdPageQueries.ReadSizeAsync, CancellationToken.None);

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> RunAsync(FirebirdConnectionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        List<string> lines = [];
        FbStatistical statistics = new(ConnectionString(settings))
        {
            Options = FbStatisticalFlags.DataPages | FbStatisticalFlags.IndexPages | FbStatisticalFlags.RecordVersionStatistics,
        };

        statistics.ServiceOutput += (_, output) => lines.Add(output.Message);
        await statistics.ExecuteAsync(CancellationToken.None).ConfigureAwait(false);

        return lines;
    }

    /// <summary>
    /// The service's connection string: the host, port, database and login of the settings the module reads through, how the wire is encrypted and compressed, the key of
    /// an encrypted database and the embedded engine's library, and nothing else of the application's. It holds the password, so it is never logged or shown.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <exception cref="FirebirdOpenException">The studio opens nothing with the settings, or a value of them is one no connection string can carry.</exception>
    internal static string ConnectionString(FirebirdConnectionSettings settings)
    {
        FirebirdReadConnectionString.Accept(settings);

        StringBuilder result = new();

        if (settings.Host.Length > 0)
        {
            FirebirdReadConnectionString.Append(result, "data source", settings.Host);
        }

        FirebirdReadConnectionString.Append(result, "port number", settings.Port.ToString(CultureInfo.InvariantCulture));

        if (settings.Database.Length > 0)
        {
            FirebirdReadConnectionString.Append(result, "initial catalog", settings.Database);
        }

        // The login and the wire as the studio's own connections take them, and no other keyword of theirs: the host and the database are the ones worked out above.
        foreach ((string key, string value) in settings.Kept())
        {
            if (key is "user id" or "password" or "role name" or "wire crypt" or "compression" or "crypt key" or "server type" or "client library")
            {
                FirebirdReadConnectionString.Append(result, key, value);
            }
        }

        // The embedded engine checks no password, and its services refuse to start without one.
        if (settings is { IsEmbedded: true, HasPassword: false })
        {
            FirebirdReadConnectionString.Append(result, "password", FirebirdEmbedded.PlaceholderPassword);
        }

        return result.ToString();
    }
}
