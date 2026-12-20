namespace DataStudio.Wolverine.Tests.Support;

/// <summary>A host's audit sink that keeps what it was given, and fails or hangs when a test says so.</summary>
public sealed class RecordingAuditSink : IWolverineAuditSink
{
    private readonly List<WolverineAuditRecord> records = [];

    /// <summary>What this sink is told when it is called: nothing, a throw, or a wait that never ends.</summary>
    public Func<Task>? Behaviour { get; set; }

    /// <summary>The records received, in order.</summary>
    public IReadOnlyList<WolverineAuditRecord> Records
    {
        get
        {
            lock (records)
            {
                return [.. records];
            }
        }
    }

    /// <inheritdoc />
    public async Task RecordAsync(WolverineAuditRecord record, CancellationToken cancellationToken)
    {
        lock (records)
        {
            records.Add(record);
        }

        if (Behaviour is not null)
        {
            await Behaviour();
        }
    }
}

/// <summary>A second sink type, so that two sinks of the host can be told apart.</summary>
public sealed class SecondAuditSink : IWolverineAuditSink
{
    private readonly List<WolverineAuditRecord> records = [];

    /// <summary>The records received.</summary>
    public IReadOnlyList<WolverineAuditRecord> Records
    {
        get
        {
            lock (records)
            {
                return [.. records];
            }
        }
    }

    /// <inheritdoc />
    public Task RecordAsync(WolverineAuditRecord record, CancellationToken cancellationToken)
    {
        lock (records)
        {
            records.Add(record);
        }

        return Task.CompletedTask;
    }
}

/// <summary>A host's replay gate: asked about message types, it answers what a test scripted.</summary>
public sealed class ScriptedReplayGate : IWolverineReplayGate
{
    private readonly List<WolverineReplayQuestion> asked = [];

    /// <summary>The answer for a message type; every type is allowed by default.</summary>
    public Func<string, WolverineReplayVerdict> Answer { get; set; } = static _ => WolverineReplayVerdict.Allow();

    /// <summary>When set, answers instead of <see cref="Answer" />: a gate that waits, or returns nothing.</summary>
    public Func<WolverineReplayQuestion, CancellationToken, ValueTask<WolverineReplayVerdict>>? AnswerAsync { get; set; }

    /// <summary>Every question asked, in order.</summary>
    public IReadOnlyList<WolverineReplayQuestion> Asked
    {
        get
        {
            lock (asked)
            {
                return [.. asked];
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<WolverineReplayVerdict> CanReplayAsync(WolverineReplayQuestion question, CancellationToken cancellationToken)
    {
        lock (asked)
        {
            asked.Add(question);
        }

        return AnswerAsync is { } later ? later(question, cancellationToken) : ValueTask.FromResult(Answer(question.MessageType));
    }
}
