using System.Reflection;
using System.Text;


using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Persistence.Durability.DeadLetterManagement;

namespace DataStudio.Wolverine.Tests.Support;

/// <summary>
/// A store's <c>IDeadLetters</c> over a list a test fills: it answers the three reads the module makes (<c>QueryAsync</c>, the options overload of <c>SummarizeAllAsync</c> and <c>DeadLetterEnvelopeByIdAsync</c>) and its
/// <c>Capabilities</c>, filters as Wolverine's own stores do for the criteria the module sends, records every query it was asked, and throws on any other member (a replay or a discard is not a read). A
/// <see cref="DispatchProxy" />, which is the BCL's.
/// </summary>
public class FakeDeadLetters : DispatchProxy
{
    private readonly Lock gate = new();
    private readonly List<DeadLetterEnvelopeQuery> queries = [];
    private readonly List<DeadLetterSummaryOptions> summaries = [];
    private readonly List<Guid> lookups = [];

    /// <summary>The dead letters the store holds.</summary>
    public List<DeadLetterEnvelope> Items { get; } = [];

    /// <summary>What the store reports.</summary>
    public DeadLetterCapabilities Capabilities { get; set; } = DeadLetterCapabilities.All;

    /// <summary>When set, every read waits for it first: a test makes a read slow, fail or never come.</summary>
    public Func<Task>? Before { get; set; }

    /// <summary>Every query asked of <c>QueryAsync</c>, in order, as it was sent (a copy of the criteria).</summary>
    public IReadOnlyList<DeadLetterEnvelopeQuery> Queries
    {
        get
        {
            lock (gate)
            {
                return [.. queries];
            }
        }
    }

    /// <summary>Every option set asked of <c>SummarizeAllAsync</c>.</summary>
    public IReadOnlyList<DeadLetterSummaryOptions> Summaries
    {
        get
        {
            lock (gate)
            {
                return [.. summaries];
            }
        }
    }

    /// <summary>The ids asked of <c>DeadLetterEnvelopeByIdAsync</c>.</summary>
    public IReadOnlyList<Guid> Lookups
    {
        get
        {
            lock (gate)
            {
                return [.. lookups];
            }
        }
    }

    /// <summary>Makes the store's dead letters.</summary>
    /// <param name="fake">The object a test fills and reads.</param>
    public static IDeadLetters Make(out FakeDeadLetters fake)
    {
        IDeadLetters proxy = Create<IDeadLetters, FakeDeadLetters>();
        fake = (FakeDeadLetters) (object) proxy;

        return proxy;
    }

    /// <summary>One dead letter, as a database store reads it back.</summary>
    /// <param name="messageType">The message type's full name.</param>
    /// <param name="exceptionType">The exception type's full name.</param>
    /// <param name="exceptionMessage">The exception's message.</param>
    /// <param name="endpoint">The endpoint that received it.</param>
    /// <param name="tenant">The envelope's tenant.</param>
    /// <param name="failedAt">When it failed.</param>
    /// <param name="replayable">Whether it is marked replayable.</param>
    /// <param name="body">The stored body as text, or <see langword="null" /> for none stored.</param>
    /// <param name="contentType">The envelope's content type.</param>
    /// <param name="id">Its id, or a new one.</param>
    public static DeadLetterEnvelope Letter(
        string messageType = "Orders.PlaceOrder",
        string exceptionType = "System.InvalidOperationException",
        string exceptionMessage = "boom",
        string endpoint = "local://orders/",
        string? tenant = null,
        DateTimeOffset? failedAt = null,
        bool replayable = false,
        string? body = "{\"orderId\":42}",
        string? contentType = "application/json",
        Guid? id = null)
    {
        Guid identity = id ?? Guid.NewGuid();
        DateTimeOffset at = failedAt ?? new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

        Envelope envelope = new()
        {
            Id = identity,
            TenantId = tenant,
            Destination = new Uri(endpoint),
            ContentType = contentType,
            Attempts = 3,
            CorrelationId = "corr-1",
            ConversationId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
        };

        if (body is not null)
        {
            envelope.Data = Encoding.UTF8.GetBytes(body);
        }

        return new DeadLetterEnvelope(identity, null, envelope, messageType, endpoint, "orders-service", exceptionType, exceptionMessage, at, replayable)
        {
            FailedAt = at,
            FailureGroup = exceptionType + "#1",
            FailureTitle = "Order failed",
        };
    }

    private static bool Matches(DeadLetterEnvelopeQuery query, DeadLetterEnvelope item)
    {
        DateTimeOffset time = query.RangeOn == DeadLetterTimeField.FailedAt ? item.FailedAt ?? item.SentAt : item.SentAt;

        return (string.IsNullOrEmpty(query.MessageType) || item.MessageType == query.MessageType)
            && (string.IsNullOrEmpty(query.ExceptionType) || item.ExceptionType == query.ExceptionType)
            && (string.IsNullOrEmpty(query.ReceivedAt) || item.ReceivedAt == query.ReceivedAt)
            && query.MatchesExceptionMessage(item.ExceptionMessage)
            && query.MatchesFailureGroup(item.FailureGroup, item.ExceptionType)
            && query.MatchesArchived(item.ArchivedAt)
            && (query.Replayable is null || item.Replayable == query.Replayable)
            && (query.Range.From is null || time >= query.Range.From)
            && (query.Range.To is null || time <= query.Range.To);
    }

    private async Task<DeadLetterEnvelopeResults> QueryAsync(DeadLetterEnvelopeQuery query)
    {
        lock (gate)
        {
            queries.Add(query);
        }

        if (Before is not null)
        {
            await Before();
        }

        List<DeadLetterEnvelope> matching = [.. Items.Where(item => Matches(query, item)).OrderBy(static x => x.FailedAt)];
        int page = Math.Max(query.PageNumber, 1);

        return new DeadLetterEnvelopeResults
        {
            TotalCount = matching.Count,
            PageNumber = page,
            Envelopes = [.. matching.Skip((page - 1) * query.PageSize).Take(query.PageSize)],
        };
    }

    private async Task<IReadOnlyList<DeadLetterGroupSummary>> SummarizeAsync(DeadLetterSummaryOptions options)
    {
        lock (gate)
        {
            summaries.Add(options);
        }

        if (Before is not null)
        {
            await Before();
        }

        return DeadLetterSummaries.Group(Items.Where(item => Matches(options.Query, item)), string.Empty, null, options.Grouping);
    }

    private async Task<DeadLetterEnvelope?> ByIdAsync(Guid id)
    {
        lock (gate)
        {
            lookups.Add(id);
        }

        if (Before is not null)
        {
            await Before();
        }

        return Items.FirstOrDefault(x => x.Id == id);
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        "get_Capabilities" => Capabilities,
        "QueryAsync" => QueryAsync((DeadLetterEnvelopeQuery) args![0]!),
        "SummarizeAllAsync" when args!.Length == 3 && args[1] is DeadLetterSummaryOptions options => SummarizeAsync(options),
        "DeadLetterEnvelopeByIdAsync" => ByIdAsync((Guid) args![0]!),
        _ => throw new NotSupportedException("The fake dead letters answer QueryAsync, SummarizeAllAsync, DeadLetterEnvelopeByIdAsync and Capabilities only; the module asked for " + targetMethod?.Name),
    };
}
