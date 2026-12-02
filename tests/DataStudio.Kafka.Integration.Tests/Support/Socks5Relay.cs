using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DataStudio.Kafka.Integration.Tests.Support;

/// <summary>
/// A minimal in-process SOCKS5 proxy (RFC 1928, with RFC 1929 user name and password when given), for the live tests that prove a builder callback's proxy reaches the cluster (370-D decision 5): it accepts a
/// CONNECT, dials the target itself and copies bytes both ways, and counts what it was asked, so a test can tell a connection that went through it from one that went around it. No package: sockets only.
/// </summary>
internal sealed class Socks5Relay : IAsyncDisposable
{
    private readonly object gate = new();
    private TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly int port;
    private readonly string? user;
    private readonly string? password;
    private readonly CancellationTokenSource stop = new();
    private readonly List<string> targets = [];
    private int connects;
    private int authFailures;

    /// <summary>Starts listening on a free loopback port.</summary>
    /// <param name="user">The user name the relay demands, or <see langword="null" /> for no authentication.</param>
    /// <param name="password">The password it demands.</param>
    public Socks5Relay(string? user = null, string? password = null)
    {
        this.user = user;
        this.password = password;
        listener.Start();
        port = ((IPEndPoint) listener.LocalEndpoint).Port;
        _ = Task.Run(() => AcceptAsync(listener));
    }

    /// <summary>The port the relay listens on, which it keeps across <see cref="Pause" /> and <see cref="Resume" />.</summary>
    public int Port => port;

    /// <summary>
    /// Stops accepting: a client that dials the port is refused at once, as if the proxy were down. A connection already relayed keeps its sockets, so a test that wants "no route but the relay" uses a client built after the pause.
    /// </summary>
    public void Pause()
    {
        lock (gate)
        {
            listener.Stop();
        }
    }

    /// <summary>Listens again on the same port, after <see cref="Pause" />.</summary>
    public void Resume()
    {
        lock (gate)
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            TcpListener fresh = listener;
            _ = Task.Run(() => AcceptAsync(fresh));
        }
    }

    /// <summary>How many CONNECT requests were made through the relay.</summary>
    public int Connects => Volatile.Read(ref connects);

    /// <summary>How many connections presented credentials the relay refused.</summary>
    public int AuthFailures => Volatile.Read(ref authFailures);

    /// <summary>The <c>host:port</c> of every CONNECT, as the client asked for it.</summary>
    public IReadOnlyList<string> Targets
    {
        get
        {
            lock (targets)
            {
                return [.. targets];
            }
        }
    }

    /// <summary>Stops listening; connections already relayed end with their sockets.</summary>
    public ValueTask DisposeAsync()
    {
        stop.Cancel();

        lock (gate)
        {
            listener.Stop();
        }

        stop.Dispose();
        return ValueTask.CompletedTask;
    }

    private static async Task<byte[]> ReadAsync(NetworkStream stream, int count, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[count];
        int read = 0;

        while (read < count)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read, count - read), cancellationToken).ConfigureAwait(false);

            if (n == 0)
            {
                throw new EndOfStreamException();
            }

            read += n;
        }

        return buffer;
    }

    private async Task AcceptAsync(TcpListener accepting)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient client = await accepting.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);
                _ = Task.Run(() => HandleAsync(client));
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // The relay was stopped.
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        try
        {
            using TcpClient held = client;
            NetworkStream stream = held.GetStream();
            CancellationToken token = stop.Token;
            byte[] hello = await ReadAsync(stream, 2, token).ConfigureAwait(false);
            byte[] methods = await ReadAsync(stream, hello[1], token).ConfigureAwait(false);
            byte method = user is null ? (byte) 0 : (byte) 2;

            if (!methods.Contains(method))
            {
                await stream.WriteAsync(new byte[] { 5, 0xFF }, token).ConfigureAwait(false);
                return;
            }

            await stream.WriteAsync(new byte[] { 5, method }, token).ConfigureAwait(false);

            if (user is not null && !await AuthenticatedAsync(stream, token).ConfigureAwait(false))
            {
                return;
            }

            byte[] request = await ReadAsync(stream, 4, token).ConfigureAwait(false);
            string host = request[3] switch
            {
                3 => Encoding.ASCII.GetString(await ReadAsync(stream, (await ReadAsync(stream, 1, token).ConfigureAwait(false))[0], token).ConfigureAwait(false)),
                1 => new IPAddress(await ReadAsync(stream, 4, token).ConfigureAwait(false)).ToString(),
                _ => new IPAddress(await ReadAsync(stream, 16, token).ConfigureAwait(false)).ToString(),
            };
            byte[] portBytes = await ReadAsync(stream, 2, token).ConfigureAwait(false);
            int port = (portBytes[0] << 8) | portBytes[1];

            Interlocked.Increment(ref connects);

            lock (targets)
            {
                targets.Add(host + ":" + port);
            }

            using TcpClient upstream = new();
            await upstream.ConnectAsync(host, port, token).ConfigureAwait(false);
            await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, token).ConfigureAwait(false);

            NetworkStream remote = upstream.GetStream();

            await Task.WhenAny(stream.CopyToAsync(remote, token), remote.CopyToAsync(stream, token)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A connection that ends, however it ends, ends this relay of it and nothing else.
        }
    }

    private async Task<bool> AuthenticatedAsync(NetworkStream stream, CancellationToken token)
    {
        byte[] version = await ReadAsync(stream, 2, token).ConfigureAwait(false);
        string name = Encoding.UTF8.GetString(await ReadAsync(stream, version[1], token).ConfigureAwait(false));
        int length = (await ReadAsync(stream, 1, token).ConfigureAwait(false))[0];
        string secret = Encoding.UTF8.GetString(await ReadAsync(stream, length, token).ConfigureAwait(false));
        bool accepted = name == user && secret == password;

        await stream.WriteAsync(new byte[] { 1, (byte) (accepted ? 0 : 1) }, token).ConfigureAwait(false);

        if (!accepted)
        {
            Interlocked.Increment(ref authFailures);
        }

        return accepted;
    }
}
