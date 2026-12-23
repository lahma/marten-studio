namespace DataStudio.Database.Services;

/// <summary>
/// A read a visitor asks for on a page that otherwise reads by itself (a measurement), beside the page's <see cref="ScopedRead{TRead}" />: one at a time, never repeated
/// by a refresh or a change of scope, its answer kept while the visitor stays on the scope, and its failure the page's. It is costly, so leaving the scope ends it.
/// </summary>
/// <typeparam name="TAnswer">What the read answers.</typeparam>
internal sealed class AskedRead<TAnswer>
    where TAnswer : class
{
    private readonly Func<Task> render;
    private CancellationTokenSource? current;

    /// <param name="render">The page's request to be drawn again.</param>
    public AskedRead(Func<Task> render)
    {
        ArgumentNullException.ThrowIfNull(render);

        this.render = render;
    }

    /// <summary>Whether a read runs now, for the active scope.</summary>
    public bool Running => current is not null;

    /// <summary>The latest answer for the active scope, or <see langword="null" />.</summary>
    public TAnswer? Answer { get; private set; }

    /// <summary>Drops the answer and cancels a read that runs: the page calls it when the selector leaves the scope, and the next one can be measured at once.</summary>
    public void Forget()
    {
        Answer = null;

        CancellationTokenSource? left = current;
        current = null;
        left?.Cancel();
    }

    /// <summary>Asks, unless a read is running already: a second press does nothing.</summary>
    /// <typeparam name="TRead">What the page's own read answers.</typeparam>
    /// <param name="reading">The page's read, whose rules the answer follows.</param>
    /// <param name="ask">The read, for the active scope.</param>
    public async Task RunAsync<TRead>(ScopedRead<TRead> reading, Func<StudioScope, CancellationToken, Task<TAnswer>> ask)
        where TRead : class
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(ask);

        if (Running)
        {
            return;
        }

        using CancellationTokenSource mine = new();
        current = mine;
        await render();

        try
        {
            await reading.ReadAlsoAsync(
                async (scope, token) =>
                {
                    using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(token, mine.Token);
                    return await ask(scope, either.Token);
                },
                answer => Answer = answer,
                () => current == mine);
        }
        finally
        {
            if (current == mine)
            {
                current = null;
                await render();
            }
        }
    }
}
