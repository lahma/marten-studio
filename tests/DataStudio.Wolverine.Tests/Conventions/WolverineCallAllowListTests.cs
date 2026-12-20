using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

using JasperFx.CodeGeneration.Frames;
using JasperFx.Core;
using JasperFx.MultiTenancy;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Wolverine;
using Wolverine.Configuration;
using Wolverine.Configuration.Capabilities;
using Wolverine.Logging;
using Wolverine.Persistence;
using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;
using Wolverine.Persistence.Durability.ScheduledMessageManagement;
using Wolverine.Persistence.Sagas;
using Wolverine.Runtime;
using Wolverine.Runtime.Agents;
using Wolverine.Runtime.Handlers;
using Wolverine.Runtime.Serialization;
using Wolverine.Transports;
using Wolverine.Transports.Sending;

namespace DataStudio.Wolverine.Tests.Conventions;

/// <summary>
/// Hard rule 18 and D57, "The allow-list": the Wolverine module calls only the members of Wolverine's and JasperFx's store API that <see cref="Allowed" /> names. The compiled module
/// (<c>DataStudio.Wolverine.dll</c>) is read at the IL, so a call in a lambda, a closure or an async state machine is found and a comment that mentions a call is not. These are reported, each by a
/// detection of its own that a fixture case proves (<see cref="Detections" />): <b>a call</b> (<c>call</c>, <c>callvirt</c>, <c>newobj</c>, <c>ldftn</c>, <c>ldvirtftn</c>) whose target is declared in an assembly whose name starts
/// with <c>Wolverine</c> or <c>JasperFx</c>; <b>a call of a generic method</b> declared elsewhere whose type arguments include such a type (<c>GetService&lt;IWolverineRuntime&gt;()</c> resolves Wolverine's runtime);
/// <b>a call of a member of <c>IDisposable</c>, <c>IAsyncDisposable</c>, <c>IHostedService</c> or <c>IHostedLifecycleService</c> on a receiver that can be a Wolverine or JasperFx object</b>, because disposing or stopping one would close
/// the host's store or stop its runtime (the receiver's static type is read from the instruction that loads it, so the module's own <c>foreach</c>, <c>using</c> and <c>await using</c> of the BCL's are not reported; what cannot be traced is); and <b>a load or store of a field</b> declared on such a type. Three more close the ways round those: <b>a disposable handed to a parameter</b> of type <c>IDisposable</c>, <c>IAsyncDisposable</c>, <c>IHostedService</c> or <c>IHostedLifecycleService</c> is judged as a receiver is (<c>await using (store.ConfigureAwait(false))</c> disposes the store through a struct that implements none of the four); <b>a type token</b> (<c>typeof</c>) of a type of such an assembly is reported by the calling type and the token's type (<c>GetService(typeof(IWolverineRuntime))</c> resolves Wolverine without a generic argument); and <b>a receiver whose static type is an unsealed base type or an interface of a public Wolverine or JasperFx type</b> (<c>BackgroundService</c>, which <c>HeartbeatBackgroundService</c> derives from) cannot be told from that type, so it is reported, with <c>IEnumerator&lt;T&gt;</c> and <c>IAsyncEnumerator&lt;T&gt;</c> the exceptions (disposing an enumerator ends that enumeration, never its source). A token that cannot be resolved is a failure, never a skip.
/// </summary>
/// <remarks>
/// <para>
/// An entry is keyed by the caller (the outermost studio type, so a closure's call is its owner's), the type that declares the member and the member's full signature (<c>MethodBase.ToString()</c>), so that one
/// overload's entry never allows another (<c>IDeadLetters.SummarizeAllAsync</c> has two). It is checked both ways: a call that is not on the list fails, and an entry that no call uses fails, because a stale entry would
/// let the next call through unseen. An entry that cannot be resolved on its target fails. A gate is <c>read</c>, a capability, or <c>own resource</c> (a call on an object the module made itself, such as the
/// <c>CancellationTokenSource</c> of its read runner); there is none of the last yet.
/// </para>
/// <para>
/// <b>What is not here, on purpose.</b> The members of <see cref="Banned" />: those that send, run a handler, migrate, claim, refresh a tenancy (which migrates a newly found tenant database), load a whole table with its
/// bodies, deserialize a body or build a message's routing, and the disposal and hosted-service members of any Wolverine or JasperFx type. A banned member is banned on every type that implements the banned interface:
/// <c>MultiTenantedMessageStore</c> is public and implements <c>IMessageInbox</c>, <c>IMessageOutbox</c>, <c>IMessageStoreAdmin</c> and <c>IDeadLetters</c>. <c>ReplayMatchingAsync</c> and <c>DiscardMatchingAsync</c> of
/// <c>IDeadLetters</c> join the list when the module's writes do, each gated by its capability. Not proven complete: <c>WolverineReadsWriteNothingLiveTests</c> of the live suite is what sees a read this list misses.
/// </para>
/// </remarks>
public partial class WolverineCallAllowListTests
{
    private static readonly Assembly Module = typeof(WolverineModuleOptions).Assembly;

    private const BindingFlags AllDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private const BindingFlags AllMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private const string Parts = "DataStudio.Wolverine.Services.WolverineRuntimeStoreParts";

    private const string Catalog = "DataStudio.Wolverine.Services.WolverineStoreCatalog";

    private const string Stores = "DataStudio.Wolverine.Services.WolverineStoresService";

    private const string DeadLetters = "DataStudio.Wolverine.Services.WolverineDeadLettersService";

    private const string Writes = "DataStudio.Wolverine.Services.WolverineDeadLetterWrites";

    private const string Durability = "DataStudio.Wolverine.Services.WolverineRuntimeDurabilityParts";

    private const string Stuck = "DataStudio.Wolverine.Services.WolverineStuckMessagesService";

    private const string Scheduled = "DataStudio.Wolverine.Services.WolverineScheduledMessagesService";

    private const string Nodes = "DataStudio.Wolverine.Services.WolverineNodesService";

    private const string HandlerParts = "DataStudio.Wolverine.Services.WolverineRuntimeHandlerParts";

    private const string AgentParts = "DataStudio.Wolverine.Services.WolverineRuntimeAgentParts";

    /// <summary>
    /// The calls the module makes today: the outermost studio type that makes it (full name), the type that declares the member, the member's full signature and what gates it.
    /// </summary>
    private static readonly (string Type, Type Target, string Signature, string Needs)[] Allowed =
    [
        (Parts, typeof(IWolverineRuntime), "Wolverine.Persistence.MessageStoreCollection get_Stores()", "read: the stores the runtime already holds"),
        (Parts, typeof(MessageStoreCollection), "Wolverine.Persistence.Durability.IMessageStore get_Main()", "read: the main store, which is a composite when the application's main store is multi-tenanted"),
        (Parts, typeof(MessageStoreCollection), "System.Collections.Generic.IReadOnlyList`1[Wolverine.Persistence.Durability.MultiTenantedMessageStore] get_MultiTenanted()", "read: the multi-tenanted stores Wolverine already holds; never FindAllAsync or a refresh"),
        (Parts, typeof(MultiTenantedMessageStore), "Wolverine.Persistence.Durability.IMessageStore get_Main()", "read: a multi-tenanted store's main database"),
        (Parts, typeof(MultiTenantedMessageStore), "Wolverine.Persistence.Durability.ITenantedMessageSource get_Source()", "read: its tenancy, asked for its active databases only"),
        (Parts, typeof(ITenantedSource<IMessageStore>), "System.Collections.Generic.IReadOnlyList`1[Wolverine.Persistence.Durability.IMessageStore] AllActive()", "read: the tenant databases Wolverine has already found, from memory; RefreshAsync is banned"),
        (Parts, typeof(AncillaryMessageStore), "Wolverine.Persistence.Durability.IMessageStore get_Inner()", "read: the store inside an ancillary store of the container"),
        (Parts, typeof(ServiceProviderServiceExtensions), "Wolverine.Runtime.IWolverineRuntime GetService[IWolverineRuntime](System.IServiceProvider)", "read: the runtime, resolved only once the host has started"),
        (Parts, typeof(ServiceProviderServiceExtensions), "System.Collections.Generic.IEnumerable`1[Wolverine.Persistence.Durability.AncillaryMessageStore] GetServices[AncillaryMessageStore](System.IServiceProvider)", "read: the ancillary stores of the container, built by the time the host has started"),
        (Parts, typeof(ServiceProviderServiceExtensions), "System.Collections.Generic.IEnumerable`1[Wolverine.Persistence.Durability.IMessageStore] GetServices[IMessageStore](System.IServiceProvider)", "read: the stores registered directly, which Wolverine demotes to ancillary when two claim to be the main one"),
        (Parts, typeof(IWolverineRuntime), "typeof: Wolverine.Runtime.IWolverineRuntime", "read: asks the registrations whether the host has a Wolverine runtime, which resolves nothing (IServiceProviderIsService.IsService)"),
        (Catalog, typeof(IMessageStore), "Wolverine.Persistence.Durability.MessageStoreRole get_Role()", "read: whether a store is a composite, whose parts are listed instead"),
        (Catalog, typeof(IMessageStore), "System.Uri get_Uri()", "read: the store's key, as Wolverine writes it"),
        (Catalog, typeof(IMessageStore), "System.Collections.Generic.List`1[System.String] get_TenantIds()", "read: the tenant ids a store holds, copied"),
        (Stores, typeof(IMessageStore), "Wolverine.Persistence.Durability.IMessageStoreAdmin get_Admin()", "read: the store's admin, for the one count read below"),
        (Stores, typeof(IMessageStoreAdmin), "System.Threading.Tasks.Task`1[Wolverine.Logging.PersistedCounts] FetchCountsAsync()", "read: Wolverine's exact counts of one store, one query per store per refresh interval; loads no row and no body"),
        (Stores, typeof(PersistedCounts), "Int32 get_Incoming()", "read: the durable inbox's count"),
        (Stores, typeof(PersistedCounts), "Int32 get_Scheduled()", "read: the scheduled messages' count"),
        (Stores, typeof(PersistedCounts), "System.Nullable`1[System.Int32] get_ScheduledDue()", "read: how many scheduled messages are due, when the store reports it"),
        (Stores, typeof(PersistedCounts), "Int32 get_Outgoing()", "read: the durable outbox's count"),
        (Stores, typeof(PersistedCounts), "System.Nullable`1[System.DateTimeOffset] get_OldestOutgoing()", "read: when the oldest outgoing message was persisted, when the store reports it"),
        (Stores, typeof(PersistedCounts), "Int32 get_Handled()", "read: the handled messages kept for idempotency"),
        (Stores, typeof(PersistedCounts), "Int32 get_DeadLetter()", "read: the dead letters' count"),
        (DeadLetters, typeof(TimeRange), "Void .ctor(System.Nullable`1[System.DateTimeOffset], System.Nullable`1[System.DateTimeOffset])", "read: the failure time's range of the query"),
        (DeadLetters, typeof(Envelope), "Byte[] get_Data()", "read: the stored body's bytes, shown by JsonView or as a size and never deserialized; with none stored the getter throws and the service reads that as no body"),
        (DeadLetters, typeof(Envelope), "Int32 get_Attempts()", "read: a fact of the envelope shown beside its body (headers are masked where they carry a credential)"),
        (DeadLetters, typeof(Envelope), "System.Collections.Generic.Dictionary`2[System.String,System.String] get_Headers()", "read: a fact of the envelope shown beside its body (headers are masked where they carry a credential)"),
        (DeadLetters, typeof(Envelope), "System.Guid get_ConversationId()", "read: a fact of the envelope shown beside its body (headers are masked where they carry a credential)"),
        (DeadLetters, typeof(Envelope), "System.String get_ContentType()", "read: a fact of the envelope shown beside its body (headers are masked where they carry a credential)"),
        (DeadLetters, typeof(Envelope), "System.String get_CorrelationId()", "read: a fact of the envelope shown beside its body (headers are masked where they carry a credential)"),
        (DeadLetters, typeof(Envelope), "System.String get_SagaId()", "read: a fact of the envelope shown beside its body (headers are masked where they carry a credential)"),
        (DeadLetters, typeof(Envelope), "System.String get_TenantId()", "read: a fact of the envelope shown beside its body (headers are masked where they carry a credential)"),
        (DeadLetters, typeof(Envelope), "System.Uri get_Destination()", "read: a fact of the envelope shown beside its body (headers are masked where they carry a credential)"),
        (DeadLetters, typeof(Envelope), "System.Uri get_ReplyUri()", "read: a fact of the envelope shown beside its body (headers are masked where they carry a credential)"),
        (DeadLetters, typeof(DeadLetterEnvelope), "Boolean get_Replayable()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "Int32 get_ReplayCount()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.DateTimeOffset get_SentAt()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.Guid get_Id()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.Nullable`1[System.DateTimeOffset] get_ArchivedAt()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.Nullable`1[System.DateTimeOffset] get_ExecutionTime()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.Nullable`1[System.DateTimeOffset] get_FailedAt()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.Nullable`1[System.DateTimeOffset] get_LastReplayedAt()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.String get_ExceptionMessage()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.String get_ExceptionType()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.String get_FailureGroup()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.String get_FailureTitle()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.String get_MessageType()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.String get_ReceivedAt()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "System.String get_Source()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelope), "Wolverine.Envelope get_Envelope()", "read: a fact of one dead letter's row, shown in the table or beside its body"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void .ctor()", "read: builds the query or the options Wolverine is asked with, which sends nothing"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_Archived(System.Nullable`1[Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterArchiveFilter])", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_ExceptionMessage(System.String)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_ExceptionMessageMatch(System.Nullable`1[Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterMessageMatch])", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_ExceptionType(System.String)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_FailureGroup(System.String)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_MessageType(System.String)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_PageNumber(Int32)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_PageSize(Int32)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_Range(JasperFx.Core.TimeRange)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_RangeOn(Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterTimeField)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_ReceivedAt(System.String)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeQuery), "Void set_Replayable(System.Nullable`1[System.Boolean])", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterEnvelopeResults), "Int32 get_TotalCount()", "read: the page of dead letters and Wolverine's exact count"),
        (DeadLetters, typeof(DeadLetterEnvelopeResults), "System.Collections.Generic.List`1[Wolverine.Persistence.Durability.DeadLetterEnvelope] get_Envelopes()", "read: the page of dead letters and Wolverine's exact count"),
        (DeadLetters, typeof(DeadLetterGroupSummary), "Int32 get_Count()", "read: a group of the grouped table"),
        (DeadLetters, typeof(DeadLetterGroupSummary), "System.Nullable`1[System.DateTimeOffset] get_FirstFailedAt()", "read: a group of the grouped table"),
        (DeadLetters, typeof(DeadLetterGroupSummary), "System.Nullable`1[System.DateTimeOffset] get_LastFailedAt()", "read: a group of the grouped table"),
        (DeadLetters, typeof(DeadLetterGroupSummary), "System.String get_Key()", "read: a group of the grouped table"),
        (DeadLetters, typeof(DeadLetterGroupSummary), "System.String get_Title()", "read: a group of the grouped table"),
        (DeadLetters, typeof(DeadLetterSummaryOptions), "Void .ctor()", "read: builds the query or the options Wolverine is asked with, which sends nothing"),
        (DeadLetters, typeof(DeadLetterSummaryOptions), "Void set_Grouping(Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterGrouping)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(DeadLetterSummaryOptions), "Void set_Query(Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterEnvelopeQuery)", "read: one filter or option of the query Wolverine is asked with (never Headers, TenantId or MessageIds)"),
        (DeadLetters, typeof(IDeadLetters), "System.Threading.Tasks.Task`1[System.Collections.Generic.IReadOnlyList`1[Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterGroupSummary]] SummarizeAllAsync(System.String, Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterSummaryOptions, System.Threading.CancellationToken)", "read: the options overload, counts per group over the same filters; the service name only labels the result (read in 7.0.0's MessageDatabase), so none is given"),
        (DeadLetters, typeof(IDeadLetters), "System.Threading.Tasks.Task`1[Wolverine.Persistence.Durability.DeadLetterEnvelope] DeadLetterEnvelopeByIdAsync(System.Guid, System.String)", "read: one dead letter by its id, no tenant (a store of one database ignores it); its own tenant is what the policy is asked afterwards"),
        (DeadLetters, typeof(IDeadLetters), "System.Threading.Tasks.Task`1[Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterEnvelopeResults] QueryAsync(Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterEnvelopeQuery, System.Threading.CancellationToken)", "read: Wolverine's own query of one store's dead letters, 50 a page, with the filters of the address and never Headers, TenantId or MessageIds; its count is exact"),
        (DeadLetters, typeof(IDeadLetters), "Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterCapabilities get_Capabilities()", "read: which filters and columns the store supports"),
        (DeadLetters, typeof(IMessageStore), "Wolverine.Persistence.Durability.IDeadLetters get_DeadLetters()", "read: the store's own dead letters, never a composite's"),

        // WM-6: the module's only writes, in one service, in the order capability, store, authorization, recount, operation, audit.
        (Writes, typeof(IMessageStore), "Wolverine.Persistence.Durability.IDeadLetters get_DeadLetters()", "ReplayDeadLetters: the store's own dead letters, never a composite's (and DiscardDeadLetters)"),
        (Writes, typeof(IDeadLetters), "System.Threading.Tasks.Task`1[Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterOperationResult] ReplayMatchingAsync(Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterEnvelopeQuery, System.Threading.CancellationToken)", "ReplayDeadLetters: marks the dead letters the query names replayable (one update over its where clause, archived ones excluded); the studio sends nothing and runs no handler"),
        (Writes, typeof(IDeadLetters), "System.Threading.Tasks.Task`1[Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterOperationResult] DiscardMatchingAsync(Wolverine.Persistence.Durability.DeadLetterManagement.DeadLetterEnvelopeQuery, System.Threading.CancellationToken)", "DiscardDeadLetters: deletes the dead letters the query names (one delete over its where clause)"),
        (Writes, typeof(DeadLetterEnvelopeQuery), "Void .ctor(System.Guid[])", "ReplayDeadLetters: the query of one dead letter or of the rows selected on a page, which names their ids and nothing else; never empty, since a query with no ids matches everything (and DiscardDeadLetters)"),
        (Writes, typeof(DeadLetterOperationResult), "System.Nullable`1[System.Int32] get_Affected()", "read: how many dead letters the write affected, or none when the store does not report it"),
        (Durability, typeof(IWolverineRuntime), "Wolverine.WolverineOptions get_Options()", "read: the application's options, in memory"),
        (Durability, typeof(WolverineOptions), "Wolverine.DurabilitySettings get_Durability()", "read: the application's durability settings, in memory"),
        (Durability, typeof(DurabilitySettings), "Wolverine.DurabilityMode get_Mode()", "read: whether the durability mode runs a durability agent, which a replay's dialog says"),
        (Durability, typeof(ServiceProviderServiceExtensions), "Wolverine.Runtime.IWolverineRuntime GetService[IWolverineRuntime](System.IServiceProvider)", "read: the runtime, resolved only once a visitor has opened a dialog, which the host's start precedes"),

        // WM-7: the Stuck messages and Scheduled messages pages, whole-store reads on the store's own interfaces.
        (Durability, typeof(DurabilitySettings), "System.Nullable`1[System.TimeSpan] get_InboxStaleTime()", "read: the inbox stale time in force, which the Stuck messages page names"),
        (Durability, typeof(DurabilitySettings), "System.Nullable`1[System.TimeSpan] get_OutboxStaleTime()", "read: the outbox stale time in force, which the Stuck messages page names"),
        (Stuck, typeof(IDurabilityPassInboxSource), "System.Threading.Tasks.Task`1[System.Int32] CountRecoverableIncomingAsync(System.Nullable`1[System.DateTimeOffset], System.Guid[], System.Threading.CancellationToken)", "read: what no node is moving, as Wolverine counts and lists it; the count first, then the first 50 rows of a finding that has any; never claims, restarts, reassigns or releases a row (the count of the inbox rows no live node is handling)"),
        (Stuck, typeof(IDurabilityPassInboxSource), "System.Threading.Tasks.Task`1[System.Collections.Generic.IReadOnlyList`1[Wolverine.Envelope]] LoadRecoverableIncomingAsync(System.Nullable`1[System.DateTimeOffset], System.Guid[], Int32, System.Threading.CancellationToken)", "read: what no node is moving, as Wolverine counts and lists it; the count first, then the first 50 rows of a finding that has any; never claims, restarts, reassigns or releases a row (the first 50; the envelope's facts only, its Data is never read)"),
        (Stuck, typeof(IDurabilityPassInboxSource), "System.Threading.Tasks.Task`1[System.Int32] CountDueScheduledAsync(System.DateTimeOffset, System.Guid[], System.Threading.CancellationToken)", "read: what no node is moving, as Wolverine counts and lists it; the count first, then the first 50 rows of a finding that has any; never claims, restarts, reassigns or releases a row (the count of scheduled messages past due)"),
        (Stuck, typeof(IDurabilityPassInboxSource), "System.Threading.Tasks.Task`1[System.Collections.Generic.IReadOnlyList`1[Wolverine.Envelope]] LoadDueScheduledAsync(System.DateTimeOffset, System.Guid[], Int32, System.Threading.CancellationToken)", "read: what no node is moving, as Wolverine counts and lists it; the count first, then the first 50 rows of a finding that has any; never claims, restarts, reassigns or releases a row (the first 50; the envelope's facts only, its Data is never read)"),
        (Stuck, typeof(IStaleOutgoingSource), "System.Threading.Tasks.Task`1[System.Int32] CountStaleOutgoingAsync(System.Nullable`1[System.DateTimeOffset], System.Guid[], System.Threading.CancellationToken)", "read: what no node is moving, as Wolverine counts and lists it; the count first, then the first 50 rows of a finding that has any; never claims, restarts, reassigns or releases a row (the count of outbox rows no node owns)"),
        (Stuck, typeof(IStaleOutgoingSource), "System.Threading.Tasks.Task`1[System.Collections.Generic.IReadOnlyList`1[Wolverine.Envelope]] LoadStaleOutgoingAsync(System.Nullable`1[System.DateTimeOffset], System.Guid[], Int32, System.Threading.CancellationToken)", "read: what no node is moving, as Wolverine counts and lists it; the count first, then the first 50 rows of a finding that has any; never claims, restarts, reassigns or releases a row (the first 50, oldest first; the envelope's facts only, its Data is never read)"),
        (Stuck, typeof(Envelope), "System.Guid get_Id()", "read: a fact of a stuck envelope shown in the finding's table; its body is never read"),
        (Stuck, typeof(Envelope), "System.String get_MessageType()", "read: a fact of a stuck envelope shown in the finding's table; its body is never read"),
        (Stuck, typeof(Envelope), "Int32 get_OwnerId()", "read: a fact of a stuck envelope shown in the finding's table; its body is never read"),
        (Stuck, typeof(Envelope), "System.DateTimeOffset get_SentAt()", "read: a fact of a stuck envelope shown in the finding's table; its body is never read"),
        (Stuck, typeof(Envelope), "System.Nullable`1[System.DateTimeOffset] get_ScheduledTime()", "read: a fact of a stuck envelope shown in the finding's table; its body is never read"),
        (Stuck, typeof(Envelope), "System.Uri get_Destination()", "read: a fact of a stuck envelope shown in the finding's table; its body is never read"),
        (Stuck, typeof(Envelope), "Int32 get_Attempts()", "read: a fact of a stuck envelope shown in the finding's table; its body is never read"),
        (Stuck, typeof(Envelope), "System.String get_TenantId()", "read: a fact of a stuck envelope shown in the finding's table; its body is never read"),
        (Scheduled, typeof(IDurabilityPassInboxSource), "System.Threading.Tasks.Task`1[System.Int32] CountDueScheduledAsync(System.DateTimeOffset, System.Guid[], System.Threading.CancellationToken)", "read: how many scheduled messages are due now, when the store implements the interface (a type test)"),
        (Scheduled, typeof(IMessageStore), "Wolverine.Persistence.Durability.ScheduledMessageManagement.IScheduledMessages get_ScheduledMessages()", "read: the store's own scheduled messages, never a composite's and never IWolverineRuntime.QueryScheduledAsync"),
        (Scheduled, typeof(IScheduledMessages), "System.Threading.Tasks.Task`1[Wolverine.Persistence.Durability.ScheduledMessageManagement.ScheduledMessageResults] QueryAsync(Wolverine.Persistence.Durability.ScheduledMessageManagement.ScheduledMessageQuery, System.Threading.CancellationToken)", "read: Wolverine's own query of one store's scheduled messages, 50 a page, with the message type and the due time's bounds and never a tenant, a saga id, a group id or message ids; its count is exact"),
        (Scheduled, typeof(IScheduledMessages), "System.Threading.Tasks.Task`1[System.Collections.Generic.IReadOnlyList`1[Wolverine.Persistence.Durability.ScheduledMessageManagement.ScheduledMessageCount]] SummarizeAsync(System.String, System.Threading.CancellationToken)", "read: counts per message type; the service name only labels the result (read in 7.0.0's MessageDatabase), so none is given"),
        (Scheduled, typeof(ScheduledMessageQuery), "Void .ctor()", "read: builds the query Wolverine is asked with, which sends nothing"),
        (Scheduled, typeof(ScheduledMessageQuery), "Void set_PageNumber(Int32)", "read: one filter or option of the query Wolverine is asked with (never TenantId, SagaId, GroupId or MessageIds)"),
        (Scheduled, typeof(ScheduledMessageQuery), "Void set_PageSize(Int32)", "read: one filter or option of the query Wolverine is asked with (never TenantId, SagaId, GroupId or MessageIds)"),
        (Scheduled, typeof(ScheduledMessageQuery), "Void set_ExecutionTimeFrom(System.Nullable`1[System.DateTimeOffset])", "read: one filter or option of the query Wolverine is asked with (never TenantId, SagaId, GroupId or MessageIds)"),
        (Scheduled, typeof(ScheduledMessageQuery), "Void set_ExecutionTimeTo(System.Nullable`1[System.DateTimeOffset])", "read: one filter or option of the query Wolverine is asked with (never TenantId, SagaId, GroupId or MessageIds)"),
        (Scheduled, typeof(ScheduledMessageResults), "Int32 get_TotalCount()", "read: a fact of the page of scheduled messages and Wolverine's exact count"),
        (Scheduled, typeof(ScheduledMessageResults), "System.Collections.Generic.List`1[Wolverine.Persistence.Durability.ScheduledMessageManagement.ScheduledMessageSummary] get_Messages()", "read: a fact of the page of scheduled messages and Wolverine's exact count"),
        (Scheduled, typeof(ScheduledMessageSummary), "System.Guid get_Id()", "read: a fact of one scheduled message of the table"),
        (Scheduled, typeof(ScheduledMessageSummary), "System.String get_MessageType()", "read: a fact of one scheduled message of the table"),
        (Scheduled, typeof(ScheduledMessageSummary), "System.Nullable`1[System.DateTimeOffset] get_ScheduledTime()", "read: a fact of one scheduled message of the table"),
        (Scheduled, typeof(ScheduledMessageSummary), "System.String get_Destination()", "read: a fact of one scheduled message of the table"),
        (Scheduled, typeof(ScheduledMessageSummary), "Int32 get_Attempts()", "read: a fact of one scheduled message of the table"),
        (Scheduled, typeof(ScheduledMessageSummary), "System.String get_TenantId()", "read: a fact of one scheduled message of the table"),
        (Scheduled, typeof(ScheduledMessageSummary), "Wolverine.Persistence.Durability.ScheduledMessageManagement.ScheduledMessageSource get_Source()", "read: a fact of one scheduled message of the table"),
        (Scheduled, typeof(ScheduledMessageSummary), "System.String get_SagaId()", "read: a fact of one scheduled message, shown when its row is opened"),
        (Scheduled, typeof(ScheduledMessageSummary), "System.String get_GroupId()", "read: a fact of one scheduled message, shown when its row is opened"),
        (Scheduled, typeof(ScheduledMessageCount), "System.String get_MessageType()", "read: a group of the grouped table"),
        (Scheduled, typeof(ScheduledMessageCount), "Int32 get_Count()", "read: a group of the grouped table"),

        // WM-7 follow-up: the stuck page's scheduled finding is cut off at the poller's interval.
        (Durability, typeof(DurabilitySettings), "System.TimeSpan get_ScheduledJobPollingTime()", "read: how often Wolverine's poller looks for scheduled messages, which the Stuck messages page's scheduled finding is cut off at"),

        // WM-8: Nodes and agents, whole-store reads of the main store's node persistence (two selects), and the stale node timeout.
        (Durability, typeof(DurabilitySettings), "System.TimeSpan get_StaleNodeTimeout()", "read: how long a node may miss its health check, which the Nodes and agents page judges a health check by"),
        (Nodes, typeof(IMessageStore), "Wolverine.Runtime.Agents.INodeAgentPersistence get_Nodes()", "read: the main store's node persistence, whose type's name says whether it keeps node records (read in 7.0.0: Nodes is a plain getter)"),
        (Nodes, typeof(INodeAgentPersistence), "System.Threading.Tasks.Task`1[Wolverine.Runtime.Agents.NodeAgentState] LoadNodeAgentStateAsync(System.Threading.CancellationToken)", "read: the main store's nodes, their agents and the agent restrictions: three selects in 7.0.0's PostgreSQL node persistence, taking no lock and claiming nothing"),
        (Nodes, typeof(INodeAgentPersistence), "System.Threading.Tasks.Task`1[System.Collections.Generic.IReadOnlyList`1[Wolverine.Runtime.Agents.NodeRecord]] FetchRecentRecordsAsync(Int32)", "read: the most recent node records of the main store: one select, 100 rows at most"),
        (Nodes, typeof(NodeAgentState), "System.Collections.Generic.IReadOnlyList`1[Wolverine.Runtime.Agents.WolverineNode] get_Nodes()", "read: the nodes of the state just read"),
        (Nodes, typeof(NodeAgentState), "Wolverine.Runtime.Agents.AgentRestrictions get_Restrictions()", "read: the agent restrictions of the state just read"),
        (Nodes, typeof(AgentRestrictions), "System.Collections.Generic.IReadOnlyList`1[Wolverine.Runtime.Agents.AgentRestriction] get_Current()", "read: the restrictions of the state just read"),
        (Nodes, typeof(AgentRestriction), "System.Uri get_AgentUri()", "read: a fact of one agent restriction"),
        (Nodes, typeof(AgentRestriction), "Wolverine.Runtime.Agents.AgentRestrictionType get_Type()", "read: a fact of one agent restriction"),
        (Nodes, typeof(AgentRestriction), "Int32 get_NodeNumber()", "read: a fact of one agent restriction"),
        (Nodes, typeof(WolverineNode), "System.Guid get_NodeId()", "read: a fact of one node"),
        (Nodes, typeof(WolverineNode), "Int32 get_AssignedNodeNumber()", "read: a fact of one node"),
        (Nodes, typeof(WolverineNode), "System.String get_Description()", "read: a fact of one node"),
        (Nodes, typeof(WolverineNode), "System.DateTimeOffset get_Started()", "read: a fact of one node"),
        (Nodes, typeof(WolverineNode), "System.DateTimeOffset get_LastHealthCheck()", "read: a fact of one node"),
        (Nodes, typeof(WolverineNode), "System.Version get_Version()", "read: a fact of one node"),
        (Nodes, typeof(WolverineNode), "System.Collections.Generic.List`1[System.Uri] get_ActiveAgents()", "read: a fact of one node"),
        (Nodes, typeof(WolverineNode), "Boolean IsLeader()", "read: whether the node holds the leader agent (read in 7.0.0: ActiveAgents.Contains(the leader's URI), pure)"),
        (Nodes, typeof(NodeRecord), "Int32 get_NodeNumber()", "read: a fact of one node record"),
        (Nodes, typeof(NodeRecord), "Wolverine.Runtime.Agents.NodeRecordType get_RecordType()", "read: a fact of one node record"),
        (Nodes, typeof(NodeRecord), "System.DateTimeOffset get_Timestamp()", "read: a fact of one node record"),
        (Nodes, typeof(NodeRecord), "System.String get_Description()", "read: a fact of one node record"),
        (Nodes, typeof(NodeRecord), "System.Uri get_AgentUri()", "read: a fact of one node record"),

        // WM-8: Message handlers, the application's configuration from memory through plain getters, with no descriptor, no route, no invoker and no code generation.
        (HandlerParts, typeof(ServiceProviderServiceExtensions), "Wolverine.Runtime.IWolverineRuntime GetService[IWolverineRuntime](System.IServiceProvider)", "read: the runtime, resolved only once a visitor has opened the page, which the host's start precedes"),
        (HandlerParts, typeof(ServiceProviderServiceExtensions), "Wolverine.Runtime.Handlers.HandlerGraph GetService[HandlerGraph](System.IServiceProvider)", "read: Wolverine's handler graph, a singleton of the container (WolverineOptions.HandlerGraph is internal)"),
        (HandlerParts, typeof(Microsoft.AspNetCore.Http.EndpointMetadataCollection), "Wolverine.Configuration.IChain GetMetadata[IChain]()", "read: whether an ASP.NET Core endpoint carries a Wolverine chain in its metadata (Wolverine.HTTP adds its HttpChain to every endpoint it maps), which is only counted; the chain is never read"),
        (HandlerParts, typeof(IWolverineRuntime), "Wolverine.WolverineOptions get_Options()", "read: the application's options, in memory"),
        (HandlerParts, typeof(WolverineOptions), "Wolverine.TransportCollection get_Transports()", "read: the application's transports, in memory"),
        (HandlerParts, typeof(WolverineOptions), "System.Reflection.Assembly get_ApplicationAssembly()", "read: the application assembly, which Wolverine searches for handlers"),
        (HandlerParts, typeof(TransportCollection), "Wolverine.Configuration.Endpoint[] AllEndpoints()", "read: every endpoint Wolverine knows, from memory (each transport's own list). Three transports (Azure Service Bus, SQS, Pub/Sub) fill their dead-letter queue endpoints in memory when the endpoints are enumerated, which Wolverine itself does at start, so after start it is a no-op"),
        (HandlerParts, typeof(HandlerGraph), "System.Collections.Generic.IEnumerable`1[Wolverine.Runtime.Handlers.HandlerChain] AllChains()", "read: the handler chains, from memory"),
        (HandlerParts, typeof(HandlerGraph), "System.Collections.Generic.IEnumerable`1[System.Reflection.Assembly] get_ExtensionAssemblies()", "read: the assemblies Wolverine searches for handlers"),
        (HandlerParts, typeof(HandlerChain), "System.Type get_MessageType()", "read: a fact of one chain"),
        (HandlerParts, typeof(Chain<HandlerChain, global::Wolverine.Attributes.ModifyHandlerChainAttribute>), "JasperFx.CodeGeneration.Frames.MethodCall[] HandlerCalls()", "read: a copy of the chain's handler calls (Handlers.ToArray(), read in 7.0.0)"),
        (HandlerParts, typeof(HandlerChain), "System.Collections.Generic.IReadOnlyList`1[Wolverine.Configuration.Endpoint] get_Endpoints()", "read: the sticky endpoints a chain is bound to"),
        (HandlerParts, typeof(SagaChain), "System.Type get_SagaType()", "read: a fact of one saga chain"),
        (HandlerParts, typeof(SagaChain), "JasperFx.CodeGeneration.Frames.MethodCall[] get_StartingCalls()", "read: a saga's methods, which stay after the chain's own calls are cleared by code generation"),
        (HandlerParts, typeof(SagaChain), "JasperFx.CodeGeneration.Frames.MethodCall[] get_ExistingCalls()", "read: a saga's methods, which stay after the chain's own calls are cleared by code generation"),
        (HandlerParts, typeof(MethodCall), "System.Type get_HandlerType()", "read: the type that declares a handler method"),
        (HandlerParts, typeof(MethodCall), "System.Reflection.MethodInfo get_Method()", "read: a handler method, of which only its name is shown"),
        (HandlerParts, typeof(Endpoint), "System.Uri get_Uri()", "read: a plain getter of an endpoint"),
        (HandlerParts, typeof(Endpoint), "System.String get_EndpointName()", "read: an endpoint's name, or its URI's text (read in 7.0.0: _name ?? Uri.ToString())"),
        (HandlerParts, typeof(Endpoint), "Wolverine.Configuration.EndpointRole get_Role()", "read: a plain getter of an endpoint"),
        (HandlerParts, typeof(Endpoint), "Wolverine.Configuration.EndpointMode get_Mode()", "read: a plain getter of an endpoint"),
        (HandlerParts, typeof(Endpoint), "Boolean get_IsListener()", "read: a plain getter of an endpoint"),
        (HandlerParts, typeof(Endpoint), "Wolverine.Configuration.DeadLetterStorageMode get_DeadLetterStorage()", "read: where an endpoint's dead letters go (virtual: a transport overrides it with a constant)"),
        (HandlerParts, typeof(Endpoint), "System.String get_BrokerRole()", "read: what an endpoint is at its broker (virtual: a transport sets or overrides it with a constant)"),
        (HandlerParts, typeof(Endpoint), "System.String get_ExternalSystemName()", "read: a plain getter of an endpoint"),

        // 3.1.2 (issue #267): this node's sending agents and listeners, from memory. Three plain getters of a sending agent (never LastMessageSentAt: Wolverine starts it at the agent's build time and a local queue answers now), five of a listener and the two of a local queue's circuit (a sending agent that is an IListenerCircuit is a local queue, told by a type test, never a call); no method of either is ever called (the ban list holds every one).
        (AgentParts, typeof(ServiceProviderServiceExtensions), "Wolverine.Runtime.IWolverineRuntime GetService[IWolverineRuntime](System.IServiceProvider)", "read: the runtime, resolved only once a visitor has opened the page, which the host's start precedes"),
        (AgentParts, typeof(IWolverineRuntime), "Wolverine.Configuration.IEndpointCollection get_Endpoints()", "read: the runtime's endpoint collection, in memory"),
        (AgentParts, typeof(IEndpointCollection), "System.Collections.Generic.IEnumerable`1[Wolverine.Transports.Sending.ISendingAgent] ActiveSendingAgents()", "read: the sending agents this node has started, an enumeration of a map in memory (read in 7.0.0 and 7.2.0: _senders.Enumerate().Select(...))"),
        (AgentParts, typeof(IEndpointCollection), "System.Collections.Generic.IEnumerable`1[Wolverine.Transports.IListeningAgent] ActiveListeners()", "read: the listeners this node has started, an enumeration of a map in memory (read in 7.0.0 and 7.2.0: _listeners.Enumerate().Select(...))"),
        (AgentParts, typeof(ISendingAgent), "System.Uri get_Destination()", "read: where a sending agent sends"),
        (AgentParts, typeof(ISendingAgent), "Boolean get_Latched()", "read: whether a sending agent stopped sending (a plain getter)"),
        (AgentParts, typeof(ISendingAgent), "Boolean get_IsDurable()", "read: whether a sending agent sends through the outbox (a plain getter)"),
        (AgentParts, typeof(IListeningAgent), "System.Uri get_Uri()", "read: the address a listener listens on"),
        (AgentParts, typeof(IListenerCircuit), "Wolverine.Transports.ListeningStatus get_Status()", "read: what a listener is doing (a property with a private setter)"),
        (AgentParts, typeof(IListenerCircuit), "Int32 get_QueueCount()", "read: the messages a listener's receiver holds (a count of its in-memory queue)"),
        (AgentParts, typeof(IListeningAgent), "System.DateTimeOffset get_LastQueueActivityAt()", "read: when a listener's queue last moved"),
        (AgentParts, typeof(IListeningAgent), "Boolean get_ReceiverHasFaulted()", "read: whether a listener's receiver faulted for good (a default interface member, false for an agent that does not track it)"),
    ];

    /// <summary>
    /// The members that may never be on the list: a type and the names of its members that are banned, or <see langword="null" /> for every member of the type but those of <see cref="BannedExceptions" />. A member is
    /// banned on every type that is assignable to the banned one: the banned interfaces' members are banned on a class that implements them.
    /// </summary>
    private static readonly (Type Type, string[]? Members)[] Banned =
    [
        (typeof(IMessageBus), null),
        (typeof(IMessageContext), null),
        (typeof(IMessageInbox), null),
        (typeof(IMessageOutbox), null),
        (typeof(IMessageStoreAdmin), null),
        (typeof(ITenantedSource<>), ["RefreshAsync"]),
        (typeof(ITenantedMessageSource), ["RefreshAsync", "RefreshLiteAsync"]),
        (typeof(MessageStoreCollection), ["FindAllAsync", "FindDatabaseAsync", "FindDatabasesAsync", "FindForTenantAsync", "FetchDeadLetterEnvelopesAsync", "ReplayDeadLettersAsync", "DiscardDeadLettersAsync", "MigrateAsync", "DrainAsync", "ReleaseAllOwnershipAsync"]),
        (typeof(ServiceCapabilities), ["ReadFrom"]),
        (typeof(MessageDescriptor), [".ctor"]),
        (typeof(IMessageStore), ["Initialize", "DrainAsync", "StartScheduledJobs", "TryClaimIncomingAsync", "ReassignIncomingAsync", "LoadPageOfGloballyOwnedIncomingAsync"]),
        (typeof(IDeadLetters), ["ReplayAsync", "DiscardAsync", "EditAndReplayAsync", "ArchiveMatchingAsync", "RestoreMatchingAsync"]),

        // WM-7: the stuck messages are read and never claimed, restarted, reassigned or released, and a scheduled message is never cancelled or rescheduled; its query never carries a tenant (it only routes), a saga id
        // (Wolverine filters it in memory), a group id or message ids.
        (typeof(IStaleOutgoingSource), ["RestartStaleOutgoingAsync"]),
        (typeof(IMessageStoreWithDurabilityPass), ["TryAcquireDurabilityPassLockAsync", "BuildDurabilityPassSteps"]),
        (typeof(IScheduledMessages), ["CancelAsync", "RescheduleAsync", "TryCancelAsync", "TryRescheduleAsync"]),
        (typeof(ScheduledMessageQuery), ["get_MessageType", "set_MessageType", "get_TenantId", "set_TenantId", "get_SagaId", "set_SagaId", "get_GroupId", "set_GroupId", "get_MessageIds", "set_MessageIds"]),

        // WM-8: nodes are read and never persisted, deleted, assigned, claimed, locked or ejected (every member of the node persistence but its two selects, below), and no member of the agent runtime is called. The handlers are
        // read through plain members only: both descriptors' base calls every public getter of what it describes by reflection, and a route, an invoker or a handler is built, compiled or generated.
        (typeof(INodeAgentPersistence), null),
        (typeof(IAgentRuntime), null),
        (typeof(MessageHandlerDescriptor), [".ctor"]),
        (typeof(EndpointDescriptor), [".ctor"]),
        (typeof(IWolverineRuntime), ["RoutingFor", "ExplainRoutingFor", "FindInvoker"]),

        // 3.1.2 (issue #267): the agents are read through plain getters only, and no method of either is ever called: not pause, start, restart, stop, drain, latch, mark too busy, enqueue, store and forward. The endpoint
        // collection is read for its two enumerations and builds, starts and finds nothing. A member is banned on every class that implements these interfaces too.
        (typeof(ISendingAgent), null),
        (typeof(IListenerCircuit), null),
        (typeof(IListeningAgent), null),
        (typeof(IEndpointCollection), null),
        (typeof(HandlerGraph), ["HandlerFor"]),

        // WM-5: a body is never deserialized into a CLR type, and a dead letter's query never carries a header, a tenant or message ids (Wolverine evaluates a header filter in memory over every match, filters nothing of a
        // tenant inside one database, and a list of ids is not a view). The envelope's constructors build a message and its Message and Serializer read or write one.
        (typeof(IMessageSerializer), null),
        (typeof(Envelope), ["get_Message", "set_Message", "get_Serializer", "set_Serializer", ".ctor"]),
        (typeof(DeadLetterEnvelope), ["get_Message", "set_Message"]),
        (typeof(DeadLetterEnvelopeQuery), ["get_Headers", "set_Headers", "Header", "get_TenantId", "set_TenantId", "get_MessageIds", "set_MessageIds"]),
    ];

    /// <summary>The one member a ban by name cannot say: the query's constructor that takes message ids, beside the parameterless one the module calls.</summary>
    private static readonly string[] BannedSignatures = ["Void .ctor(System.Guid[])"];

    /// <summary>Of an entry banned whole, the members that are allowed: the one count read of a store, which loads no row and no body.</summary>
    private static readonly (Type Type, string Member)[] BannedExceptions =
    [
        (typeof(IMessageStoreAdmin), "FetchCountsAsync"),
        (typeof(INodeAgentPersistence), "LoadNodeAgentStateAsync"),
        (typeof(INodeAgentPersistence), "FetchRecentRecordsAsync"),
        (typeof(ISendingAgent), "get_Destination"),
        (typeof(ISendingAgent), "get_Latched"),
        (typeof(ISendingAgent), "get_IsDurable"),
        (typeof(IListenerCircuit), "get_Status"),
        (typeof(IListenerCircuit), "get_QueueCount"),
        (typeof(IListeningAgent), "get_Uri"),
        (typeof(IListeningAgent), "get_Status"),
        (typeof(IListeningAgent), "get_QueueCount"),
        (typeof(IListeningAgent), "get_LastQueueActivityAt"),
        (typeof(IListeningAgent), "get_ReceiverHasFaulted"),
        (typeof(IEndpointCollection), "ActiveSendingAgents"),
        (typeof(IEndpointCollection), "ActiveListeners"),
    ];

    private static readonly Type[] DisposalAndHostedTypes = [typeof(IDisposable), typeof(IAsyncDisposable), typeof(IHostedService), typeof(IHostedLifecycleService)];

    /// <summary>The members of <c>IDisposable</c>, <c>IAsyncDisposable</c>, <c>IHostedService</c> and <c>IHostedLifecycleService</c>: banned on any receiver of a Wolverine or JasperFx type, and reported wherever they are called.</summary>
    private static readonly string[] DisposalAndHostedMembers =
        [.. DisposalAndHostedTypes.SelectMany(static x => x.GetMethods()).Select(static x => x.Name).Distinct(StringComparer.Ordinal)];

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode) field.GetValue(null)!)
        .GroupBy(static code => code.Value)
        .ToDictionary(static group => group.Key, static group => group.First());

    /// <summary>The kinds of thing the scan reports; the fixture proves each is needed by scanning with it turned off.</summary>
    [Flags]
    public enum Detections
    {
        None = 0,
        CallsOfWolverine = 1,
        GenericArguments = 2,
        Disposal = 4,
        Fields = 8,
        DisposableArguments = 16,
        TypeTokens = 32,
        UnsealedBases = 64,
        All = CallsOfWolverine | GenericArguments | Disposal | Fields | DisposableArguments | TypeTokens | UnsealedBases,
    }

    /// <summary>One thing the scan found: the outermost type, the type declaring the member, the member's full signature, its name and the studio method it was found in.</summary>
    private sealed record Found(string Caller, Type Target, string Signature, string Name, Detections Kind, string Origin = "");

    [Fact]
    public void Every_call_of_wolverine_the_module_makes_is_on_the_list_and_every_entry_of_the_list_is_called()
    {
        List<string> unresolved = [];
        Found[] found = [.. Scan(Module.GetTypes(), unresolved, Detections.All)];

        unresolved.Should().BeEmpty("a token the scan could not resolve is a call it did not see");

        (string[] unlisted, string[] stale) = Compare(found, Allowed);

        unlisted.Should().BeEmpty("a call of Wolverine's or JasperFx's that is not on the allow-list could send, run, migrate or claim, and a disposal or a stop could close the host's store or stop its runtime: add it to Allowed only after reading what it does, with what gates it");
        stale.Should().BeEmpty("an entry no call uses would let the next call through unseen: remove it");
    }

    [Fact]
    public void The_scan_reads_the_methods_it_is_meant_to_read()
    {
        // Anti-vacuity: it sees the reads the module really makes, in a property getter, through an interface and through the generic extensions that resolve Wolverine's own types.
        Found[] found = [.. Scan(Module.GetTypes(), [], Detections.All)];

        found.Should().Contain(static x => x.Caller == Parts && x.Name == "get_Inner");
        found.Should().Contain(static x => x.Caller == Parts && x.Name == "AllActive");
        found.Should().Contain(static x => x.Name == "GetService" && x.Kind == Detections.GenericArguments, "a generic call that resolves a Wolverine type is found even though the method is declared by the container");
        found.Should().NotContain(static x => x.Kind == Detections.Disposal, "the module disposes and stops no Wolverine object: its foreach loops dispose the BCL's enumerators, which are not reported");
    }

    [Fact]
    public void The_allow_list_holds_nothing_of_the_ban_list()
    {
        string[] found = [.. Allowed.Where(static x => IsBanned(x.Target, NameOf(x.Signature))).Select(static x => $"{x.Type} calls {x.Target.Name}::{x.Signature} ({x.Needs})")];

        found.Should().BeEmpty("hard rule 18: these members send, run, migrate, claim, refresh a tenancy, read a body, dispose or stop, and no read of the module may call one");
    }

    [Fact]
    public void The_allow_list_holds_no_constructor_that_takes_message_ids_and_no_member_that_reads_a_header_a_tenant_or_ids_of_a_query()
    {
        Allowed.Where(static x => x.Type != Writes).Select(static x => x.Signature).Intersect(BannedSignatures, StringComparer.Ordinal).Should().BeEmpty("a read is never selected by message ids: the write service alone names ids, for one dead letter and for the rows selected on a page");
        Allowed.Where(static x => x.Type == Writes).Select(static x => x.Signature).Intersect(BannedSignatures, StringComparer.Ordinal).Should().ContainSingle("the write service's one query by ids");
        Allowed.Where(static x => x.Type == Writes && x.Target == typeof(DeadLetterEnvelopeQuery)).Select(static x => x.Signature).Should().Equal(BannedSignatures, "nothing else of the query is the write service's: its filters are built by the list's own function");
        typeof(DeadLetterEnvelopeQuery).GetConstructors().Select(static x => x.ToString()).Should().Contain(BannedSignatures, "a renamed constructor would ban nothing");
        Allowed.Where(static x => x.Target == typeof(DeadLetterEnvelopeQuery)).Select(static x => NameOf(x.Signature)).Should()
            .NotContain(["set_Headers", "get_Headers", "Header", "set_TenantId", "get_TenantId", "set_MessageIds", "get_MessageIds"]);
        Allowed.Where(static x => x.Target == typeof(Envelope)).Select(static x => NameOf(x.Signature)).Should().NotContain(["get_Message", "set_Message", "get_Serializer", "set_Serializer", ".ctor"]);
    }

    [Fact]
    public void Every_member_of_the_ban_list_exists_in_the_wolverine_the_module_is_built_on()
    {
        // A renamed member would silently ban nothing: each named member must exist on its type (or an interface of it), each whole-type entry must have members, and each exception must exist.
        foreach ((Type type, string[]? members) in Banned)
        {
            string[] names = MemberNamesOf(type);

            names.Should().NotBeEmpty($"{type.Name} is on the ban list, so it must have members");

            foreach (string member in members ?? [])
            {
                names.Should().Contain(member, $"{type.Name}.{member} is on the ban list, so it must exist: a renamed member would ban nothing");
            }
        }

        foreach ((Type type, string member) in BannedExceptions)
        {
            MemberNamesOf(type).Should().Contain(member, $"{type.Name}.{member} is the exception to the whole-type entry and must exist");
        }

        DisposalAndHostedMembers.Should().Contain(["Dispose", "DisposeAsync", "StartAsync", "StopAsync"]);
    }

    [Fact]
    public void An_allowed_entry_names_a_caller_a_target_and_a_member_that_exist_and_a_gate()
    {
        foreach ((string type, Type target, string signature, string needs) in Allowed)
        {
            Module.GetType(type).Should().NotBeNull($"{type} is a type of the module");
            needs.Should().MatchRegex("^(read|own resource|[A-Z][A-Za-z]+)(:|$)", $"the gate of {target.Name}::{signature} is `read`, a capability or `own resource`");
            MemberExists(target, signature).Should().BeTrue($"{signature} must be a member of {target.FullName}: an entry that names nothing allows nothing and hides a rename");
        }

        Allowed.Select(static x => (x.Type, x.Target, x.Signature)).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void An_entry_allows_one_overload_and_not_another()
    {
        MethodInfo[] overloads = [.. typeof(IDeadLetters).GetMethods().Where(static x => x.Name == "SummarizeAllAsync")];

        overloads.Should().HaveCountGreaterThan(1, "D57 names one SummarizeAllAsync of two");
        overloads.Select(static x => x.ToString()).Should().OnlyHaveUniqueItems();

        Found first = new("Caller", typeof(IDeadLetters), overloads[0].ToString()!, "SummarizeAllAsync", Detections.CallsOfWolverine);
        Found second = new("Caller", typeof(IDeadLetters), overloads[1].ToString()!, "SummarizeAllAsync", Detections.CallsOfWolverine);
        (string, Type, string, string)[] list = [("Caller", typeof(IDeadLetters), overloads[0].ToString()!, "read")];

        Compare([first], list).Should().Be((Array.Empty<string>(), Array.Empty<string>()));
        Compare([second], list).Unlisted.Should().ContainSingle("the entry of the other overload allows nothing here");
        Compare([second], list).Stale.Should().ContainSingle();
    }

    /// <summary>The comparison, over a call set and an allow-list given to it, so that a test can show that it fails both ways.</summary>
    [Fact]
    public void The_comparison_fails_on_an_unlisted_call_and_on_a_stale_entry_and_on_neither_when_they_agree()
    {
        (string, Type, string, string)[] list = [("A", typeof(IMessageStore), "X get_X()", "read"), ("A", typeof(IMessageStore), "X get_Y()", "read")];
        Found x = new("A", typeof(IMessageStore), "X get_X()", "get_X", Detections.CallsOfWolverine);
        Found y = new("A", typeof(IMessageStore), "X get_Y()", "get_Y", Detections.CallsOfWolverine);
        Found find = new("B", typeof(MessageStoreCollection), "X FindAllAsync()", "FindAllAsync", Detections.CallsOfWolverine);

        Compare([x, y], list).Should().Be((Array.Empty<string>(), Array.Empty<string>()));

        (string[] unlisted, string[] stale) = Compare([x, y, find], list);

        unlisted.Should().Equal("B calls MessageStoreCollection::X FindAllAsync()");
        stale.Should().BeEmpty();

        (unlisted, stale) = Compare([x], list);

        unlisted.Should().BeEmpty();
        stale.Should().Equal("A is allowed IMessageStore::X get_Y() and no call uses it");
    }

    /// <summary>The ban list holds a banned interface's members on the classes that implement it, and the disposal and hosted-service members on every Wolverine or JasperFx type.</summary>
    [Theory]
    [InlineData(typeof(MultiTenantedMessageStore), "DrainAsync", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "ReplayAsync", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "Initialize", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "StoreIncomingAsync", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "AllIncomingAsync", true)]
    [InlineData(typeof(MultiTenantedMessageStore), "FetchCountsAsync", false)]
    [InlineData(typeof(MultiTenantedMessageStore), "get_Main", false)]
    [InlineData(typeof(MultiTenantedMessageStore), "get_Source", false)]
    [InlineData(typeof(MultiTenantedMessageStore), "DisposeAsync", true)]
    [InlineData(typeof(IMessageStore), "get_Uri", false)]
    [InlineData(typeof(IMessageStore), "get_Role", false)]
    [InlineData(typeof(IMessageStore), "get_TenantIds", false)]
    [InlineData(typeof(IMessageStore), "DrainAsync", true)]
    [InlineData(typeof(IMessageStore), "DisposeAsync", true)]
    [InlineData(typeof(IMessageStoreAdmin), "AllIncomingAsync", true)]
    [InlineData(typeof(IMessageStoreAdmin), "FetchCountsAsync", false)]
    [InlineData(typeof(ITenantedSource<IMessageStore>), "RefreshAsync", true)]
    [InlineData(typeof(ITenantedSource<IMessageStore>), "AllActive", false)]
    [InlineData(typeof(ITenantedMessageSource), "RefreshAsync", true)]
    [InlineData(typeof(ITenantedMessageSource), "RefreshLiteAsync", true)]
    [InlineData(typeof(MessageStoreCollection), "FindAllAsync", true)]
    [InlineData(typeof(MessageStoreCollection), "get_Main", false)]
    [InlineData(typeof(MessageStoreCollection), "DisposeAsync", true)]
    [InlineData(typeof(MessageDescriptor), ".ctor", true)]
    [InlineData(typeof(IDeadLetters), "ReplayAsync", true)]
    [InlineData(typeof(IDeadLetters), "QueryAsync", false)]
    [InlineData(typeof(AncillaryMessageStore), "get_Inner", false)]
    [InlineData(typeof(IWolverineRuntime), "StartAsync", true)]
    [InlineData(typeof(IWolverineRuntime), "get_Stores", false)]
    [InlineData(typeof(ISendingAgent), "EnqueueOutgoingAsync", true)]
    [InlineData(typeof(ISendingAgent), "StoreAndForwardAsync", true)]
    [InlineData(typeof(ISendingAgent), "TryStoreOutgoingAsync", true)]
    [InlineData(typeof(ISendingAgent), "get_Endpoint", true)]
    [InlineData(typeof(SendingAgent), "EnqueueOutgoingAsync", true)]
    [InlineData(typeof(SendingAgent), "StoreAndForwardAsync", true)]
    [InlineData(typeof(ListeningAgent), "PauseAsync", true)]
    [InlineData(typeof(ListeningAgent), "PauseWithDrainAsync", true)]
    [InlineData(typeof(ListeningAgent), "StartAsync", true)]
    [InlineData(typeof(ListeningAgent), "RestartAsync", true)]
    [InlineData(typeof(ListeningAgent), "StopAndDrainAsync", true)]
    [InlineData(typeof(ListeningAgent), "MarkAsTooBusyAndStopReceivingAsync", true)]
    [InlineData(typeof(ListeningAgent), "LatchPermanently", true)]
    [InlineData(typeof(ListeningAgent), "EnqueueDirectlyAsync", true)]
    [InlineData(typeof(ListeningAgent), "DisposeAsync", true)]
    [InlineData(typeof(IListeningAgent), "PauseAsync", true)]
    [InlineData(typeof(IListeningAgent), "StartAsync", true)]
    [InlineData(typeof(IListeningAgent), "RestartAsync", true)]
    [InlineData(typeof(IListeningAgent), "StopAndDrainAsync", true)]
    [InlineData(typeof(IListeningAgent), "MarkAsTooBusyAndStopReceivingAsync", true)]
    [InlineData(typeof(IListeningAgent), "LatchPermanently", true)]
    [InlineData(typeof(IListeningAgent), "EnqueueDirectlyAsync", true)]
    [InlineData(typeof(IListenerCircuit), "PauseAsync", true)]
    [InlineData(typeof(IListenerCircuit), "PauseWithDrainAsync", true)]
    [InlineData(typeof(IListenerCircuit), "StartAsync", true)]
    [InlineData(typeof(IListenerCircuit), "RestartAsync", true)]
    [InlineData(typeof(IListenerCircuit), "EnqueueDirectlyAsync", true)]
    [InlineData(typeof(IEndpointCollection), "StartListenersAsync", true)]
    [InlineData(typeof(IEndpointCollection), "CreateSendingAgent", true)]
    [InlineData(typeof(IEndpointCollection), "GetOrBuildSendingAgent", true)]
    [InlineData(typeof(IEndpointCollection), "EndpointFor", true)]
    [InlineData(typeof(IEndpointCollection), "FindListeningAgent", true)]
    [InlineData(typeof(IEndpointCollection), "CollectEndpointHealth", true)]
    [InlineData(typeof(ISendingAgent), "get_Destination", false)]
    [InlineData(typeof(ISendingAgent), "get_Latched", false)]
    [InlineData(typeof(ISendingAgent), "get_IsDurable", false)]
    [InlineData(typeof(ISendingAgent), "get_LastMessageSentAt", true)]
    [InlineData(typeof(SendingAgent), "get_LastMessageSentAt", true)]
    [InlineData(typeof(SendingAgent), "get_Latched", false)]
    [InlineData(typeof(IListeningAgent), "get_Uri", false)]
    [InlineData(typeof(IListeningAgent), "get_Status", false)]
    [InlineData(typeof(IListeningAgent), "get_QueueCount", false)]
    [InlineData(typeof(IListeningAgent), "get_LastQueueActivityAt", false)]
    [InlineData(typeof(IListeningAgent), "get_ReceiverHasFaulted", false)]
    [InlineData(typeof(ListeningAgent), "get_Status", false)]
    [InlineData(typeof(IEndpointCollection), "ActiveSendingAgents", false)]
    [InlineData(typeof(IEndpointCollection), "ActiveListeners", false)]
    [InlineData(typeof(IWolverineRuntime), "get_Endpoints", false)]
    public void A_banned_member_is_banned_on_every_type_that_implements_the_banned_interface_and_the_ones_read_are_not(Type target, string member, bool banned) =>
        IsBanned(target, member).Should().Be(banned);

    [Fact]
    public void The_scan_finds_each_kind_of_thing_it_reports_in_a_fixture_and_each_outcome_is_the_one_expected()
    {
        Found[] found = [.. Scan(FixtureTypes(), [], Detections.All)];

        found.Should().OnlyContain(static x => x.Caller == typeof(WolverineCallAllowListTests).FullName, "a nested closure's call is its outermost type's: the fixture is nested in this class, so that is the outermost");

        // What each fixture call is and whether the ban list bans it on that target. All of them are unlisted, which is what fails the build; the banned ones are banned outright, and a disposal of a System type is reported and not banned (it is no allow-list entry's target).
        (string Target, string Member, Detections Kind, bool Banned)[] expected =
        [
            ("MessageStoreCollection", "FindAllAsync", Detections.CallsOfWolverine, true),
            ("ITenantedSource`1", "RefreshAsync", Detections.CallsOfWolverine, true),
            ("MessageDescriptor", ".ctor", Detections.CallsOfWolverine, true),
            ("IMessageStoreAdmin", "AllIncomingAsync", Detections.CallsOfWolverine, true),
            ("IMessageStore", "get_Role", Detections.CallsOfWolverine, false),
            ("MessageStoreCollection", "DrainAsync", Detections.CallsOfWolverine, true),
            ("MultiTenantedMessageStore", "DrainAsync", Detections.CallsOfWolverine, true),
            ("ServiceProviderServiceExtensions", "GetService", Detections.GenericArguments, false),
            ("ServiceProviderServiceExtensions", "GetServices", Detections.GenericArguments, false),
            ("IDisposable", "Dispose", Detections.Disposal, false),
            ("IAsyncDisposable", "DisposeAsync", Detections.Disposal, false),
            ("IHostedService", "StartAsync", Detections.Disposal, false),
            ("MessageStoreCollection", "DisposeAsync", Detections.CallsOfWolverine, true),
            ("MessageStoreCollection", "DurabilityCapabilityUri", Detections.Fields, false),
            ("TaskAsyncEnumerableExtensions", "ConfigureAwait", Detections.DisposableArguments, false),
            ("IWolverineRuntime", "IWolverineRuntime", Detections.TypeTokens, false),
            ("BackgroundService", "StopAsync", Detections.Disposal, false),
        ];

        foreach ((string target, string member, Detections kind, bool isBanned) in expected)
        {
            Found[] matching = [.. found.Where(x => x.Target.Name == target && x.Name == member && x.Kind == kind)];

            matching.Should().NotBeEmpty($"the fixture touches {target}::{member}, which the scan must report as {kind}");

            if (kind != Detections.Fields)
            {
                IsBanned(matching[0].Target, member).Should().Be(isBanned, $"{target}::{member}");
            }
        }

        (string[] unlisted, _) = Compare(found, Allowed);

        unlisted.Should().HaveCount(found.Select(static x => (x.Caller, x.Target, x.Signature)).Distinct().Count(), "none of the fixture's calls is on the allow-list, so each is reported");
    }

    [Theory]
    [InlineData(Detections.CallsOfWolverine, "FindAllAsync")]
    [InlineData(Detections.GenericArguments, "GetService")]
    [InlineData(Detections.Disposal, "Dispose")]
    [InlineData(Detections.Fields, "DurabilityCapabilityUri")]
    [InlineData(Detections.DisposableArguments, "ConfigureAwait")]
    [InlineData(Detections.TypeTokens, "IWolverineRuntime")]
    public void Each_detection_is_needed_the_fixture_is_found_with_it_and_not_without_it(Detections detection, string marker)
    {
        Found[] with = [.. Scan(FixtureTypes(), [], Detections.All)];
        Found[] without = [.. Scan(FixtureTypes(), [], Detections.All & ~detection)];

        with.Should().Contain(x => x.Kind == detection && x.Name == marker, $"with {detection} on, the fixture's {marker} is found by it");
        without.Should().NotContain(x => x.Kind == detection, $"without {detection}, nothing it reports is found");
        without.Should().NotContain(x => x.Name == marker && x.Kind == detection);
        without.Length.Should().BeLessThan(with.Length, $"{detection} is what finds part of the fixture: turned off, the scan sees less, and a regression that dropped it would fail here");
    }

    /// <summary>A disposal or a stop is reported where its receiver is, implements or can be a Wolverine or JasperFx type, or cannot be told; each case is found by the detection and by nothing else.</summary>
    [Theory]
    [InlineData("DisposeOnLocal", "DisposeAsync")]
    [InlineData("DisposeOnHoistedField", "DisposeAsync")]
    [InlineData("DisposeOnObjectLocal", "Dispose")]
    [InlineData("DisposeOnCallReturn", "DisposeAsync")]
    [InlineData("StopTheRuntime", "StopAsync")]
    [InlineData("StopTheRuntimeClass", "StopAsync")]
    [InlineData("StopTheBaseClass", "StopAsync")]
    public void A_disposal_or_a_stop_on_a_receiver_that_can_be_a_wolverine_object_is_reported_and_the_detection_is_what_reports_it(string origin, string member)
    {
        Found[] with = [.. Scan(FixtureTypes(), [], Detections.All).Where(x => x.Origin == origin && x.Kind == Detections.Disposal)];
        Found[] without = [.. Scan(FixtureTypes(), [], Detections.All & ~Detections.Disposal).Where(x => x.Origin == origin && x.Kind == Detections.Disposal)];

        with.Should().Contain(x => x.Name == member, $"{origin} disposes or stops something that can be Wolverine's, which the scan must report");
        without.Should().BeEmpty("with the detection off nothing reports it, so a regression that dropped the detection fails the line above");
    }

    /// <summary>The module's own foreach, using and await using are not reported; with the receiver left unjudged, each would be, which is what the judgement is for.</summary>
    [Theory]
    [InlineData("ForeachOverAnInterface")]
    [InlineData("ForeachOverAList")]
    [InlineData("UsingATokenSource")]
    [InlineData("AwaitUsingABclType")]
    [InlineData("AwaitUsingConfiguredBcl")]
    [InlineData("PassATokenSource")]
    public void A_foreach_a_using_and_an_await_using_of_the_BCLs_are_not_reported_and_would_be_without_the_judgement_of_the_receiver(string origin)
    {
        Found[] judged = [.. Scan(QuietTypes(), [], Detections.All).Where(x => x.Origin == origin)];
        Found[] naive = [.. Scan(QuietTypes(), [], Detections.All, judgeReceivers: false).Where(x => x.Origin == origin && x.Kind is Detections.Disposal or Detections.DisposableArguments)];

        judged.Where(static x => x.Kind is Detections.Disposal or Detections.DisposableArguments).Should().BeEmpty($"{origin} disposes only what the BCL made");
        naive.Should().NotBeEmpty($"{origin} does dispose something, so the scan without the judgement of receivers reports it: the judgement is what keeps it quiet");
    }

    /// <summary>The judgement of a receiver's type: what can be a Wolverine or JasperFx object, and what is the BCL's. A receiver reached through a cast to <c>IDisposable</c> is not knowable, and is reported.</summary>
    [Fact]
    public void The_judgement_reports_a_type_that_can_be_wolverines_or_is_not_knowable_and_leaves_the_BCLs_alone()
    {
        Found[] found = [.. Scan(FixtureTypes(), [], Detections.All).Where(static x => x.Origin == nameof(Fixture.DisposeOnObjectLocal))];

        found.Should().Contain(static x => x.Kind == Detections.Disposal);
        MayBeWolverineObject(typeof(object)).Should().BeTrue();
        MayBeWolverineObject(typeof(IDisposable)).Should().BeTrue();
        MayBeWolverineObject(typeof(IMessageStore)).Should().BeTrue();
        MayBeWolverineObject(typeof(IWolverineRuntime)).Should().BeTrue();
        MayBeWolverineObject(typeof(MessageStoreCollection)).Should().BeTrue();
        MayBeWolverineObject(typeof(CancellationTokenSource)).Should().BeFalse();
        MayBeWolverineObject(typeof(Stream)).Should().BeFalse();
        MayBeWolverineObject(typeof(System.Text.Json.Utf8JsonWriter)).Should().BeFalse();
        MayBeWolverineObject(typeof(BackgroundService)).Should().BeTrue("Wolverine's public HeartbeatBackgroundService derives from it, so a receiver of this type can be it");
        MayBeWolverineObject(typeof(BackgroundService), judgeBases: false).Should().BeFalse("the judgement of bases is what finds it");
        MayBeWolverineObject(typeof(IAsyncEnumerator<IMessageStore>)).Should().BeFalse("an enumerator is the BCL's, whatever it enumerates");
        MayBeWolverineObject(typeof(IEnumerator<IMessageStore>)).Should().BeFalse("an enumerator is the BCL's, whatever it enumerates");
        MayBeWolverineObject(typeof(List<IMessageStore>.Enumerator)).Should().BeFalse();
    }

    /// <summary>A stop on a .NET base class of a public Wolverine type is found by the judgement of bases, and by nothing else.</summary>
    [Fact]
    public void A_stop_on_a_dotnet_base_class_of_a_wolverine_type_is_found_by_the_judgement_of_bases_alone()
    {
        Found[] with = [.. Scan(FixtureTypes(), [], Detections.All).Where(static x => x.Origin == "StopTheBaseClass" && x.Kind == Detections.Disposal)];
        Found[] without = [.. Scan(FixtureTypes(), [], Detections.All & ~Detections.UnsealedBases).Where(static x => x.Origin == "StopTheBaseClass" && x.Kind == Detections.Disposal)];

        with.Should().Contain(static x => x.Name == "StopAsync");
        without.Should().BeEmpty("without the judgement of bases a BackgroundService receiver looks like the BCL's");
    }

    /// <summary>
    /// <c>await using (store.ConfigureAwait(false))</c> is reported through the argument, and the same line on a <c>Utf8JsonWriter</c> or a <c>CancellationTokenSource</c> is not; the first is the only thing that
    /// finds it, since the call it makes is neither Wolverine's nor generic and its receiver is a struct that implements none of the four interfaces.
    /// </summary>
    [Fact]
    public void A_disposable_handed_to_a_parameter_is_reported_when_it_can_be_wolverines_and_not_when_it_is_the_BCLs()
    {
        Found[] found = [.. Scan(FixtureTypes(), [], Detections.All).Where(static x => x.Origin == "DisposeThroughAParameter")];

        found.Should().ContainSingle(static x => x.Kind == Detections.DisposableArguments && x.Name == "ConfigureAwait");
        found.Where(static x => x.Kind != Detections.DisposableArguments).Should().BeEmpty("nothing else sees the line: that is the hole");

        Scan(FixtureTypes(), [], Detections.All & ~Detections.DisposableArguments).Where(static x => x.Origin == "DisposeThroughAParameter").Should().BeEmpty();
        Scan(QuietTypes(), [], Detections.All).Where(static x => x.Kind == Detections.DisposableArguments).Should().BeEmpty("a Utf8JsonWriter and a CancellationTokenSource are the BCL's");
    }

    /// <summary>A type token of a Wolverine type is reported by the calling type and the token's type, and a studio type's is not.</summary>
    [Fact]
    public void A_type_token_of_a_wolverine_type_is_reported_and_one_of_a_studio_type_is_not()
    {
        Found[] found = [.. Scan(FixtureTypes(), [], Detections.All).Where(static x => x.Kind == Detections.TypeTokens)];

        found.Should().ContainSingle().Which.Should().Match<Found>(static x => x.Target == typeof(IWolverineRuntime) && x.Origin == "ResolveWithATypeToken" && x.Signature == "typeof: Wolverine.Runtime.IWolverineRuntime");
        Scan(QuietTypes(), [], Detections.All).Where(static x => x.Kind == Detections.TypeTokens).Should().BeEmpty();
        Scan([typeof(WolverineModuleOptions)], [], Detections.All).Where(static x => x.Kind == Detections.TypeTokens).Should().BeEmpty();
    }

    private static IEnumerable<Type> FixtureTypes() => [typeof(Fixture), .. Nested(typeof(Fixture))];

    private static IEnumerable<Type> QuietTypes() => [typeof(QuietFixture), .. Nested(typeof(QuietFixture))];

    private static IEnumerable<Type> Nested(Type type) => type.GetNestedTypes(AllDeclared).SelectMany(static x => new[] { x }.Concat(Nested(x)));

    /// <summary>Which calls are not allowed, and which allowed entries no call uses.</summary>
    private static (string[] Unlisted, string[] Stale) Compare(Found[] found, (string Type, Type Target, string Signature, string Needs)[] allowed)
    {
        (string Caller, Type Target, string Signature)[] keys = [.. found.Select(static x => (x.Caller, x.Target, x.Signature)).Distinct()];
        (string Caller, Type Target, string Signature)[] entries = [.. allowed.Select(static x => (x.Type, x.Target, x.Signature))];

        return
        (
            [.. keys.Where(call => !entries.Contains(call)).Select(static x => $"{x.Caller} calls {x.Target.Name}::{x.Signature}").Order(StringComparer.Ordinal)],
            [.. entries.Where(entry => !keys.Contains(entry)).Select(static x => $"{x.Caller} is allowed {x.Target.Name}::{x.Signature} and no call uses it").Order(StringComparer.Ordinal)]
        );
    }

    /// <summary>Whether the ban list bans calling the member named <paramref name="name" /> on <paramref name="target" />.</summary>
    private static bool IsBanned(Type target, string name)
    {
        if (DisposalAndHostedMembers.Contains(name, StringComparer.Ordinal) && IsWolverineOrJasperFx(target))
        {
            return true;
        }

        foreach ((Type type, string[]? members) in Banned)
        {
            bool assignable = type.IsGenericTypeDefinition
                ? (target.IsGenericType && target.GetGenericTypeDefinition() == type) || target.GetInterfaces().Any(x => x.IsGenericType && x.GetGenericTypeDefinition() == type)
                : type.IsAssignableFrom(target);

            if (!assignable)
            {
                continue;
            }

            bool named = members is null
                ? MemberNamesOf(type).Contains(name, StringComparer.Ordinal) && !BannedExceptions.Any(x => x.Type == type && x.Member == name)
                : members.Contains(name, StringComparer.Ordinal);

            if (named)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The names of the members of a type and of every interface it implements.</summary>
    private static string[] MemberNamesOf(Type type) =>
    [
        .. new[] { type }.Concat(type.GetInterfaces())
            .SelectMany(static x => x.GetMembers(AllMembers | BindingFlags.DeclaredOnly).Where(static member => member is MethodBase or FieldInfo).Select(static member => member.Name))
            .Distinct(StringComparer.Ordinal),
    ];

    private static bool MemberExists(Type target, string signature)
    {
        string name = NameOf(signature);
        Type[] owners = [target, .. target.GetInterfaces()];

        if (signature.StartsWith("typeof: ", StringComparison.Ordinal))
        {
            return "typeof: " + target == signature;
        }

        if (signature.StartsWith("field: ", StringComparison.Ordinal))
        {
            return owners.SelectMany(static x => x.GetFields(AllMembers)).Any(x => "field: " + x == signature);
        }

        MethodBase[] methods =
        [
            .. owners.SelectMany(static x => x.GetMethods(AllMembers | BindingFlags.FlattenHierarchy).Cast<MethodBase>().Concat(x.GetConstructors(AllMembers))),
        ];

        if (methods.Any(x => x.ToString() == signature))
        {
            return true;
        }

        // A call of a generic method is keyed by its instantiation (GetService[IWolverineRuntime]), which cannot be rebuilt from the text: a definition of that name with that many parameters must exist.
        return signature.Contains('[', StringComparison.Ordinal)
            && methods.Any(x => x.IsGenericMethodDefinition && x.Name == name && x.GetParameters().Length == ParameterCountOf(signature));
    }

    private static int ParameterCountOf(string signature)
    {
        string parameters = signature[(signature.LastIndexOf('(') + 1)..].TrimEnd(')');

        return parameters.Length == 0 ? 0 : parameters.Count(static x => x == ',') + 1;
    }

    /// <summary>The name of the member a signature (<c>Return Name[Args](Params)</c> or <c>field: Type Name</c>) is of.</summary>
    private static string NameOf(string signature)
    {
        Match match = SignatureName().Match(signature);

        return match.Success ? match.Groups["name"].Value : signature;
    }

    [GeneratedRegex(@"^(?:field: \S+ (?<name>\S+)|\S+ (?<name>[^\s\[(]+))")]
    private static partial Regex SignatureName();

    /// <summary>Everything the scan reports of <paramref name="types" />; a token that cannot be resolved is added to <paramref name="unresolved" />.</summary>
    /// <param name="types">The types to read, nested ones included.</param>
    /// <param name="unresolved">Receives each token that could not be resolved.</param>
    /// <param name="enabled">Which detections are on.</param>
    /// <param name="judgeReceivers">Whether a disposal or a stop is reported only where its receiver can be a Wolverine or JasperFx object; off, every one is reported (the naive rule the fixture proves is too strict).</param>
    private static IEnumerable<Found> Scan(IEnumerable<Type> types, List<string> unresolved, Detections enabled, bool judgeReceivers = true)
    {
        foreach (Type type in types)
        {
            foreach (MethodBase method in type.GetMethods(AllDeclared).Cast<MethodBase>().Concat(type.GetConstructors(AllDeclared)))
            {
                MethodBody? body = method.GetMethodBody();

                if (body is null)
                {
                    continue;
                }

                Body context = new(method, body, Decode(body.GetILAsByteArray()!));
                string caller = Outermost(method.DeclaringType!).FullName!;
                string origin = OriginOf(method);

                for (int index = 0; index < context.Instructions.Count; index++)
                {
                    Instruction instruction = context.Instructions[index];
                    OpCode code = instruction.Code;
                    bool isCall = code == OpCodes.Call || code == OpCodes.Callvirt || code == OpCodes.Newobj || code == OpCodes.Ldftn || code == OpCodes.Ldvirtftn;
                    bool isField = code == OpCodes.Ldfld || code == OpCodes.Ldflda || code == OpCodes.Ldsfld || code == OpCodes.Ldsflda || code == OpCodes.Stfld || code == OpCodes.Stsfld;
                    bool isToken = code == OpCodes.Ldtoken;

                    if (!isCall && !isField && !isToken)
                    {
                        continue;
                    }

                    MemberInfo? member = context.Resolve(instruction.Operand);

                    if (member is null)
                    {
                        unresolved.Add($"{method.DeclaringType?.FullName}::{method.Name}: {code.Name} {instruction.Operand:X8}");

                        continue;
                    }

                    if (isToken)
                    {
                        // typeof(X): the type of a Wolverine or JasperFx assembly named by a token resolves Wolverine unseen (GetService(typeof(IWolverineRuntime)), ActivatorUtilities.CreateInstance(provider, typeof(...))).
                        if (enabled.HasFlag(Detections.TypeTokens) && member is Type token && Expand(token).Any(IsWolverineOrJasperFx))
                        {
                            yield return new Found(caller, token, "typeof: " + token, token.Name, Detections.TypeTokens, origin);
                        }

                        continue;
                    }

                    if (member.DeclaringType is { } declaring)
                    {
                        int at = index;
                        bool judgeBases = enabled.HasFlag(Detections.UnsealedBases);

                        foreach (Found found in Classify(
                            caller,
                            origin,
                            member,
                            declaring,
                            enabled,
                            judgeReceivers,
                            () => MayBeWolverineObject(context, at, member, judgeBases),
                            () => DisposableArgumentMayBeWolverine(context, at, member as MethodBase, judgeBases)))
                        {
                            yield return found;
                        }
                    }
                }
            }
        }
    }

    /// <summary>The name of the studio method a piece of IL belongs to: the method itself, or the one a lambda, a closure or an async state machine was made from.</summary>
    private static string OriginOf(MethodBase method)
    {
        string name = method.Name;

        if (name.StartsWith('<') && name.IndexOf('>') > 1)
        {
            return name[1..name.IndexOf('>')];
        }

        string owner = method.DeclaringType?.Name ?? string.Empty;

        return owner.StartsWith('<') && owner.IndexOf('>') > 1 ? owner[1..owner.IndexOf('>')] : name;
    }

    /// <summary>What a member the IL touches is, as far as the allow-list is concerned: nothing, or one report for each detection that finds it.</summary>
    private static IEnumerable<Found> Classify(
        string caller,
        string origin,
        MemberInfo member,
        Type declaring,
        Detections enabled,
        bool judgeReceivers,
        Func<bool> receiverMayBeWolverine,
        Func<bool> argumentMayBeWolverine)
    {
        if (member is FieldInfo field)
        {
            if (enabled.HasFlag(Detections.Fields) && IsWolverineOrJasperFx(declaring))
            {
                yield return new Found(caller, declaring, "field: " + field, field.Name, Detections.Fields, origin);
            }

            yield break;
        }

        if (member is not MethodBase method)
        {
            yield break;
        }

        if (enabled.HasFlag(Detections.CallsOfWolverine) && IsWolverineOrJasperFx(declaring))
        {
            yield return new Found(caller, declaring, method.ToString()!, method.Name, Detections.CallsOfWolverine, origin);
        }
        else if (enabled.HasFlag(Detections.GenericArguments) && method.IsGenericMethod && method.GetGenericArguments().SelectMany(Expand).Any(IsWolverineOrJasperFx))
        {
            yield return new Found(caller, declaring, method.ToString()!, method.Name, Detections.GenericArguments, origin);
        }

        // A disposal or a stop is reported where its receiver can be a Wolverine or JasperFx object. A foreach over a BCL collection and a using of a CancellationTokenSource are the module's own.
        if (enabled.HasFlag(Detections.Disposal) && IsDisposalOrHosted(declaring, method) && (!judgeReceivers || IsWolverineOrJasperFx(declaring) || receiverMayBeWolverine()))
        {
            yield return new Found(caller, declaring, method.ToString()!, method.Name, Detections.Disposal, origin);
        }

        // A disposable handed to a parameter of type IDisposable, IAsyncDisposable, IHostedService or IHostedLifecycleService is judged as a receiver is: `await using (store.ConfigureAwait(false))` disposes the store
        // through ConfiguredAsyncDisposable, which implements none of the four, and ConfigureAwait(IAsyncDisposable, bool) is neither generic nor Wolverine's.
        if (enabled.HasFlag(Detections.DisposableArguments)
            && method.GetParameters().Any(static x => DisposalAndHostedTypes.Contains(x.ParameterType))
            && (!judgeReceivers || argumentMayBeWolverine()))
        {
            yield return new Found(caller, declaring, method.ToString()!, method.Name, Detections.DisposableArguments, origin);
        }
    }

    /// <summary>A member of <c>IDisposable</c>, <c>IAsyncDisposable</c>, <c>IHostedService</c> or <c>IHostedLifecycleService</c>, or the member of a type that implements one of them that has such a member's name.</summary>
    private static bool IsDisposalOrHosted(Type declaring, MethodBase method) =>
        DisposalAndHostedTypes.Contains(declaring)
        || (DisposalAndHostedMembers.Contains(method.Name, StringComparer.Ordinal) && DisposalAndHostedTypes.Any(x => x.IsAssignableFrom(declaring)));

    /// <summary>
    /// Whether the receiver of the call at <paramref name="callIndex" /> can be a Wolverine or JasperFx object. Its static type is read from the instruction that loads it: a local, an argument, a field (an async state machine's
    /// hoisted locals are fields), the return type of a call, a cast, or the type a <c>constrained.</c> prefix names. It can be one when that type is declared in such an assembly, implements or derives from a type of one, or is not
    /// knowable: <c>object</c>, <c>IDisposable</c>, <c>IAsyncDisposable</c>, <c>IHostedService</c> and <c>IHostedLifecycleService</c> themselves, a type parameter, or a receiver the walk cannot trace (a branch, a join, a <c>dup</c>, more
    /// than <see cref="WalkLimit" /> instructions). When in doubt it is reported: a false alarm costs an allow-list entry, a miss costs the host's store.
    /// </summary>
    private static bool MayBeWolverineObject(Body context, int callIndex, MemberInfo called, bool judgeBases = true)
    {
        Type? receiver = ReceiverType(context, callIndex, called as MethodBase);

        return receiver is null || MayBeWolverineObject(receiver, judgeBases);
    }

    /// <summary>
    /// Whether any argument of the call at <paramref name="callIndex" /> that goes to a parameter of type <c>IDisposable</c>, <c>IAsyncDisposable</c>, <c>IHostedService</c> or <c>IHostedLifecycleService</c> can be a Wolverine or
    /// JasperFx object: each is judged exactly as a receiver is, from the instruction that pushed its slot.
    /// </summary>
    private static bool DisposableArgumentMayBeWolverine(Body context, int callIndex, MethodBase? called, bool judgeBases)
    {
        if (called is null)
        {
            return true;
        }

        ParameterInfo[] parameters = called.GetParameters();

        for (int index = 0; index < parameters.Length; index++)
        {
            if (!DisposalAndHostedTypes.Contains(parameters[index].ParameterType))
            {
                continue;
            }

            // The last argument is on top of the stack; the first is under the others.
            Type? argument = SlotType(context, callIndex, parameters.Length - 1 - index);

            if (argument is null || MayBeWolverineObject(argument, judgeBases))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The types some public type of a Wolverine or JasperFx assembly derives from or implements, generic ones by definition: a receiver of one of them (<c>BackgroundService</c>, say, which Wolverine's public
    /// <c>HeartbeatBackgroundService</c> derives from) can be that Wolverine object, and is not knowable from its static type.
    /// </summary>
    private static readonly Lazy<HashSet<Type>> BasesOfWolverineTypes = new(static () =>
    {
        HashSet<Type> bases = [];
        HashSet<string> visited = new(StringComparer.Ordinal);
        Queue<Assembly> queue = new([typeof(IWolverineRuntime).Assembly, .. Module.GetReferencedAssemblies().Where(static x => IsWolverineOrJasperFxName(x.Name)).Select(Assembly.Load)]);

        while (queue.TryDequeue(out Assembly? assembly))
        {
            if (!visited.Add(assembly.GetName().Name!))
            {
                continue;
            }

            foreach (AssemblyName reference in assembly.GetReferencedAssemblies().Where(static x => IsWolverineOrJasperFxName(x.Name)))
            {
                try
                {
                    queue.Enqueue(Assembly.Load(reference));
                }
                catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    // An assembly of the graph that is not loadable here has no type the module's receivers can have.
                }
            }

            Type[] types;

            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = [.. e.Types.Where(static x => x is not null).Select(static x => x!)];
            }

            foreach (Type type in types.Where(static x => x.IsPublic || x.IsNestedPublic))
            {
                for (Type? parent = type.BaseType; parent is not null; parent = parent.BaseType)
                {
                    bases.Add(DefinitionOf(parent));
                }

                foreach (Type implemented in type.GetInterfaces())
                {
                    bases.Add(DefinitionOf(implemented));
                }
            }
        }

        return bases;
    });

    private static Type DefinitionOf(Type type) => type.IsGenericType ? type.GetGenericTypeDefinition() : type;

    private static bool IsWolverineOrJasperFxName(string? name) =>
        name is not null && (name.StartsWith("Wolverine", StringComparison.Ordinal) || name.StartsWith("JasperFx", StringComparison.Ordinal));

    /// <summary>Whether an unsealed type, or an interface, is a base of a public Wolverine or JasperFx type; an enumerator is the exception, since disposing one ends that enumeration and never its source.</summary>
    private static bool IsBaseOfAWolverineType(Type type)
    {
        Type definition = DefinitionOf(type);

        return !type.IsSealed
            && definition != typeof(IEnumerator<>)
            && definition != typeof(IAsyncEnumerator<>)
            && BasesOfWolverineTypes.Value.Contains(definition);
    }

    private static bool MayBeWolverineObject(Type receiver, bool judgeBases = true)
    {
        if (receiver.IsByRef)
        {
            receiver = receiver.GetElementType()!;
        }

        if (receiver.IsGenericParameter || receiver == typeof(object) || DisposalAndHostedTypes.Contains(receiver) || IsWolverineOrJasperFx(receiver))
        {
            return true;
        }

        if (judgeBases && IsBaseOfAWolverineType(receiver))
        {
            return true;
        }

        for (Type? type = receiver.BaseType; type is not null; type = type.BaseType)
        {
            if (IsWolverineOrJasperFx(type))
            {
                return true;
            }
        }

        return receiver.GetInterfaces().Any(IsWolverineOrJasperFx);
    }

    /// <summary>How far back the walk for a receiver goes before it gives up.</summary>
    private const int WalkLimit = 64;

    /// <summary>The static type of the receiver of a call, or <see langword="null" /> when it cannot be told.</summary>
    private static Type? ReceiverType(Body context, int callIndex, MethodBase? called)
    {
        if (called is null)
        {
            return null;
        }

        // A constrained. prefix names the receiver's type itself: a List<T>.Enumerator, say, which is a BCL struct.
        if (callIndex > 0 && context.Instructions[callIndex - 1].Code == OpCodes.Constrained)
        {
            return context.ResolveType(context.Instructions[callIndex - 1].Operand);
        }

        // The receiver is under the call's arguments: walk back to the instruction that pushed that slot, over what the others pushed and popped.
        return SlotType(context, callIndex, called.GetParameters().Length);
    }

    /// <summary>The static type of the value in the stack slot <paramref name="depth" /> places under the top at the call (0 is the last argument), or <see langword="null" /> when it cannot be told.</summary>
    private static Type? SlotType(Body context, int callIndex, int depth)
    {
        for (int index = callIndex - 1; index >= 0 && callIndex - index <= WalkLimit; index--)
        {
            Instruction instruction = context.Instructions[index];

            if (instruction.Code.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch or FlowControl.Return or FlowControl.Throw or FlowControl.Break)
            {
                return null;
            }

            (int pops, int pushes)? effect = context.StackEffect(instruction);

            if (effect is null)
            {
                return null;
            }

            if (depth < effect.Value.pushes)
            {
                return context.TypeProducedBy(instruction);
            }

            depth = depth - effect.Value.pushes + effect.Value.pops;

            // A join: the stack here may come from another path, so what was walked is not what the receiver was.
            if (context.Targets.Contains(instruction.Position))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>One instruction: where it is, what it is, its operand (a token, an index or a number) and the positions it may jump to.</summary>
    private sealed record Instruction(int Position, OpCode Code, int Operand, int[] Jumps);

    /// <summary>A method's body as the scan reads it: its instructions, the positions something jumps or catches at, and what resolves its tokens.</summary>
    private sealed class Body(MethodBase method, MethodBody body, List<Instruction> instructions)
    {
        private readonly Type[]? typeArguments = method.DeclaringType is { IsGenericType: true } owner ? owner.GetGenericArguments() : null;
        private readonly Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;

        public List<Instruction> Instructions { get; } = instructions;

        public HashSet<int> Targets { get; } =
        [
            .. instructions.SelectMany(static x => x.Jumps),
            .. body.ExceptionHandlingClauses.SelectMany(static x => new[] { x.TryOffset, x.TryOffset + x.TryLength, x.HandlerOffset, x.HandlerOffset + x.HandlerLength }),
            .. body.ExceptionHandlingClauses.Where(static x => x.Flags == ExceptionHandlingClauseOptions.Filter).Select(static x => x.FilterOffset),
        ];

        public MemberInfo? Resolve(int token)
        {
            try
            {
                return method.Module.ResolveMember(token, typeArguments, methodArguments);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or BadImageFormatException or MissingMemberException)
            {
                return null;
            }
        }

        public Type? ResolveType(int token) => Resolve(token) as Type;

        /// <summary>How many values the instruction takes off the stack and puts on it, or <see langword="null" /> when that is not known.</summary>
        public (int pops, int pushes)? StackEffect(Instruction instruction)
        {
            OpCode code = instruction.Code;

            if (code == OpCodes.Call || code == OpCodes.Callvirt || code == OpCodes.Newobj)
            {
                if (Resolve(instruction.Operand) is not MethodBase called)
                {
                    return null;
                }

                int pops = called.GetParameters().Length + (!called.IsStatic && code != OpCodes.Newobj ? 1 : 0);
                int pushes = code == OpCodes.Newobj || (called is MethodInfo info && info.ReturnType != typeof(void)) ? 1 : 0;

                return (pops, pushes);
            }

            int? popped = code.StackBehaviourPop switch
            {
                StackBehaviour.Pop0 => 0,
                StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
                StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi or StackBehaviour.Popi_popi8 or StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8
                    or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi => 2,
                StackBehaviour.Popi_popi_popi or StackBehaviour.Popref_popi_popi or StackBehaviour.Popref_popi_popi8 or StackBehaviour.Popref_popi_popr4 or StackBehaviour.Popref_popi_popr8
                    or StackBehaviour.Popref_popi_popref => 3,
                _ => null,
            };

            int? pushed = code.StackBehaviourPush switch
            {
                StackBehaviour.Push0 => 0,
                StackBehaviour.Push1 or StackBehaviour.Pushi or StackBehaviour.Pushi8 or StackBehaviour.Pushr4 or StackBehaviour.Pushr8 or StackBehaviour.Pushref => 1,
                StackBehaviour.Push1_push1 => 2,
                _ => null,
            };

            return popped is { } pop && pushed is { } push ? (pop, push) : null;
        }

        /// <summary>The static type of the value an instruction pushes, when it is a load of a local, an argument or a field, a call, a construction or a cast; otherwise <see langword="null" />.</summary>
        public Type? TypeProducedBy(Instruction instruction)
        {
            OpCode code = instruction.Code;

            if (code == OpCodes.Ldloc_0 || code == OpCodes.Ldloc_1 || code == OpCodes.Ldloc_2 || code == OpCodes.Ldloc_3)
            {
                return LocalType(code == OpCodes.Ldloc_0 ? 0 : code == OpCodes.Ldloc_1 ? 1 : code == OpCodes.Ldloc_2 ? 2 : 3);
            }

            if (code == OpCodes.Ldloc || code == OpCodes.Ldloc_S || code == OpCodes.Ldloca || code == OpCodes.Ldloca_S)
            {
                return LocalType(instruction.Operand);
            }

            if (code == OpCodes.Ldarg_0 || code == OpCodes.Ldarg_1 || code == OpCodes.Ldarg_2 || code == OpCodes.Ldarg_3)
            {
                return ArgumentType(code == OpCodes.Ldarg_0 ? 0 : code == OpCodes.Ldarg_1 ? 1 : code == OpCodes.Ldarg_2 ? 2 : 3);
            }

            if (code == OpCodes.Ldarg || code == OpCodes.Ldarg_S || code == OpCodes.Ldarga || code == OpCodes.Ldarga_S)
            {
                return ArgumentType(instruction.Operand);
            }

            if (code == OpCodes.Ldfld || code == OpCodes.Ldflda || code == OpCodes.Ldsfld || code == OpCodes.Ldsflda)
            {
                return (Resolve(instruction.Operand) as FieldInfo)?.FieldType;
            }

            if (code == OpCodes.Call || code == OpCodes.Callvirt)
            {
                return (Resolve(instruction.Operand) as MethodInfo)?.ReturnType;
            }

            if (code == OpCodes.Newobj)
            {
                return (Resolve(instruction.Operand) as ConstructorInfo)?.DeclaringType;
            }

            if (code == OpCodes.Castclass || code == OpCodes.Isinst || code == OpCodes.Unbox_Any)
            {
                return ResolveType(instruction.Operand);
            }

            return null;
        }

        private Type? LocalType(int index) => index < body.LocalVariables.Count ? body.LocalVariables[index].LocalType : null;

        private Type? ArgumentType(int index)
        {
            if (!method.IsStatic)
            {
                return index == 0 ? method.DeclaringType : ArgumentOf(index - 1);
            }

            return ArgumentOf(index);
        }

        private Type? ArgumentOf(int index)
        {
            ParameterInfo[] parameters = method.GetParameters();

            return index < parameters.Length ? parameters[index].ParameterType : null;
        }
    }

    /// <summary>Reads the instructions of a method body: each one's position, opcode, operand and the places it may jump to.</summary>
    private static List<Instruction> Decode(byte[] il)
    {
        List<Instruction> instructions = [];
        int position = 0;

        while (position < il.Length)
        {
            int start = position;
            short value = il[position] == 0xFE && position + 1 < il.Length ? unchecked((short) (0xFE00 | il[++position])) : il[position];
            position++;

            OpCode code = OpCodesByValue[value];
            int operand = 0;
            int[] jumps = [];

            switch (code.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                    operand = (sbyte) il[position];
                    jumps = [position + 1 + operand];
                    position += 1;
                    break;
                case OperandType.InlineBrTarget:
                    operand = BitConverter.ToInt32(il, position);
                    jumps = [position + 4 + operand];
                    position += 4;
                    break;
                case OperandType.ShortInlineI or OperandType.ShortInlineVar:
                    operand = il[position];
                    position += 1;
                    break;
                case OperandType.InlineVar:
                    operand = BitConverter.ToUInt16(il, position);
                    position += 2;
                    break;
                case OperandType.InlineI8 or OperandType.InlineR:
                    position += 8;
                    break;
                case OperandType.InlineSwitch:
                    int count = BitConverter.ToInt32(il, position);
                    int end = position + 4 + (4 * count);
                    jumps = [.. Enumerable.Range(0, count).Select(i => end + BitConverter.ToInt32(il, position + 4 + (4 * i)))];
                    position = end;
                    break;
                default:
                    operand = BitConverter.ToInt32(il, position);
                    position += 4;
                    break;
            }

            instructions.Add(new Instruction(start, code, operand, jumps));
        }

        return instructions;
    }

    private static IEnumerable<Type> Expand(Type type)
    {
        yield return type;

        foreach (Type inner in (type.HasElementType ? [type.GetElementType()!] : Array.Empty<Type>()).Concat(type.IsGenericType ? type.GetGenericArguments() : []).SelectMany(Expand))
        {
            yield return inner;
        }
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type;
    }

    private static bool IsWolverineOrJasperFx(Type type) =>
        !type.IsGenericParameter && type.Assembly.GetName().Name is { } name && (name.StartsWith("Wolverine", StringComparison.Ordinal) || name.StartsWith("JasperFx", StringComparison.Ordinal));

    /// <summary>Every kind of thing the scan must find, never run.</summary>
    private static class Fixture
    {
        public static void Run(
            MessageStoreCollection stores,
            ITenantedMessageSource source,
            IMessageStore store,
            IWolverineRuntime runtime,
            MultiTenantedMessageStore multiTenanted,
            IServiceProvider services,
            IHostedService hosted,
            IDisposable disposable)
        {
            _ = stores.FindAllAsync().AsTask();
            _ = source.RefreshAsync();
            _ = new MessageDescriptor(typeof(string), runtime);

            Func<Task<IReadOnlyList<Envelope>>> viaLambda = () => store.Admin.AllIncomingAsync();
            _ = viaLambda;

            IMessageStore captured = store;
            Func<MessageStoreRole> viaClosure = () => captured.Role;
            _ = viaClosure;

            // Kept alive by a call: a method group's delegate is only a ldvirtftn in this body, and a Release build drops one that nothing reads, which
            // would leave the scan nothing to find (the lambdas above stand in methods of their own, which every build keeps).
            Func<Task> group = stores.DrainAsync;
            GC.KeepAlive(group);

            _ = multiTenanted.DrainAsync();

            // A generic method of the container that resolves Wolverine's own types.
            _ = services.GetService<IWolverineRuntime>();
            _ = services.GetServices<AncillaryMessageStore>();

            // Disposing or stopping, on receivers that are or can be Wolverine's.
            disposable.Dispose();
            _ = store.DisposeAsync().AsTask();
            _ = hosted.StartAsync(CancellationToken.None);
            _ = stores.DisposeAsync().AsTask();

            // A field of Wolverine's.
            _ = MessageStoreCollection.DurabilityCapabilityUri;
        }

        /// <summary>DisposeAsync on an <c>IMessageStore</c> local.</summary>
        public static void DisposeOnLocal(IMessageStore store)
        {
            IMessageStore local = store;
            _ = local.DisposeAsync().AsTask();
        }

        /// <summary>DisposeAsync on an <c>IMessageStore</c> that lives across an await: a field of the async state machine.</summary>
        public static async Task DisposeOnHoistedField(IMessageStore store)
        {
            IMessageStore held = store;
            await Task.Yield();
            await held.DisposeAsync();
        }

        /// <summary>Dispose on what a local of type <c>object</c> holds, through a cast: the receiver's type is not knowable.</summary>
        public static void DisposeOnObjectLocal(object boxed)
        {
            object local = boxed;
            ((IDisposable) local).Dispose();
        }

        /// <summary>DisposeAsync on the return of a call that returns an <c>IMessageStore</c>.</summary>
        public static void DisposeOnCallReturn()
        {
            _ = Held().DisposeAsync().AsTask();
        }

        /// <summary>StopAsync on the host's Wolverine runtime, which the host runs as an <c>IHostedService</c> (the interface <c>IWolverineRuntime</c> itself is not one, so it is reached through that cast).</summary>
        public static Task StopTheRuntime(IWolverineRuntime runtime) => ((IHostedService) runtime).StopAsync(CancellationToken.None);

        /// <summary>StopAsync on the runtime's own class, whose static type is a Wolverine one that implements <c>IHostedService</c>.</summary>
        public static Task StopTheRuntimeClass(WolverineRuntime runtime) => runtime.StopAsync(CancellationToken.None);

        /// <summary>A disposable handed to a parameter: <c>ConfigureAwait(IAsyncDisposable, bool)</c> is neither generic nor Wolverine's, and the <c>ConfiguredAsyncDisposable</c> it returns implements none of the four interfaces.</summary>
        public static async Task DisposeThroughAParameter(IMessageStore store)
        {
            await using (store.ConfigureAwait(false))
            {
            }
        }

        /// <summary>The non-generic resolve of a Wolverine type by a type token.</summary>
        public static object? ResolveWithATypeToken(IServiceProvider services) => services.GetService(typeof(IWolverineRuntime));

        /// <summary>A stop on the .NET base class of Wolverine's public <c>HeartbeatBackgroundService</c>.</summary>
        public static Task StopTheBaseClass(IHostedService hosted) =>
            hosted is BackgroundService worker ? worker.StopAsync(CancellationToken.None) : Task.CompletedTask;

        private static IMessageStore Held() => throw new NotSupportedException();
    }

    /// <summary>What the module does itself and the scan must leave alone: a foreach, a using, an await using of the BCL's.</summary>
    private static class QuietFixture
    {
        /// <summary>A foreach over an interface: <c>IEnumerator&lt;IMessageStore&gt;.Dispose</c>, a BCL type.</summary>
        public static int ForeachOverAnInterface(IReadOnlyList<IMessageStore> stores)
        {
            int count = 0;

            foreach (IMessageStore store in stores)
            {
                _ = store;
                count++;
            }

            return count;
        }

        /// <summary>A foreach over a <c>List</c>: the struct enumerator's <c>Dispose</c>.</summary>
        public static int ForeachOverAList(List<string> names)
        {
            int count = 0;

            foreach (string name in names)
            {
                count += name.Length;
            }

            return count;
        }

        /// <summary>A using of the module's own <c>CancellationTokenSource</c>.</summary>
        public static void UsingATokenSource()
        {
            using CancellationTokenSource source = new();
            source.Cancel();
        }

        /// <summary>An await using of a BCL <c>IAsyncDisposable</c> through <c>ConfigureAwait</c>, the house idiom: the argument is a <c>Utf8JsonWriter</c>.</summary>
        public static async Task AwaitUsingConfiguredBcl(Stream stream)
        {
            await using (new System.Text.Json.Utf8JsonWriter(stream).ConfigureAwait(false))
            {
            }
        }

        /// <summary>A <c>CancellationTokenSource</c> handed to a parameter of type <c>IDisposable</c>.</summary>
        public static void PassATokenSource() => Hold(new CancellationTokenSource());

        private static void Hold(IDisposable disposable) => _ = disposable;

        /// <summary>An await using of a BCL <c>IAsyncDisposable</c>, in an async state machine.</summary>
        public static async Task AwaitUsingABclType(Stream stream)
        {
            await using System.Text.Json.Utf8JsonWriter writer = new(stream);
            writer.WriteStartObject();
            await writer.FlushAsync();
        }
    }
}
