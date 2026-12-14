using System.Globalization;
using System.Text;

using Microsoft.Playwright;

namespace DataStudio.Marten.Integration.Tests.Browser;

/// <summary>
/// What a page's Blazor circuit (the <c>_blazor</c> WebSocket) sends and receives, counted by what the messages carry.
/// </summary>
/// <remarks>
/// <para>
/// Blazor Server speaks SignalR with MessagePack, so a frame is binary and the hub method it calls is a string inside it, and a frame may hold several messages. Counted
/// by occurrence: <c>DispatchEventAsync</c> (the browser telling the server that an event happened, sent: the cost a key press must not have when the page does nothing
/// for it), <c>JS.RenderBatch</c> (the server's drawing, received) and <c>OnRenderCompleted</c> (the browser's acknowledgement of a batch, sent). The keep-alive ping is a
/// 3-byte frame that carries none of the three names, so it is never taken for a dispatch.
/// </para>
/// <para>
/// <b>No waiting for a quiet period.</b> A gesture ends with a sentinel that is certain to dispatch and to render, and is read once every batch received has been acknowledged
/// (a condition, not a delay). The sentinel's own cost is the same with and without the keys before it, so the keys' cost is the difference between two such readings
/// (<see cref="Totals.Minus" />), the second taken with no key pressed at all.
/// </para>
/// </remarks>
internal sealed class CircuitTraffic
{
    private readonly List<(Direction Direction, int Dispatches, int Batches, int Acknowledgements, int Length)> frames = [];
    private readonly Lock gate = new();

    /// <summary>Starts listening to every circuit socket the page opens from now on. Call it before the page navigates.</summary>
    public static CircuitTraffic Attach(IPage page)
    {
        CircuitTraffic traffic = new();

        page.WebSocket += (_, socket) =>
        {
            if (!socket.Url.Contains("_blazor", StringComparison.Ordinal))
            {
                return;
            }

            socket.FrameSent += (_, frame) => traffic.Add(Direction.Sent, frame);
            socket.FrameReceived += (_, frame) => traffic.Add(Direction.Received, frame);
        };

        return traffic;
    }

    /// <summary>Forgets what has been seen.</summary>
    public void Reset()
    {
        lock (gate)
        {
            frames.Clear();
        }
    }

    /// <summary>What has been seen since <see cref="Reset" />, once every render batch received has been acknowledged.</summary>
    public async Task<Totals> SettledAsync()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));

        while (true)
        {
            Totals now = Read();

            if (now.BatchesReceived > 0 && now.AcknowledgementsSent >= now.BatchesReceived)
            {
                return now;
            }

            timeout.Token.ThrowIfCancellationRequested();
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
        }
    }

    private Totals Read()
    {
        lock (gate)
        {
            return new Totals(
                FramesSent: frames.Count(static x => x.Direction == Direction.Sent),
                DispatchesSent: frames.Where(static x => x.Direction == Direction.Sent).Sum(static x => x.Dispatches),
                AcknowledgementsSent: frames.Where(static x => x.Direction == Direction.Sent).Sum(static x => x.Acknowledgements),
                FramesReceived: frames.Count(static x => x.Direction == Direction.Received),
                BatchesReceived: frames.Where(static x => x.Direction == Direction.Received).Sum(static x => x.Batches),
                BytesReceived: frames.Where(static x => x.Direction == Direction.Received).Sum(static x => (long) x.Length));
        }
    }

    private void Add(Direction direction, IWebSocketFrame frame)
    {
        byte[] bytes = frame.Binary ?? Encoding.UTF8.GetBytes(frame.Text ?? string.Empty);
        string text = Encoding.Latin1.GetString(bytes);

        lock (gate)
        {
            frames.Add((direction, Count(text, "DispatchEventAsync"), Count(text, "JS.RenderBatch"), Count(text, "OnRenderCompleted"), bytes.Length));
        }
    }

    private static int Count(string text, string token)
    {
        int count = 0;

        for (int at = text.IndexOf(token, StringComparison.Ordinal); at >= 0; at = text.IndexOf(token, at + token.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private enum Direction
    {
        Sent,
        Received,
    }

    /// <summary>What the circuit carried.</summary>
    /// <param name="FramesSent">Frames the browser sent.</param>
    /// <param name="DispatchesSent">Event dispatches among them.</param>
    /// <param name="AcknowledgementsSent">Render batches the browser acknowledged.</param>
    /// <param name="FramesReceived">Frames the browser received.</param>
    /// <param name="BatchesReceived">Render batches among them.</param>
    /// <param name="BytesReceived">Their size.</param>
    public readonly record struct Totals(
        int FramesSent,
        int DispatchesSent,
        int AcknowledgementsSent,
        int FramesReceived,
        int BatchesReceived,
        long BytesReceived)
    {
        /// <summary>What this carried beyond <paramref name="baseline" />.</summary>
        /// <param name="baseline">The same gesture without the keys.</param>
        public Totals Minus(Totals baseline) => new(
            FramesSent - baseline.FramesSent,
            DispatchesSent - baseline.DispatchesSent,
            AcknowledgementsSent - baseline.AcknowledgementsSent,
            FramesReceived - baseline.FramesReceived,
            BatchesReceived - baseline.BatchesReceived,
            BytesReceived - baseline.BytesReceived);

        /// <summary>The line the report quotes.</summary>
        public override string ToString() =>
            string.Create(CultureInfo.InvariantCulture, $"frames sent {FramesSent} (event dispatches {DispatchesSent}, render acknowledgements {AcknowledgementsSent}); frames received {FramesReceived} ({BatchesReceived} render batches), bytes received {BytesReceived}");
    }
}
