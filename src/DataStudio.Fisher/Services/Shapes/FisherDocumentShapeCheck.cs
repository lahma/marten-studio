using System.Diagnostics;

using Fisher;
using Fisher.Storage;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using DataStudio.Database.Services;
using DataStudio.Fisher.Internal.Sql;
using DataStudio.StoreKit.Services;
using DataStudio.StoreKit.Services.Shapes;

using FisherSerializer = global::Fisher.Serialization.ISerializer;

namespace DataStudio.Fisher.Services.Shapes;

/// <summary>
/// The documents' shape check: reads a bounded sample of one collection in scope with the studio's own SQL, pushes each document through the store's serializer and back, and reports what does not
/// fit - paths, kinds, counts and ids, never a value.
/// </summary>
/// <remarks>
/// <para>
/// <b>A plain read under the store policy</b>: the scope is resolved on every call, before the cache, with no capability and no audit entry, as the documents list is read. Every item it reads is one
/// the visitor can already open one by one under the same resolved scope. An alias that is not a registered type gets one identical sentence before any file is read.
/// </para>
/// <para>
/// <b>Nothing provisions (D54).</b> One guarded read connection, never the store's session, never a table's creation: a collection whose table is not created is "nothing to check". The serializer
/// is the store's own (<c>StoreOptions.Serializer</c>), which Data Studio only calls on text it read.
/// </para>
/// <para>
/// <b>The sample is the first documents by id</b>, up to the kit's sample size (a collection this small is read whole, and the result says so): unlike the checks of a store with a catalog of
/// statistics to probe by, this one has no spread across the collection, and says so in its coverage reason. Soft-deleted documents are not read. A document larger than the kit's item bound is
/// counted, not read.
/// </para>
/// </remarks>
internal sealed class FisherDocumentShapeCheck : IDocumentShapeCheck
{
    private const string Kind = "documents";

    private readonly FisherScope scope;
    private readonly FisherReadSession session;
    private readonly DataStudio.Database.Services.Settings.IDatabaseSettings settings;
    private readonly IServiceProvider provider;
    private readonly ILogger<FisherDocumentShapeCheck> logger;
    private readonly TimeProvider timeProvider;

    /// <summary>The service a container builds.</summary>
    public FisherDocumentShapeCheck(FisherScope scope, FisherReadSession session, DataStudio.Database.Services.Settings.IDatabaseSettings settings, IServiceProvider provider, ILogger<FisherDocumentShapeCheck> logger, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(logger);

        this.scope = scope;
        this.session = session;
        this.settings = settings;
        this.provider = provider;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>The wall budget of one check; a test shortens it to prove the partial result.</summary>
    internal TimeSpan Budget { get; init; } = ShapeCheckLimits.Budget;

    /// <inheritdoc />
    public async Task<ShapeCheckResult> CheckAsync(StudioScope requested, string alias, bool force, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(alias);

        // The store policy, on every call, before the cache: a cached result is only ever handed to someone who has just passed it.
        FisherResolvedScope resolved = await scope.ResolveAsync(requested, null, cancellationToken).ConfigureAwait(false);

        string bounded = alias.Length <= ShapeCheckLimits.MaxSubjectLength ? alias : alias[..ShapeCheckLimits.MaxSubjectLength];

        if (alias.Length is 0 or > ShapeCheckLimits.MaxSubjectLength || FindMapping(resolved.Store, alias) is not { } mapping)
        {
            return ShapeCheckResult.NotChecked(bounded, ShapeCheckText.NoSuchDocumentType(bounded), timeProvider.GetUtcNow());
        }

        string subject = mapping.Alias.ToLowerInvariant();

        // The kit's cache, from the container when the check runs: the kit is registered as the module's last step, after this service is.
        return await provider.GetRequiredService<ShapeCheckCache>()
            .GetAsync(new ScopeKey(resolved.StoreKey, resolved.File.Identity, resolved.TenantId), Kind, subject, force, token => RunAsync(resolved, mapping, subject, token), cancellationToken)
            .ConfigureAwait(false);
    }

    private static DocumentMapping? FindMapping(IDocumentStore store, string alias) =>
        store.Options.Schema.AllMappings().FirstOrDefault(x => string.Equals(x.Alias, alias, StringComparison.OrdinalIgnoreCase));

    private sealed record ScopeKey(string StoreKey, string DatabaseId, string? TenantId) : IStoreScopeKey;

    private async Task<ShapeCheckResult> RunAsync(FisherResolvedScope resolved, DocumentMapping mapping, string subject, CancellationToken shared)
    {
        long started = Stopwatch.GetTimestamp();
        RunState state = new();

        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(shared);
        ShapeCheckLimits.Start(budget, Budget);

        ShapeCheckResult result;

        try
        {
            result = await session
                .ReadAsync(resolved, (connection, schema) => Read(connection, schema, resolved, mapping, subject, state, started), budget.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result = Partial(subject, state, ShapeCheckText.BudgetRanOut(Budget), started);
        }
        catch (StudioSourceTimeoutException)
        {
            result = Partial(subject, state, ShapeCheckText.StatementTimedOut(settings.QueryTimeout), started);
        }
        catch (KeyNotFoundException)
        {
            result = ShapeCheckResult.NotChecked(subject, FisherStoreText.Instance.ShapeTableMissing, timeProvider.GetUtcNow());
        }
        catch (Exception exception)
        {
            // Never the exception's message: a reader can quote a value. Its type is the reason.
            string type = exception.GetType().Name;

            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("Data Studio could not check the shapes of '{Subject}' in Fisher store {StoreKey} ({ExceptionType})", StudioLogValue.Cap(subject), StudioLogValue.Cap(resolved.StoreKey), type);
            }

            result = ShapeCheckResult.Failed(subject, ShapeCheckText.Failed(FisherWords.ShapeCheckRefused(type)), timeProvider.GetUtcNow(), Stopwatch.GetElapsedTime(started), state.Statements);
        }

        return result;
    }

    /// <summary>The whole read, on the guarded connection: the size probe, one page of the lowest ids, and each document through the serializer and back.</summary>
    private ShapeCheckResult Read(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        FisherSchema schema,
        FisherResolvedScope resolved,
        DocumentMapping mapping,
        string subject,
        RunState state,
        long started)
    {
        FisherTableInfo table = schema.Document(mapping.Alias);

        if (!table.Created || !table.HasAll("id", "data"))
        {
            return ShapeCheckResult.NotChecked(subject, FisherStoreText.Instance.ShapeTableMissing, timeProvider.GetUtcNow());
        }

        if (table.Has("is_deleted"))
        {
            state.LeftOut.Add(ShapeCheckText.SoftDeletedLeftOut);
        }

        string? tenantId = resolved.TenantId;

        // Phase 0: is the collection small enough to read whole?
        FisherStatement size = FisherDocumentQueries.BuildCount(table, tenantId, FisherDeletedFilter.Hide, null, ShapeCheckLimits.SampleSize + 1)!;
        state.Statements.Add(Describe(size));
        bool complete = Convert.ToInt32(FisherReads.Scalar(connection, size), System.Globalization.CultureInfo.InvariantCulture) <= ShapeCheckLimits.SampleSize;

        // Phase 1: the lowest ids, each document with its JSON up to the item bound (a larger one is counted, not read).
        FisherStatement page = FisherDocumentQueries.BuildPage(table, tenantId, FisherDeletedFilter.Hide, null, null, null, ShapeCheckLimits.MaxItemBytes, ShapeCheckLimits.SampleSize)!;
        state.Statements.Add(Describe(page));

        FisherSerializer serializer = resolved.Store.Options.Serializer;

        foreach (FisherDocumentRow row in FisherReads.Rows(connection, page, FisherDocumentQueries.Read))
        {
            if (row.Json is null)
            {
                state.TooLarge++;
                continue;
            }

            ShapeItemResult item = FisherShapeRoundTrip.Check(serializer, mapping, row.DotnetType, row.DocType, row.Json);

            state.Aggregator.Add(item.TypeName, item.FullTypeName, new ShapeItemKey(row.Id, row.TenantId), item.Failure, item.Members);
            state.Examined++;
        }

        return new ShapeCheckResult(
            subject,
            complete ? ShapeCoverage.Complete : ShapeCoverage.Sampled,
            timeProvider.GetUtcNow(),
            Stopwatch.GetElapsedTime(started),
            state.Examined,
            state.TooLarge,
            LowestPart: state.Examined,
            HighestPart: 0,
            SpreadPart: 0,
            complete ? null : FisherWords.ShapeSampleIsTheFirst,
            state.Remedy,
            state.LeftOut,
            state.Aggregator.Build(),
            null,
            null,
            state.Statements);
    }

    private static ShapeStatement Describe(FisherStatement statement) => new(statement.Text, [.. statement.Parameters.Select(static x => x.Key)]);

    private ShapeCheckResult Partial(string subject, RunState state, string reason, long started) =>
        new(
            subject,
            ShapeCoverage.Partial,
            timeProvider.GetUtcNow(),
            Stopwatch.GetElapsedTime(started),
            state.Examined,
            state.TooLarge,
            state.Examined,
            0,
            0,
            reason,
            state.Remedy,
            state.LeftOut,
            state.Aggregator.Build(),
            null,
            null,
            state.Statements);

    /// <summary>What a run has read so far, so that a stopped run can still say what it found.</summary>
    private sealed class RunState
    {
        public ShapeAggregator Aggregator { get; } = new();

        public List<ShapeStatement> Statements { get; } = [];

        public List<string> LeftOut { get; } = [];

        public int Examined { get; set; }

        public int TooLarge { get; set; }

        public string? Remedy { get; set; }
    }
}

/// <summary>What the round trip of one stored document found.</summary>
/// <param name="TypeName">The concrete type's short name.</param>
/// <param name="FullTypeName">The concrete type's full name.</param>
/// <param name="Failure">Why the document could not be checked, or <see langword="null" />.</param>
/// <param name="Members">What the document and its round trip disagree about; empty when it failed.</param>
internal sealed record ShapeItemResult(string TypeName, string? FullTypeName, ShapeFailure? Failure, IReadOnlyList<ShapeMember> Members);

/// <summary>
/// One stored document through the store's own serializer and back: <c>FromJson(type, json)</c> into the row's concrete type, <c>ToJson</c> of the result, and a <see cref="ShapeDiff" /> of the
/// two. Nothing here keeps an exception message.
/// </summary>
internal static class FisherShapeRoundTrip
{
    /// <summary>
    /// The concrete subclass of <paramref name="root" /> that a row's <c>dotnet_type</c> (a type's full name) names, found in the root's assembly first and then in every assembly already loaded, as the
    /// editor's write target finds it: a subclass declared in another assembly is no "unknown subclass" in the check and writable in the editor.
    /// </summary>
    private static Type? FindLoaded(Type root, string fullName)
    {
        if (fullName.Contains('[', StringComparison.Ordinal))
        {
            return null;
        }

        int comma = fullName.IndexOf(',', StringComparison.Ordinal);
        string typeName = (comma < 0 ? fullName : fullName[..comma]).Trim();

        if (root.Assembly.GetType(typeName, throwOnError: false) is { } own && root.IsAssignableFrom(own))
        {
            return own;
        }

        foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetType(typeName, throwOnError: false) is { IsAbstract: false, IsInterface: false } type && root.IsAssignableFrom(type))
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>Round-trips one document.</summary>
    /// <param name="serializer">The store's serializer.</param>
    /// <param name="mapping">The collection's mapping.</param>
    /// <param name="dotnetType">The row's <c>dotnet_type</c>, which names the concrete type of a hierarchy's row; <see langword="null" /> where the table has no such column.</param>
    /// <param name="docType">The row's <c>doc_type</c>, when the table is a hierarchy.</param>
    /// <param name="storedJson">The row's <c>data</c> as text.</param>
    /// <param name="compare">The comparison, for a test that needs it to throw; <see cref="ShapeDiff.Compare(string, string)" /> otherwise.</param>
    public static ShapeItemResult Check(
        FisherSerializer serializer,
        DocumentMapping mapping,
        string? dotnetType,
        string? docType,
        string storedJson,
        Func<string, string, IReadOnlyList<ShapeMember>>? compare = null)
    {
        ArgumentNullException.ThrowIfNull(serializer);
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(storedJson);

        Type root = mapping.DocumentType;
        Type type = root;

        // A hierarchy's row names its concrete type; one this build no longer has (or that is no subclass of the collection's) is unknown, and that is the item's finding.
        if (!string.IsNullOrWhiteSpace(docType))
        {
            Type? found = dotnetType is { Length: > 0 } ? FindLoaded(root, dotnetType) : null;

            if (found is null)
            {
                return new ShapeItemResult(root.Name, root.FullName, ShapeFailureDescriber.Of(ShapeFailureKind.UnknownSubclass, nameof(ArgumentOutOfRangeException), docType), []);
            }

            type = found;
        }

        string name = type.Name;
        string? fullName = type.FullName;

        object? document;

        try
        {
            document = serializer.FromJson(type, storedJson);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new ShapeItemResult(name, fullName, ShapeFailureDescriber.Describe(ShapeFailureKind.Unreadable, exception, storedJson), []);
        }

        if (document is null)
        {
            return new ShapeItemResult(name, fullName, ShapeFailureDescriber.Of(ShapeFailureKind.ReadAsNothing, string.Empty), []);
        }

        string roundTripped;

        try
        {
            roundTripped = serializer.ToJson(document);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new ShapeItemResult(name, fullName, ShapeFailureDescriber.Describe(ShapeFailureKind.NotWritable, exception, storedJson), []);
        }

        try
        {
            return new ShapeItemResult(name, fullName, null, (compare ?? ((stored, read) => ShapeDiff.Compare(stored, read)))(storedJson, roundTripped));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Nested deeper than the canonicalizer reads, or anything else one odd document does to the comparison: the item loaded, the comparison could not be made, and that is this item's finding.
            return new ShapeItemResult(name, fullName, ShapeFailureDescriber.Of(ShapeFailureKind.NotWritable, exception.GetType().Name), []);
        }
    }
}
