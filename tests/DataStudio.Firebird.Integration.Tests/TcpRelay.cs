using System.Net;
using System.Net.Sockets;

namespace DataStudio.Firebird.Integration.Tests;

/// <summary>
/// A TCP relay on this machine, so that a test can decide which server each connection of the studio's reaches, and when the server's side of it begins.
/// </summary>
internal sealed class TcpRelay : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stopped = new();
    private readonly Func<int, (string Host, int Port)> target;
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task accepting;
    private int accepted;
    private int open;
    private long answered;

    /// <param name="target">The server of the connection with this number; the first is 1.</param>
    /// <param name="held">Whether nothing goes to a server until <see cref="Release" />.</param>
    public TcpRelay(Func<int, (string Host, int Port)> target, bool held = false)
    {
        this.target = target;

        if (!held)
        {
            released.SetResult();
        }

        listener.Start();
        Port = ((IPEndPoint) listener.LocalEndpoint).Port;
        accepting = AcceptAsync();
    }

    /// <summary>The port the relay listens on.</summary>
    public int Port { get; }

    /// <summary>How many connections were made to the relay.</summary>
    public int Accepted => Volatile.Read(ref accepted);

    /// <summary>How many of them their client has not closed.</summary>
    public int Open => Volatile.Read(ref open);

    /// <summary>How many bytes the servers have sent.</summary>
    public long Answered => Interlocked.Read(ref answered);

    public void Release() => released.TrySetResult();

    public async ValueTask DisposeAsync()
    {
        await stopped.CancelAsync();
        listener.Stop();
        released.TrySetResult();
        await accepting;
        stopped.Dispose();
    }

    private async Task AcceptAsync()
    {
        List<Task> pumps = [];

        try
        {
            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync(stopped.Token);
                int number = Interlocked.Increment(ref accepted);
                Interlocked.Increment(ref open);
                pumps.Add(RelayAsync(client, number));
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }

        await Task.WhenAll(pumps);
    }

    private async Task RelayAsync(TcpClient client, int number)
    {
        try
        {
            using (client)
            using (TcpClient server = new())
            {
                await released.Task.WaitAsync(stopped.Token);
                (string host, int port) = target(number);
                await server.ConnectAsync(host, port, stopped.Token);

                NetworkStream near = client.GetStream();
                NetworkStream far = server.GetStream();
                Task up = near.CopyToAsync(far, stopped.Token);
                Task down = CountAsync(far, near);

                // The client's side closing is what ends a connection; a server that closes first is waited for by neither.
                await await Task.WhenAny(up, down);
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            Interlocked.Decrement(ref open);
        }
    }

    private async Task CountAsync(NetworkStream from, NetworkStream to)
    {
        byte[] buffer = new byte[16 * 1024];

        for (int read; (read = await from.ReadAsync(buffer, stopped.Token)) > 0;)
        {
            Interlocked.Add(ref answered, read);
            await to.WriteAsync(buffer.AsMemory(0, read), stopped.Token);
        }
    }
}
