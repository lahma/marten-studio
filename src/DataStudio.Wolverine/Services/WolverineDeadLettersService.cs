using System.Globalization;
using System.Text;
using System.Text.Json;

using JasperFx.Core;

using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;

namespace DataStudio.Wolverine.Services;

/// <summary>What a store's dead letters can do beyond the basics, as it reports it (<c>IDeadLetters.Capabilities</c>): which filters and columns exist.</summary>
/// <param name="FailureGroups">Dead letters are fingerprinted into failure groups.</param>
/// <param name="ExceptionMessage">The exception message filter is honoured, as a contains match.</param>
/// <param name="Archive">Archived dead letters exist and can be selected.</param>
/// <param name="ReplayHistory">A dead letter reports its replay count and last replay.</param>
internal sealed record WolverineDeadLetterFeatures(bool FailureGroups, bool ExceptionMessage, bool Archive, bool ReplayHistory)
{
    /// <summary>A store that reports none of them, or one that could not be read.</summary>
    public static WolverineDeadLetterFeatures None { get; } = new(false, false, false, false);
}

/// <summary>One dead letter of the table: the studio's own values, so that nothing of Wolverine's is kept past the read.</summary>
/// <param name="Id">The dead letter's id.</param>
/// <param name="MessageType">The message type's name.</param>
/// <param name="ExceptionType">The exception type's name.</param>
/// <param name="ExceptionMessage">The exception's message.</param>
/// <param name="Endpoint">The endpoint that received it, as an address, or empty.</param>
/// <param name="TenantId">The envelope's tenant, or <see langword="null" />.</param>
/// <param name="FailedAt">When it was dead lettered, or when it was sent for a dead letter that predates failure times; <see langword="null" /> when neither was recorded (Wolverine keeps a message that failed before its time was read at minus infinity).</param>
/// <param name="Replayable">Whether it is marked replayable.</param>
/// <param name="ReplayCount">How many times it was replayed, when the store reports it.</param>
/// <param name="Archived">Whether it is archived.</param>
/// <param name="FailedAtIsSentAt">Whether <paramref name="FailedAt" /> is the time it was sent: Wolverine recorded no failure time (a dead letter recorded before it kept them) and the sent time stands in (#274).</param>
internal sealed record WolverineDeadLetterRow(
    Guid Id,
    string MessageType,
    string ExceptionType,
    string ExceptionMessage,
    string Endpoint,
    string? TenantId,
    DateTimeOffset? FailedAt,
    bool Replayable,
    int ReplayCount,
    bool Archived,
    bool FailedAtIsSentAt = false);

/// <summary>A page of a store's dead letters.</summary>
/// <param name="Rows">The page's rows.</param>
/// <param name="Total">Wolverine's exact count of what the filter matches.</param>
/// <param name="ReplayableTotal">How many of them are marked replayable, or <see langword="null" /> when that was not read.</param>
/// <param name="Features">What the store reports.</param>
/// <param name="ShowsEveryTenant">Whether the store is shared by its tenants: Wolverine keeps no tenant filter inside one database, so the list is every tenant's.</param>
internal sealed record WolverineDeadLetterPage(IReadOnlyList<WolverineDeadLetterRow> Rows, int Total, int? ReplayableTotal, WolverineDeadLetterFeatures Features, bool ShowsEveryTenant);

/// <summary>One group of the grouped table.</summary>
/// <param name="Key">The group's value: the message type, the exception type, the endpoint or the failure group.</param>
/// <param name="Title">A failure group's title, when it has one.</param>
/// <param name="Count">How many dead letters are in it.</param>
/// <param name="FirstFailedAt">When the earliest failure in it happened.</param>
/// <param name="LastFailedAt">When the latest did.</param>
/// <param name="Filterable">Whether the group's key is a value a filter can be built from. An endpoint's address that carries user info, a query or a fragment is shown cleaned (<see cref="WolverineDisplay.Address(string)" />), and the cleaned text is not the address Wolverine
/// matches: the module writes no secret into the address of a page, so such a group is shown and not linked.</param>
internal sealed record WolverineDeadLetterGroup(string Key, string? Title, int Count, DateTimeOffset? FirstFailedAt, DateTimeOffset? LastFailedAt, bool Filterable = true);

/// <summary>The groups of a store's dead letters.</summary>
/// <param name="Groups">The groups, the largest first.</param>
/// <param name="Features">What the store reports.</param>
/// <param name="ShowsEveryTenant">Whether the store is shared by its tenants.</param>
internal sealed record WolverineDeadLetterGroups(IReadOnlyList<WolverineDeadLetterGroup> Groups, WolverineDeadLetterFeatures Features, bool ShowsEveryTenant);

/// <summary>What a read of the list gave: what the visitor may read, then the value or why there is none.</summary>
/// <typeparam name="T">The value.</typeparam>
/// <param name="Access">What the visitor may read: nothing of a store whose rows are the whole store's and need access to all of it is read.</param>
/// <param name="Value">The value, or <see langword="null" />.</param>
/// <param name="Failure">Why the read failed, or <see langword="null" />.</param>
internal sealed record WolverineDeadLetterListing<T>(WolverineRowAccess Access, T? Value, WolverineReadFailure? Failure)
    where T : class;

/// <summary>The keys a typed filter may have meant: each is a key of the grouping of its dimension (the message type, the exception type or the endpoint), under the view's other filters.</summary>
/// <param name="MessageTypes">The message type keys the typed text names, or the end of; empty when no message type filter is set.</param>
/// <param name="ExceptionTypes">The exception type keys the typed text names, or the end of.</param>
/// <param name="Endpoints">The endpoint keys that contain the typed text.</param>
internal sealed record WolverineDeadLetterMatches(IReadOnlyList<string> MessageTypes, IReadOnlyList<string> ExceptionTypes, IReadOnlyList<string> Endpoints)
{
    /// <summary>No candidate.</summary>
    public static WolverineDeadLetterMatches None { get; } = new([], [], []);
}

/// <summary>The keys the three filter boxes suggest (#273): each dimension's groups with no filter in force, the first page.</summary>
/// <param name="MessageTypes">The message types' groups.</param>
/// <param name="ExceptionTypes">The exception types' groups.</param>
/// <param name="Endpoints">The endpoints' groups.</param>
internal sealed record WolverineDeadLetterKeys(IReadOnlyList<WolverineDeadLetterGroup> MessageTypes, IReadOnlyList<WolverineDeadLetterGroup> ExceptionTypes, IReadOnlyList<WolverineDeadLetterGroup> Endpoints)
{
    /// <summary>No key.</summary>
    public static WolverineDeadLetterKeys None { get; } = new([], [], []);
}

/// <summary>How a body is shown.</summary>
internal enum WolverineBodyKind
{
    /// <summary>None is stored.</summary>
    None,

    /// <summary>JSON the shell's viewer draws.</summary>
    Json,

    /// <summary>Anything else: its size and content type only.</summary>
    Opaque,

    /// <summary>Over the bound: its size only.</summary>
    TooLarge,
}

/// <summary>A body as the page shows it. The bytes are never kept, and nothing is deserialized into a CLR type.</summary>
/// <param name="Kind">How it is shown.</param>
/// <param name="Json">The text of a JSON body, or <see langword="null" />.</param>
/// <param name="Size">The stored size in bytes.</param>
/// <param name="ContentType">The envelope's content type, or <see langword="null" />.</param>
internal sealed record WolverineBody(WolverineBodyKind Kind, string? Json, int Size, string? ContentType)
{
    /// <summary>The largest body the page draws.</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>Decides how <paramref name="data" /> is shown.</summary>
    /// <param name="data">The stored bytes, or <see langword="null" /> for none.</param>
    /// <param name="contentType">The envelope's content type.</param>
    public static WolverineBody Describe(byte[]? data, string? contentType)
    {
        if (data is not { Length: > 0 })
        {
            return new WolverineBody(WolverineBodyKind.None, null, 0, contentType);
        }

        if (data.Length > MaxBytes)
        {
            return new WolverineBody(WolverineBodyKind.TooLarge, null, data.Length, contentType);
        }

        if (contentType is not null && contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                string text = new UTF8Encoding(false, true).GetString(data);
                using JsonDocument document = JsonDocument.Parse(text);

                return new WolverineBody(WolverineBodyKind.Json, text, data.Length, contentType);
            }
            catch (Exception e) when (e is JsonException or DecoderFallbackException or ArgumentException)
            {
                // Not JSON after all: its size and content type are shown.
            }
        }

        return new WolverineBody(WolverineBodyKind.Opaque, null, data.Length, contentType);
    }
}

/// <summary>One header of the envelope, its value already masked when it carries a credential.</summary>
/// <param name="Name">The header's name.</param>
/// <param name="Value">Its value, or the masked word.</param>
/// <param name="Masked">Whether the value was replaced.</param>
internal sealed record WolverineHeader(string Name, string Value, bool Masked)
{
    private static readonly HashSet<string> Denied = new(["authorization", "proxy-authorization", "cookie", "set-cookie", "x-api-key"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a header's value is a credential and is never shown (the Kafka module's list, compared ignoring case).</summary>
    /// <param name="name">The header's name.</param>
    public static bool IsDenied(string name) => Denied.Contains(name);

    /// <summary>The header as it is shown.</summary>
    /// <param name="name">The header's name.</param>
    /// <param name="value">Its value.</param>
    public static WolverineHeader Of(string name, string? value) =>
        IsDenied(name) ? new WolverineHeader(name, WolverineText.MaskedHeader, true) : new WolverineHeader(name, WolverineDisplay.AddressesIn(value ?? string.Empty), false);
}

/// <summary>One dead letter as the detail page shows it: facts, headers and body, never the envelope's message.</summary>
internal sealed record WolverineDeadLetterDetail(
    Guid Id,
    string MessageType,
    string ExceptionType,
    string ExceptionMessage,
    string? FailureTitle,
    string? FailureGroup,
    string Endpoint,
    string Source,
    string? Destination,
    string? ReplyUri,
    string? TenantId,
    string? CorrelationId,
    string? ConversationId,
    string? SagaId,
    DateTimeOffset? FailedAt,
    DateTimeOffset? SentAt,
    DateTimeOffset? ExecutionTime,
    bool Replayable,
    int Attempts,
    int ReplayCount,
    DateTimeOffset? LastReplayedAt,
    DateTimeOffset? ArchivedAt,
    IReadOnlyList<WolverineHeader> Headers,
    WolverineBody Body,
    WolverineDeadLetterFeatures Features,
    bool FailedAtIsSentAt = false);

/// <summary>One dead letter as Wolverine returned it, with its tenant already normalized and nothing else mapped: what a service asks the policy about before it describes the row.</summary>
/// <param name="Row">Wolverine's row, held only between the read and the question.</param>
/// <param name="TenantId">The envelope's tenant, or <see langword="null" /> for none (Wolverine's default tenant is none).</param>
/// <param name="Archived">Whether the row is archived, which a replay leaves out (Wolverine skips an archived dead letter by id and marks nothing).</param>
internal sealed record WolverineLoadedDeadLetter(DeadLetterEnvelope Row, string? TenantId, bool Archived = false);

/// <summary>What opening one dead letter gave.</summary>
internal enum WolverineOpeningStatus
{
    /// <summary>It is shown.</summary>
    Found,

    /// <summary>No such dead letter for this visitor: a malformed id, a missing one and a refused one read alike.</summary>
    NotFound,

    /// <summary>The store could not be read.</summary>
    Failed,
}

/// <summary>The outcome of opening one dead letter.</summary>
/// <param name="Status">What happened.</param>
/// <param name="DeadLetter">The dead letter, only when <paramref name="Status" /> is <see cref="WolverineOpeningStatus.Found" />.</param>
/// <param name="Failure">Why the read failed.</param>
/// <param name="AuditFailed">Whether a sink of the host's did not take the record of the opening: the dead letter is shown all the same, and the page says so once.</param>
internal sealed record WolverineOpening(WolverineOpeningStatus Status, WolverineDeadLetterDetail? DeadLetter, WolverineReadFailure? Failure, bool AuditFailed = false);

/// <summary>
/// The Dead letter queue's reads (D57): a store's own <c>IDeadLetters</c> (never a composite's), through the read runner, authorized as a whole-store read unless the store is exclusively one tenant's database,
/// and one dead letter by its id, authorized with its envelope's own tenant. Wolverine is asked for 50 a page, with the filters of the address and no more: <b>never</b> a header filter (Wolverine evaluates one in
/// memory over every match), <b>never</b> a tenant (it filters nothing inside one database) and <b>never</b> message ids. A body is never deserialized into a CLR type.
/// </summary>
/// <param name="authorization">The module's policies.</param>
/// <param name="reads">The runner every read goes through.</param>
/// <param name="actions">The audit entries.</param>
/// <param name="cache">The shared snapshots, which hold the keys the filter boxes suggest.</param>
internal sealed class WolverineDeadLettersService(WolverineAuthorization authorization, WolverineReads reads, WolverineActionLog actions, WolverineSnapshotCache cache)
{
    /// <summary>The kind of read the filter boxes' keys are, which keys them in the shared snapshots.</summary>
    internal const string KeysRead = "dead-letter-keys";

    /// <summary>Dead letters on a page.</summary>
    public const int PageSize = 50;

    /// <summary>The most keys the empty state lists for one filter that may have meant several.</summary>
    public const int DidYouMeanLimit = 20;

    /// <summary>The count of replayable dead letters is read only up to this many matches: a second query over more is not worth it.</summary>
    internal const int ReplayableCountLimit = 100_000;

    /// <summary>The action the audit names for opening a dead letter.</summary>
    internal const string OpenAction = "OpenDeadLetter";

    /// <summary>What the visitor may read of the store's dead letters: the whole store, or the store that is exclusively one tenant's, or nothing (the line that says it needs the whole store).</summary>
    /// <param name="entry">The store.</param>
    /// <param name="cancellationToken">Cancels the question.</param>
    public ValueTask<WolverineRowAccess> AccessAsync(WolverineStoreEntry entry, CancellationToken cancellationToken) => authorization.ReadAccessAsync(entry, cancellationToken);

    /// <summary>
    /// How many dead letters a replay of the set <paramref name="filter" /> selects would mark: Wolverine's replay leaves archived dead letters out, so the count is of the unarchived ones under the same other filters (the count a
    /// visitor confirms under "archived: any"). <see langword="null" /> when the visitor may not read the whole store, or the read failed.
    /// </summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="filter">The view the visitor is on.</param>
    /// <param name="cancellationToken">Abandons the call.</param>
    public async Task<int?> ReplayableCountAsync(WolverineStoreEntry entry, WolverineDeadLetterFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(filter);

        if (await AccessAsync(entry, cancellationToken) is WolverineRowAccess.NeedsWholeStore)
        {
            return null;
        }

        WolverineDeadLetterFilter unarchived = filter with { Archived = WolverineArchived.Exclude };
        WolverineReadResult<int> result = await reads.RunAsync(entry.Store, token => CountMatchingAsync(entry, unarchived, token), cancellationToken);

        return result.Failure is null ? result.Value : null;
    }

    /// <summary>One page of the dead letters of <paramref name="entry" /> that <paramref name="filter" /> selects.</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="filter">The view the address names.</param>
    /// <param name="cancellationToken">Abandons the call.</param>
    public async Task<WolverineDeadLetterListing<WolverineDeadLetterPage>> ListAsync(WolverineStoreEntry entry, WolverineDeadLetterFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(filter);

        WolverineRowAccess access = await AccessAsync(entry, cancellationToken);

        if (access is WolverineRowAccess.NeedsWholeStore)
        {
            return new WolverineDeadLetterListing<WolverineDeadLetterPage>(access, null, null);
        }

        WolverineReadResult<WolverineDeadLetterPage> result = await reads.RunAsync(entry.Store, token => QueryPageAsync(entry, filter, token), cancellationToken);

        return new WolverineDeadLetterListing<WolverineDeadLetterPage>(access, result.Value, result.Failure);
    }

    /// <summary>The groups of the dead letters of <paramref name="entry" /> that <paramref name="filter" /> selects, counted by <see cref="WolverineDeadLetterFilter.Grouping" />.</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="filter">The view the address names; its grouping is not <see cref="WolverineGrouping.None" />.</param>
    /// <param name="cancellationToken">Abandons the call.</param>
    public async Task<WolverineDeadLetterListing<WolverineDeadLetterGroups>> GroupsAsync(WolverineStoreEntry entry, WolverineDeadLetterFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(filter);

        WolverineRowAccess access = await AccessAsync(entry, cancellationToken);

        if (access is WolverineRowAccess.NeedsWholeStore)
        {
            return new WolverineDeadLetterListing<WolverineDeadLetterGroups>(access, null, null);
        }

        WolverineReadResult<WolverineDeadLetterGroups> result = await reads.RunAsync(entry.Store, token => QueryGroupsAsync(entry, filter, token), cancellationToken);

        return new WolverineDeadLetterListing<WolverineDeadLetterGroups>(access, result.Value, result.Failure);
    }

    /// <summary>
    /// The keys the message type, exception type and endpoint boxes suggest (#273): the three groupings with no filter in force, read as <see cref="GroupsAsync" /> reads them (one read of Wolverine's own summary a dimension, the same
    /// address masking), once per store per refresh interval whatever the number of circuits (the shared snapshots). Nothing is read for a visitor who may not read the whole store.
    /// </summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="cancellationToken">Abandons the call; a read other circuits wait on goes on.</param>
    public async Task<WolverineDeadLetterListing<WolverineDeadLetterKeys>> KeysAsync(WolverineStoreEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        WolverineRowAccess access = await AccessAsync(entry, cancellationToken);

        if (access is WolverineRowAccess.NeedsWholeStore)
        {
            return new WolverineDeadLetterListing<WolverineDeadLetterKeys>(access, null, null);
        }

        WolverineReadResult<WolverineDeadLetterKeys> result = await cache.GetAsync(
            KeysRead,
            entry.Store,
            () => reads.RunAsync(entry.Store, token => QueryKeysAsync(entry, token), CancellationToken.None),
            cancellationToken);

        return new WolverineDeadLetterListing<WolverineDeadLetterKeys>(access, result.Value, result.Failure);
    }

    private static async Task<WolverineDeadLetterKeys> QueryKeysAsync(WolverineStoreEntry entry, CancellationToken cancellationToken)
    {
        WolverineDeadLetterFilter none = new();

        // One after the other: the three are one read of the store, not three that compete for its connections.
        WolverineDeadLetterGroups messageTypes = await QueryGroupsAsync(entry, none with { Grouping = WolverineGrouping.MessageType }, cancellationToken).ConfigureAwait(false);
        WolverineDeadLetterGroups exceptionTypes = await QueryGroupsAsync(entry, none with { Grouping = WolverineGrouping.ExceptionType }, cancellationToken).ConfigureAwait(false);
        WolverineDeadLetterGroups endpoints = await QueryGroupsAsync(entry, none with { Grouping = WolverineGrouping.Endpoint }, cancellationToken).ConfigureAwait(false);

        return new WolverineDeadLetterKeys(messageTypes.Groups, exceptionTypes.Groups, endpoints.Groups);
    }

    /// <summary>
    /// The keys a typed message type, exception type and endpoint filter may have meant (#258): Wolverine matches the three exactly, and the list shows a type by its short name and an endpoint by its ending. For each of the three that is set it reads
    /// <see cref="GroupsAsync" /> of its dimension with that filter cleared (the same authorization, runner, tenancy and address masking as the grouped view; no read of its own), and keeps the <see cref="WolverineDeadLetterGroup.Filterable" /> keys the text
    /// names (<see cref="TypeMatches" />, <see cref="EndpointMatches" />). A key equal to the text is among them: it says the text is exact.
    /// </summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="filter">The view the address names.</param>
    /// <param name="cancellationToken">Abandons the call.</param>
    public async Task<WolverineDeadLetterListing<WolverineDeadLetterMatches>> MatchesAsync(WolverineStoreEntry entry, WolverineDeadLetterFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(filter);

        WolverineRowAccess access = await AccessAsync(entry, cancellationToken);

        if (access is WolverineRowAccess.NeedsWholeStore)
        {
            return new WolverineDeadLetterListing<WolverineDeadLetterMatches>(access, null, null);
        }

        IReadOnlyList<string> messageTypes = [];
        IReadOnlyList<string> exceptionTypes = [];
        IReadOnlyList<string> endpoints = [];

        if (filter.MessageType is { } messageType)
        {
            WolverineDeadLetterListing<WolverineDeadLetterGroups> keys = await GroupsAsync(entry, filter with { Grouping = WolverineGrouping.MessageType, MessageType = null, Page = 1 }, cancellationToken);

            if (keys.Failure is { } failed)
            {
                return new WolverineDeadLetterListing<WolverineDeadLetterMatches>(access, null, failed);
            }

            messageTypes = KeysMatching(keys.Value, messageType, TypeMatches);
        }

        if (filter.ExceptionType is { } exceptionType)
        {
            WolverineDeadLetterListing<WolverineDeadLetterGroups> keys = await GroupsAsync(entry, filter with { Grouping = WolverineGrouping.ExceptionType, ExceptionType = null, Page = 1 }, cancellationToken);

            if (keys.Failure is { } failed)
            {
                return new WolverineDeadLetterListing<WolverineDeadLetterMatches>(access, null, failed);
            }

            exceptionTypes = KeysMatching(keys.Value, exceptionType, TypeMatches);
        }

        if (filter.Endpoint is { } endpoint)
        {
            WolverineDeadLetterListing<WolverineDeadLetterGroups> keys = await GroupsAsync(entry, filter with { Grouping = WolverineGrouping.Endpoint, Endpoint = null, Page = 1 }, cancellationToken);

            if (keys.Failure is { } failed)
            {
                return new WolverineDeadLetterListing<WolverineDeadLetterMatches>(access, null, failed);
            }

            endpoints = KeysMatching(keys.Value, endpoint, EndpointMatches);
        }

        return new WolverineDeadLetterListing<WolverineDeadLetterMatches>(access, new WolverineDeadLetterMatches(messageTypes, exceptionTypes, endpoints), null);
    }

    /// <summary>Whether a message or exception type's full name is what the visitor typed: the same name, or a name that ends with it after a <c>.</c> or a <c>+</c> (the short name the list shows, a nested type's included). Case is ignored.</summary>
    /// <param name="key">The full name.</param>
    /// <param name="typed">What the visitor typed.</param>
    internal static bool TypeMatches(string key, string typed) =>
        key.Equals(typed, StringComparison.OrdinalIgnoreCase)
        || (key.Length > typed.Length && key.EndsWith(typed, StringComparison.OrdinalIgnoreCase) && key[key.Length - typed.Length - 1] is '.' or '+');

    /// <summary>Whether an endpoint's address holds what the visitor typed (the queue's name, or its scheme). Case is ignored.</summary>
    /// <param name="key">The address.</param>
    /// <param name="typed">What the visitor typed.</param>
    internal static bool EndpointMatches(string key, string typed) => key.Contains(typed, StringComparison.OrdinalIgnoreCase);

    private static string[] KeysMatching(WolverineDeadLetterGroups? groups, string typed, Func<string, string, bool> matches) =>
        [.. (groups?.Groups ?? []).Where(static x => x.Filterable).Select(static x => x.Key).Where(key => matches(key, typed)).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Opens one dead letter by its id: it is read, then asked of the store policy with <b>its own tenant</b> (the whole-store question when it has none, or when the store is exclusively one tenant's and the visitor may read that
    /// tenant). A malformed id, a missing dead letter and a refused one give the same answer, and a refusal is audited (9703) while what is shown is too (9704, naming the store, the tenant and the id and nothing of the body or the headers).
    /// </summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="id">The id as the address wrote it.</param>
    /// <param name="cancellationToken">Abandons the call.</param>
    public async Task<WolverineOpening> ShowAsync(WolverineStoreEntry entry, string? id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (!Guid.TryParse(id, out Guid parsed) || parsed == Guid.Empty)
        {
            return new WolverineOpening(WolverineOpeningStatus.NotFound, null, null);
        }

        // Read the row and its tenant, ask, and only then map, decode and describe it: a failure to describe a row the visitor may not open must read as "not found".
        WolverineReadResult<WolverineLoadedDeadLetter?> read = await reads.RunAsync(entry.Store, token => LoadOneAsync(entry, parsed, token), cancellationToken);

        if (read.Failure is { } failure)
        {
            return new WolverineOpening(WolverineOpeningStatus.Failed, null, failure);
        }

        if (read.Value is not { } loaded)
        {
            return new WolverineOpening(WolverineOpeningStatus.NotFound, null, null);
        }

        bool allowed = await authorization.IsAuthorizedAsync(entry.Store, loaded.TenantId, null, cancellationToken)
            || (loaded.TenantId is null && entry.ExclusiveTenant is { } only && await authorization.IsAuthorizedAsync(entry.Store, only, null, cancellationToken));

        string target = parsed.ToString("D", CultureInfo.InvariantCulture);

        if (!allowed)
        {
            actions.RecordStoreDenied(entry.Store, loaded.TenantId, OpenAction, target);
            return new WolverineOpening(WolverineOpeningStatus.NotFound, null, null);
        }

        WolverineReadResult<WolverineDeadLetterDetail> described = await reads.RunAsync(entry.Store, token => Task.FromResult(Describe(entry, loaded)), cancellationToken);

        if (described.Failure is { } describeFailure)
        {
            return new WolverineOpening(WolverineOpeningStatus.Failed, null, describeFailure);
        }

        WolverineDeadLetterDetail deadLetter = described.Value!;

        bool recorded = await actions.RecordDeadLetterOpenedAsync(entry.Store, deadLetter.TenantId, parsed);

        return new WolverineOpening(WolverineOpeningStatus.Found, deadLetter, null, !recorded);
    }

    private static async Task<WolverineDeadLetterPage> QueryPageAsync(WolverineStoreEntry entry, WolverineDeadLetterFilter filter, CancellationToken cancellationToken)
    {
        IDeadLetters deadLetters = entry.MessageStore.DeadLetters;
        WolverineDeadLetterFeatures features = FeaturesOf(deadLetters);

        DeadLetterEnvelopeQuery query = BuildQuery(filter, features, PageSize, filter.Page);

        Task<DeadLetterEnvelopeResults> fetch = deadLetters.QueryAsync(query, cancellationToken);
        await Observed(fetch).WaitAsync(cancellationToken).ConfigureAwait(false);
        DeadLetterEnvelopeResults results = fetch.Result;

        List<WolverineDeadLetterRow> rows = [];

        foreach (DeadLetterEnvelope deadLetter in results.Envelopes)
        {
            rows.Add(new WolverineDeadLetterRow(
                deadLetter.Id,
                deadLetter.MessageType,
                deadLetter.ExceptionType,
                WolverineDisplay.AddressesIn(deadLetter.ExceptionMessage),
                WolverineDisplay.Address(deadLetter.ReceivedAt),
                WolverineTenant.Normalize(deadLetter.Envelope.TenantId),
                WolverineDisplay.Recorded(deadLetter.FailedAt) ?? WolverineDisplay.Recorded(deadLetter.SentAt),
                deadLetter.Replayable,
                deadLetter.ReplayCount,
                deadLetter.ArchivedAt is not null,
                IsSentTime(deadLetter)));
        }

        int total = results.TotalCount;
        int? replayable = null;

        if (filter.Replayable == true)
        {
            replayable = total;
        }
        else if (filter.Replayable is null && total is > 0 and <= ReplayableCountLimit)
        {
            // One row, for Wolverine's exact count of the replayable ones among what the same filter matches.
            DeadLetterEnvelopeQuery counting = BuildQuery(filter with { Replayable = true }, features, 1, 1);
            Task<DeadLetterEnvelopeResults> count = deadLetters.QueryAsync(counting, cancellationToken);
            await Observed(count).WaitAsync(cancellationToken).ConfigureAwait(false);
            replayable = count.Result.TotalCount;
        }

        return new WolverineDeadLetterPage(rows, total, replayable, features, SharedByTenants(entry, rows.Any(static x => x.TenantId is not null)));
    }

    /// <summary>Wolverine's exact count of what <paramref name="filter" /> matches, by the same query the list sends (one more query of one row): what a write on a filtered set counts again before it runs.</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="filter">The view whose matches are counted.</param>
    /// <param name="cancellationToken">Cancelled at the read's timeout.</param>
    internal static async Task<int> CountMatchingAsync(WolverineStoreEntry entry, WolverineDeadLetterFilter filter, CancellationToken cancellationToken)
    {
        IDeadLetters deadLetters = entry.MessageStore.DeadLetters;
        DeadLetterEnvelopeQuery query = BuildQuery(filter, FeaturesOf(deadLetters), 1, 1);

        Task<DeadLetterEnvelopeResults> count = deadLetters.QueryAsync(query, cancellationToken);
        await Observed(count).WaitAsync(cancellationToken).ConfigureAwait(false);

        return count.Result.TotalCount;
    }

    /// <summary>
    /// The distinct message types of the dead letters a replay of selected rows would mark, each row read by its id (<c>DeadLetterEnvelopeByIdAsync</c>, the read of one dead letter): a read is never selected by message ids (hard rule 18), so this
    /// is at most one read of a page's worth of rows, one after the other, under the caller's one runner. A row that no longer exists contributes no type.
    /// </summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="ids">The rows named; at most <see cref="WolverineDeadLetterWrites.MaxSelected" />.</param>
    /// <param name="cancellationToken">Cancelled at the read's timeout.</param>
    internal static async Task<string[]> MessageTypesOfAsync(WolverineStoreEntry entry, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        List<string> types = [];

        foreach (Guid id in ids)
        {
            if (await LoadOneAsync(entry, id, cancellationToken).ConfigureAwait(false) is { } loaded)
            {
                types.Add(MessageTypeOf(loaded));
            }
        }

        return [.. types.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The message type of a dead letter read by its id: the read service's alone is the one that reads a row's members.</summary>
    /// <param name="loaded">What <see cref="LoadOneAsync" /> read.</param>
    internal static string MessageTypeOf(WolverineLoadedDeadLetter loaded) => loaded.Row.MessageType;

    /// <summary>The message types of the dead letters <paramref name="filter" /> matches: the keys of the groups of that dimension under the same filters (one read of the counts, never of a row).</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="filter">The view the visitor confirmed.</param>
    /// <param name="cancellationToken">Cancelled at the read's timeout.</param>
    internal static async Task<string[]> MessageTypesOfAsync(WolverineStoreEntry entry, WolverineDeadLetterFilter filter, CancellationToken cancellationToken)
    {
        WolverineDeadLetterGroups groups = await QueryGroupsAsync(entry, filter with { Grouping = WolverineGrouping.MessageType, Page = 1 }, cancellationToken).ConfigureAwait(false);

        return [.. groups.Groups.Select(static x => x.Key).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The query a write on a filtered set sends: the list's own query for the view (the same function builds both), with no paging that matters to a statement.</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="filter">The view the visitor confirmed.</param>
    internal static DeadLetterEnvelopeQuery BuildFilterQuery(WolverineStoreEntry entry, WolverineDeadLetterFilter filter) =>
        BuildQuery(filter, FeaturesOf(entry.MessageStore.DeadLetters), 1, 1);

    /// <summary>
    /// Whether the list is every tenant's and should say so: the store is not exclusively one tenant's and it holds tenant ids, or a row of the page has a tenant (Wolverine's default tenant is none). A store of an application with
    /// no tenancy has neither, and the sentence would only be noise.
    /// </summary>
    internal static bool SharedByTenants(WolverineStoreEntry entry, bool rowHasTenant) => entry.ExclusiveTenant is null && (entry.TenantIds.Count > 0 || rowHasTenant);

    private static async Task<WolverineDeadLetterGroups> QueryGroupsAsync(WolverineStoreEntry entry, WolverineDeadLetterFilter filter, CancellationToken cancellationToken)
    {
        IDeadLetters deadLetters = entry.MessageStore.DeadLetters;
        WolverineDeadLetterFeatures features = FeaturesOf(deadLetters);

        DeadLetterSummaryOptions options = new()
        {
            Grouping = filter.Grouping switch
            {
                WolverineGrouping.MessageType => DeadLetterGrouping.MessageType,
                WolverineGrouping.ExceptionType => DeadLetterGrouping.ExceptionType,
                WolverineGrouping.Endpoint => DeadLetterGrouping.Endpoint,
                _ => DeadLetterGrouping.FailureGroup,
            },
            Query = BuildQuery(filter, features, PageSize, 1),
        };

        // The service name only labels what comes back (read in Wolverine's own stores at 7.0.0): none is given.
        Task<IReadOnlyList<DeadLetterGroupSummary>> fetch = deadLetters.SummarizeAllAsync(string.Empty, options, cancellationToken);
        await Observed(fetch).WaitAsync(cancellationToken).ConfigureAwait(false);

        List<WolverineDeadLetterGroup> groups = [];

        foreach (DeadLetterGroupSummary summary in fetch.Result)
        {
            // Only an endpoint's key is an address; the others are names of types and groups, which the address may carry.
            string key = filter.Grouping == WolverineGrouping.Endpoint ? WolverineDisplay.Address(summary.Key) : summary.Key;

            groups.Add(new WolverineDeadLetterGroup(key, summary.Title is { } title ? WolverineDisplay.AddressesIn(title) : null, summary.Count, WolverineDisplay.Recorded(summary.FirstFailedAt), WolverineDisplay.Recorded(summary.LastFailedAt), string.Equals(key, summary.Key, StringComparison.Ordinal)));
        }

        return new WolverineDeadLetterGroups(groups, features, SharedByTenants(entry, false));
    }

    /// <summary>Reads one dead letter's row and its tenant and maps nothing: no body is decoded and no header read until the visitor has been asked (<see cref="Describe" />).</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="id">The dead letter's id.</param>
    /// <param name="cancellationToken">Cancelled at the read's timeout.</param>
    internal static async Task<WolverineLoadedDeadLetter?> LoadOneAsync(WolverineStoreEntry entry, Guid id, CancellationToken cancellationToken)
    {
        IDeadLetters deadLetters = entry.MessageStore.DeadLetters;

        // Wolverine's member takes no token: the runner's wait is the timeout's. No tenant is given (a store of one database ignores it).
        Task<DeadLetterEnvelope?> fetch = deadLetters.DeadLetterEnvelopeByIdAsync(id, null);
        await Observed(fetch).WaitAsync(cancellationToken).ConfigureAwait(false);

        return fetch.Result is { } row ? new WolverineLoadedDeadLetter(row, WolverineTenant.Normalize(row.Envelope.TenantId), row.ArchivedAt is not null) : null;
    }

    /// <summary>Maps a dead letter the visitor may open: its facts, its headers and its body as bytes decided into a shown kind. Never called for one the visitor was refused.</summary>
    /// <param name="entry">The store in scope.</param>
    /// <param name="loaded">What <see cref="LoadOneAsync" /> read.</param>
    internal static WolverineDeadLetterDetail Describe(WolverineStoreEntry entry, WolverineLoadedDeadLetter loaded)
    {
        IDeadLetters deadLetters = entry.MessageStore.DeadLetters;
        DeadLetterEnvelope deadLetter = loaded.Row;

        Envelope envelope = deadLetter.Envelope;

        // The stored body, as bytes. A dead letter with none stored makes Wolverine's getter throw (there is no message to serialize): that is "no body stored", never a failure of the read.
        byte[]? data;

        try
        {
            data = envelope.Data;
        }
        catch (Exception)
        {
            data = null;
        }

        List<WolverineHeader> headers = [];

        foreach (KeyValuePair<string, string?> header in envelope.Headers)
        {
            headers.Add(WolverineHeader.Of(header.Key, header.Value));
        }

        headers.Sort(static (left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));

        return new WolverineDeadLetterDetail(
            deadLetter.Id,
            deadLetter.MessageType,
            deadLetter.ExceptionType,
            WolverineDisplay.AddressesIn(deadLetter.ExceptionMessage),
            Empty(deadLetter.FailureTitle) is { } failureTitle ? WolverineDisplay.AddressesIn(failureTitle) : null,
            Empty(deadLetter.FailureGroup),
            WolverineDisplay.Address(deadLetter.ReceivedAt),
            WolverineDisplay.Address(deadLetter.Source),
            envelope.Destination is { } destination ? WolverineDisplay.Address(destination.ToString()) : null,
            envelope.ReplyUri is { } reply ? WolverineDisplay.Address(reply.ToString()) : null,
            loaded.TenantId,
            Empty(envelope.CorrelationId),
            envelope.ConversationId == Guid.Empty ? null : envelope.ConversationId.ToString("D", CultureInfo.InvariantCulture),
            Empty(envelope.SagaId),
            WolverineDisplay.Recorded(deadLetter.FailedAt) ?? WolverineDisplay.Recorded(deadLetter.SentAt),
            WolverineDisplay.Recorded(deadLetter.SentAt),
            deadLetter.ExecutionTime,
            deadLetter.Replayable,
            envelope.Attempts,
            deadLetter.ReplayCount,
            deadLetter.LastReplayedAt,
            deadLetter.ArchivedAt,
            headers,
            WolverineBody.Describe(data, envelope.ContentType),
            FeaturesOf(deadLetters),
            IsSentTime(deadLetter));
    }

    /// <summary>Whether the time shown as a dead letter's failure time is the time it was sent (#274): Wolverine recorded no failure time (none, or minus infinity) and recorded a sent time.</summary>
    private static bool IsSentTime(DeadLetterEnvelope deadLetter) =>
        WolverineDisplay.Recorded(deadLetter.FailedAt) is null && WolverineDisplay.Recorded(deadLetter.SentAt) is not null;

    /// <summary>The query a view sends to Wolverine: the filters the store can apply and nothing else (no header, no tenant, no message ids).</summary>
    internal static DeadLetterEnvelopeQuery BuildQuery(WolverineDeadLetterFilter filter, WolverineDeadLetterFeatures features, int pageSize, int page)
    {
        DeadLetterEnvelopeQuery query = new()
        {
            PageSize = pageSize,
            PageNumber = page,
            MessageType = filter.MessageType,
            ExceptionType = filter.ExceptionType,
            ReceivedAt = filter.Endpoint,
            Replayable = filter.Replayable,
        };

        if (filter.From is not null || filter.To is not null)
        {
            query.Range = new TimeRange(filter.From, filter.To);
            query.RangeOn = DeadLetterTimeField.FailedAt;
        }

        if (features.ExceptionMessage && filter.ExceptionMessage is not null)
        {
            query.ExceptionMessage = filter.ExceptionMessage;
            query.ExceptionMessageMatch = DeadLetterMessageMatch.Contains;
        }

        if (features.FailureGroups && filter.FailureGroup is not null)
        {
            query.FailureGroup = filter.FailureGroup;
        }

        if (features.Archive && filter.Archived != WolverineArchived.Exclude)
        {
            query.Archived = filter.Archived == WolverineArchived.Only ? DeadLetterArchiveFilter.Only : DeadLetterArchiveFilter.Any;
        }

        return query;
    }

    internal static WolverineDeadLetterFeatures FeaturesOf(IDeadLetters deadLetters)
    {
        DeadLetterCapabilities capabilities = deadLetters.Capabilities;

        return new WolverineDeadLetterFeatures(
            (capabilities & DeadLetterCapabilities.FailureGroups) != 0,
            (capabilities & DeadLetterCapabilities.ExceptionMessageMatching) != 0,
            (capabilities & DeadLetterCapabilities.ArchiveAndRestore) != 0,
            (capabilities & DeadLetterCapabilities.ReplayHistory) != 0);
    }

    private static string? Empty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    /// <summary>
    /// A read abandoned at the timeout may fault later: its failure is observed here, so that it is no unobserved task exception (the runner has already said the read failed). Taken as a plain <see cref="Task" /> so
    /// that awaiting it puts no type of Wolverine's in the compiler's awaiter machinery, which the allow-list would have to name by a generated name.
    /// </summary>
    internal static Task Observed(Task task)
    {
        _ = task.ContinueWith(static finished => _ = finished.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        return task;
    }
}
