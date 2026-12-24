using System.Collections.Concurrent;
using FirebirdSql.Data.FirebirdClient;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// An application's own listener for the events of a database, with the provider's <see cref="FbRemoteEvent" />: the module never listens. It needs a server that
/// publishes its events' port (<see cref="OwnFirebird" />).
/// </summary>
/// <remarks>
/// After each event the provider asks for the next one by itself, on the connection the caller's calls use and with nothing between the two, so a call made meanwhile
/// can wait for ever for an answer the other one read (FirebirdSQL/NETProvider pull request 1311). <c>CancelEventsAsync</c> right after an event did. So nothing is
/// called on the listener once it listens, but to dispose it, and no wait here is without an end.
/// </remarks>
internal sealed class EventListener : IAsyncDisposable
{
    private const string Marker = "studio_done";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, int> heard = new(StringComparer.Ordinal);
    private readonly string connectionString;
    private readonly FbRemoteEvent listener;
    private int markers;

    private EventListener(string connectionString)
    {
        this.connectionString = connectionString;
        listener = new FbRemoteEvent(connectionString);
        listener.RemoteEventCounts += (_, posted) => heard.AddOrUpdate(posted.Name, posted.Counts, (_, count) => count + posted.Counts);
    }

    /// <summary>Starts to listen for <paramref name="name" />.</summary>
    /// <param name="connectionString">The database, and the login that listens and posts the marker.</param>
    /// <param name="name">The event.</param>
    public static async Task<EventListener> ListenAsync(string connectionString, string name)
    {
        EventListener started = new(connectionString);

        try
        {
            await started.listener.OpenAsync().WaitAsync(Patience);
            await started.listener.QueueEventsAsync([name, Marker]).WaitAsync(Patience);
        }
        catch
        {
            await started.DisposeAsync();
            throw;
        }

        return started;
    }

    /// <summary>
    /// How often <paramref name="name" /> was posted until now. Events come in the order they were posted, so a marker posted now comes after all of them.
    /// </summary>
    /// <param name="name">The event.</param>
    public async Task<int> CountAsync(string name)
    {
        await FirebirdServer.ExecuteAsync(connectionString, "execute block as begin post_event '" + Marker + "'; end").WaitAsync(Patience);
        markers++;

        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(50));
        using CancellationTokenSource patience = new(Patience);

        while (heard.GetValueOrDefault(Marker) < markers)
        {
            await timer.WaitForNextTickAsync(patience.Token);
        }

        return heard.GetValueOrDefault(name);
    }

    /// <summary>Ends the connection.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await listener.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            // The provider's own request took the answer (see above). The connection ends with the test's server.
        }
    }
}
