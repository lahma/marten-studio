using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;

namespace DataStudio.Database.Services.Health;

/// <summary>The statements one check ran, for its "Show SQL": what a module's way of querying keeps.</summary>
internal interface IHealthStatementLog
{
    /// <summary>The statements run so far, in order.</summary>
    IReadOnlyList<HealthStatement> Statements { get; }

    /// <summary>Adds statements a shared read ran for somebody else to this check's "Show SQL".</summary>
    /// <param name="shared">The statements.</param>
    void Attribute(IEnumerable<HealthStatement> shared);
}

/// <summary>The statement log of a module whose checks have no statement to show: it holds none and keeps none.</summary>
internal sealed class NoHealthStatements : IHealthStatementLog
{
    private NoHealthStatements()
    {
    }

    /// <summary>The one instance.</summary>
    public static NoHealthStatements Instance { get; } = new();

    /// <inheritdoc />
    public IReadOnlyList<HealthStatement> Statements => [];

    /// <inheritdoc />
    public void Attribute(IEnumerable<HealthStatement> shared)
    {
    }
}

/// <summary>
/// What every module's check context carries: the database being swept, the module's settings and runtime, and the sweep's shared
/// reads. A module derives its own from it, which adds the only way its checks query.
/// </summary>
/// <remarks>
/// <para>
/// <b>About the database, never about a visitor.</b> A sweep's result is shared by every circuit that watches the database (D10), so
/// nothing here knows who is looking: <see cref="Services" /> is a scope the sweep created for itself from the root container, not a
/// circuit's, and the source is resolved for the database as a whole (<c>TenantId = null</c>). Who is shown what is decided
/// afterwards, per visitor (<see cref="HealthGate" />).
/// </para>
/// <para>
/// <b>A read several checks need is read once per sweep</b>, through <see cref="Shared{T}" />.
/// </para>
/// </remarks>
internal abstract class HealthCheckContextBase
{
    private readonly HealthSweepMemo memo;
    private readonly CancellationToken sweepToken;
    private readonly IHealthStatementLog statementLog;

    /// <summary>A context of one check of one sweep.</summary>
    /// <param name="source">The source and database being swept, resolved with no tenant.</param>
    /// <param name="settings">The module's settings.</param>
    /// <param name="studioRuntime">The libraries the module's sources run on.</param>
    /// <param name="services">The sweep's own DI scope.</param>
    /// <param name="statementLog">What keeps this check's statements.</param>
    /// <param name="now">When the sweep began.</param>
    /// <param name="memo">The sweep's shared reads.</param>
    /// <param name="sweepToken">The sweep's budget, which a shared read runs under.</param>
    protected HealthCheckContextBase(
        ResolvedSource source,
        IHealthSettings settings,
        IStudioRuntime studioRuntime,
        IServiceProvider services,
        IHealthStatementLog statementLog,
        DateTimeOffset now,
        HealthSweepMemo memo,
        CancellationToken sweepToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(studioRuntime);

        Source = source;
        Settings = settings;
        StudioRuntime = studioRuntime;
        Services = services;
        this.statementLog = statementLog;
        Now = now;
        this.memo = memo;
        this.sweepToken = sweepToken;
    }

    /// <summary>
    /// The source and database being swept, resolved with no tenant - the resolver's own record, whose subtype a module's
    /// extension members may read, so it is never rebuilt from its parts.
    /// </summary>
    public ResolvedSource Source { get; }

    /// <summary>The database.</summary>
    public IStudioDatabase Target => Source.Target;

    /// <summary>The source's registration key.</summary>
    public string StoreKey => Source.Source.Key;

    /// <summary>The database's identity.</summary>
    public string DatabaseId => Source.Target.Identity;

    /// <summary>The module's settings.</summary>
    public IHealthSettings Settings { get; }

    /// <summary>The libraries the module's sources run on, and their light-up probes.</summary>
    public IStudioRuntime StudioRuntime { get; }

    /// <summary>
    /// A DI scope of the sweep's own, from the root container - for a host service such as
    /// <c>IHostEnvironment</c>, which may be absent (a value, not an error), and for the module's seams.
    /// </summary>
    public IServiceProvider Services { get; }

    /// <summary>When the sweep began, by the studio's clock.</summary>
    public DateTimeOffset Now { get; }

    /// <summary>The statements this check ran, and the ones shared reads it asked for ran.</summary>
    public IReadOnlyList<HealthStatement> Statements => statementLog.Statements;

    /// <summary>
    /// Whether the module's document-type filter (<see cref="IDatabaseCoreSettings.IsDocumentTypeVisible" />) lets it show
    /// <paramref name="documentType" />. A gatherer leaves a hidden type out of what it reads where it can;
    /// the sweep drops any finding that names one either way.
    /// </summary>
    /// <param name="documentType">The type.</param>
    public bool IsDocumentTypeVisible(Type documentType) => Settings.IsDocumentTypeVisible?.Invoke(documentType) ?? true;

    /// <summary>
    /// A read that several checks of one sweep need, run once for the sweep and handed to every check that
    /// asks for it by the same <paramref name="key" />.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Single flight, and never past the sweep.</b> The first check to ask runs <paramref name="read" />;
    /// every later one - in this sweep, of this database - gets the same task, finished or not, and so the
    /// same answer or the same exception. The memo belongs to the sweep and is dropped with it, so the next
    /// sweep reads afresh: it is a way to read once per sweep, not a cache.
    /// </para>
    /// <para>
    /// <b>Its SQL is every user's.</b> The statements <paramref name="read" /> runs are added to the "Show SQL" of every check
    /// that asks for the key, not only the one that happened to ask first.
    /// </para>
    /// <para>
    /// The read is handed the sweep's own budget rather than the asking check's, because its answer is not
    /// that check's alone. A key names one shape of answer: asking for it with another type is a bug, and
    /// throws.
    /// </para>
    /// </remarks>
    /// <typeparam name="T">What the read answers.</typeparam>
    /// <param name="key">What the read is, unique within a sweep - <c>"tables.stats"</c>.</param>
    /// <param name="read">The read.</param>
    public Task<T> Shared<T>(string key, Func<CancellationToken, Task<T>> read)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(read);

        return memo.GetAsync(key, statementLog, read, sweepToken);
    }
}

/// <summary>What every module's evaluator is handed besides its facts: everything it may use, as data.</summary>
/// <param name="Now">When the facts were read. An evaluator never asks the clock.</param>
/// <param name="StudioRuntime">The libraries the module's sources run on, for a judgement or a remedy that needs a newer one.</param>
/// <param name="History">
/// The database's samples from regular sweeps, oldest first, this sweep's included when it is a regular one.
/// </param>
internal abstract record HealthEvaluationBase(DateTimeOffset Now, IStudioRuntime StudioRuntime, HealthHistoryView History);

/// <summary>One sweep's shared reads, by key: <see cref="HealthCheckContextBase.Shared{T}" />.</summary>
internal sealed class HealthSweepMemo
{
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly Lock gate = new();

    /// <summary>How many shared reads ran, for a test and for nothing else.</summary>
    internal int Reads { get; private set; }

    /// <summary>
    /// The answer of a shared read that has already finished, for the sweep itself after its gatherers ran - never a
    /// read started here, and nothing for one that failed, is still running, or was asked for as another type.
    /// </summary>
    /// <typeparam name="T">What the read answers.</typeparam>
    /// <param name="key">The read's key.</param>
    /// <param name="value">Its answer.</param>
    internal bool TryGetCompleted<T>(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
    {
        lock (gate)
        {
            if (entries.TryGetValue(key, out Entry? entry)
                && entry.Type == typeof(T)
                && entry.Work is { IsValueCreated: true } work
                && work.Value.IsCompletedSuccessfully
                && work.Value.Result is T answer)
            {
                value = answer;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Every shared read of the sweep that finished with an answer, by key - what the sweep keeps beside its results so that
    /// a page's facts read (a page's of the module, W5-V1) reuses the sweep's reads rather than reading again (W5 §2.3).
    /// </summary>
    internal IReadOnlyDictionary<string, object> Completed()
    {
        Dictionary<string, object> completed = new(StringComparer.Ordinal);

        lock (gate)
        {
            foreach ((string key, Entry entry) in entries)
            {
                if (entry.Work is { IsValueCreated: true } work && work.Value.IsCompletedSuccessfully && work.Value.Result is { } answer)
                {
                    completed[key] = answer;
                }
            }
        }

        return completed;
    }

    /// <summary>The shared read for <paramref name="key" />: started by the first caller, awaited by every one.</summary>
    public async Task<T> GetAsync<T>(string key, IHealthStatementLog caller, Func<CancellationToken, Task<T>> read, CancellationToken sweepToken)
    {
        Entry entry;
        bool first = false;

        lock (gate)
        {
            if (!entries.TryGetValue(key, out Entry? existing))
            {
                // Created under the lock, run outside it: a second caller that arrives while the first is still
                // reading joins the same task rather than finding none.
                Entry created = new(typeof(T));
                created.Work = new Lazy<Task<object?>>(
                    () => RunAsync(created, caller, read, sweepToken),
                    LazyThreadSafetyMode.ExecutionAndPublication);

                existing = created;
                entries[key] = existing;
                first = true;
                Reads++;
            }
            else if (existing.Type != typeof(T))
            {
                throw new InvalidOperationException(
                    $"The shared health read '{key}' answers {existing.Type.Name}, and was asked for {typeof(T).Name}.");
            }

            entry = existing;
        }

        try
        {
            return (T) (await entry.Work!.Value.ConfigureAwait(false))!;
        }
        finally
        {
            if (!first)
            {
                caller.Attribute(entry.Statements);
            }
        }
    }

    private static async Task<object?> RunAsync<T>(Entry entry, IHealthStatementLog caller, Func<CancellationToken, Task<T>> read, CancellationToken token)
    {
        int before = caller.Statements.Count;

        try
        {
            return await read(token).ConfigureAwait(false);
        }
        finally
        {
            entry.Statements = [.. caller.Statements.Skip(before)];
        }
    }

    /// <summary>One key's read: its type, its task and the statements it ran.</summary>
    private sealed class Entry(Type type)
    {
        public Type Type { get; } = type;

        public Lazy<Task<object?>>? Work { get; set; }

        public IReadOnlyList<HealthStatement> Statements { get; set; } = [];
    }
}
