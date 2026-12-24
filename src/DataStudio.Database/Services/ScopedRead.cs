namespace DataStudio.Database.Services;

/// <summary>
/// What a page reads once for its scope: nothing during the static prerender, then one read once the page is interactive, again on Refresh and whenever the scope
/// selector moves. An answer, or a failure, for a scope the visitor has since left is dropped, a failure is a sentence on the page, and nothing more is read once the
/// page is gone. A page holds one of these rather than deriving from a base page, because Razor compiles a page as a public class, which cannot derive from a generic
/// base over an internal read. A page that polls is <c>StudioLiveUpdates</c>', not this.
/// </summary>
/// <remarks>
/// Like <see cref="StudioState" />, it stays on its caller's dispatcher: no await here lets go of the caller's context.
/// </remarks>
/// <typeparam name="TRead">What one read answers.</typeparam>
internal sealed class ScopedRead<TRead> : IAsyncDisposable
    where TRead : class
{
    private readonly StudioState state;
    private readonly PageFailures failures;
    private readonly Func<StudioScope, CancellationToken, Task<TRead?>> read;
    private readonly Func<Task> render;
    private readonly Action? scopeLeft;
    private readonly CancellationTokenSource cancellation = new();

    private bool initializing;
    private bool disposed;
    private long latest;

    /// <param name="state">The circuit's scope selector.</param>
    /// <param name="failures">What says a failure on the page, and logs it.</param>
    /// <param name="read">The page's read, for one scope.</param>
    /// <param name="render">The page's request to be drawn again.</param>
    /// <param name="scopeLeft">What else the page holds for a scope and drops when the selector leaves it.</param>
    public ScopedRead(StudioState state, PageFailures failures, Func<StudioScope, CancellationToken, Task<TRead?>> read, Func<Task> render, Action? scopeLeft = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(failures);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(render);

        this.state = state;
        this.failures = failures;
        this.read = read;
        this.render = render;
        this.scopeLeft = scopeLeft;

        state.ScopeChanged += OnScopeChangedAsync;
    }

    /// <summary>The latest answer for the active scope, or <see langword="null" /> before there is one.</summary>
    public TRead? Value { get; private set; }

    /// <summary>Why the latest read failed, in the words a page may say (<see cref="PageFailures" />), or <see langword="null" />.</summary>
    public string? Error { get; private set; }

    /// <summary>Whether the page is interactive and has begun to read.</summary>
    public bool Started { get; private set; }

    /// <summary>Whether the latest read is still running.</summary>
    public bool Busy { get; private set; }

    /// <summary>The first read, once the page is interactive: the page calls it from <c>OnAfterRenderAsync</c>.</summary>
    /// <param name="firstRender">What <c>OnAfterRenderAsync</c> was given.</param>
    public async Task StartAsync(bool firstRender)
    {
        if (!firstRender || Started || disposed)
        {
            return;
        }

        Started = true;

        // While the selector is being filled it may say the scope moved: the read below is for that scope, so the event reads nothing.
        initializing = true;

        try
        {
            await state.EnsureInitializedAsync(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            Error = Said(exception);
            await RenderAsync();
            return;
        }
        finally
        {
            initializing = false;
        }

        await LoadAsync();
    }

    /// <summary>Reads again for the active scope; nothing before the page is interactive.</summary>
    public Task RefreshAsync() => Started ? LoadAsync() : Task.CompletedTask;

    /// <summary>
    /// A second read of the page, which the visitor starts (a measurement): the same rules, but it is not repeated by a refresh or a change of scope, its answer goes
    /// to <paramref name="take" />, and its failure is the page's <see cref="Error" />. The page says that it is running and draws itself around it.
    /// </summary>
    /// <typeparam name="TOther">What the second read answers.</typeparam>
    /// <param name="other">The read, for the active scope.</param>
    /// <param name="take">Keeps the answer, when the visitor is still on its scope.</param>
    /// <param name="wanted">What else must hold when it answers or fails for that to be kept, or <see langword="null" /> for nothing.</param>
    public async Task ReadAlsoAsync<TOther>(Func<StudioScope, CancellationToken, Task<TOther>> other, Action<TOther> take, Func<bool>? wanted = null)
    {
        ArgumentNullException.ThrowIfNull(other);
        ArgumentNullException.ThrowIfNull(take);

        if (state.ActiveScope is not { } scope || disposed)
        {
            return;
        }

        await AskAsync(token => other(scope, token), () => state.ActiveScope == scope && wanted?.Invoke() != false, take);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (!disposed)
        {
            disposed = true;
            state.ScopeChanged -= OnScopeChangedAsync;

            // The token source is cancelled and then left to the collector: a read still in flight observes the cancellation, and disposing under it would make its token throw.
            cancellation.Cancel();
        }

        return ValueTask.CompletedTask;
    }

    private async Task OnScopeChangedAsync()
    {
        if (initializing)
        {
            return;
        }

        scopeLeft?.Invoke();
        Value = null;
        Error = null;

        if (Started)
        {
            await LoadAsync();
        }
        else
        {
            await RenderAsync();
        }
    }

    private async Task LoadAsync()
    {
        if (disposed)
        {
            return;
        }

        StudioScope? scope = state.ActiveScope;

        // The latest read wins: an earlier one that answers late, for this scope or another, says nothing and does not end the busy state.
        long load = ++latest;
        Busy = true;
        await RenderAsync();

        try
        {
            await AskAsync(
                token => scope is null ? Task.FromResult<TRead?>(null) : read(scope, token),
                () => load == latest && state.ActiveScope == scope,
                answer =>
                {
                    Value = answer;
                    Error = null;
                });
        }
        finally
        {
            if (load == latest)
            {
                Busy = false;
            }

            await RenderAsync();
        }
    }

    private async Task AskAsync<TAnswer>(Func<CancellationToken, Task<TAnswer>> ask, Func<bool> wanted, Action<TAnswer> take)
    {
        try
        {
            TAnswer answer = await ask(cancellation.Token);

            if (wanted())
            {
                take(answer);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The page went away while it was reading.
        }
        catch (Exception exception)
        {
            // On the page rather than in the log only: a failure the visitor cannot see is a page that silently shows nothing.
            if (wanted())
            {
                Error = Said(exception);
            }
        }
    }

    // A page has one read of a kind, so what it reads names it in the log.
    private string Said(Exception exception) => failures.Words(typeof(TRead).Name, exception);

    private Task RenderAsync() => disposed ? Task.CompletedTask : render();
}
