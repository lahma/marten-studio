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

/// <summary>A host's replay confirmation: asked about one dead letter, it answers the lines a test scripted.</summary>
public sealed class ScriptedReplayConfirmation : IWolverineReplayConfirmation
{
    private readonly List<WolverineReplayConfirmationQuestion> asked = [];

    /// <summary>The lines it answers with.</summary>
    public IReadOnlyList<string> Lines { get; set; } = ["The device runs program 7."];

    /// <summary>When set, answers instead of <see cref="Lines" />: a confirmation that waits, throws or returns nothing.</summary>
    public Func<WolverineReplayConfirmationQuestion, CancellationToken, Task<IReadOnlyList<string>>>? AnswerAsync { get; set; }

    /// <summary>Every question asked, in order.</summary>
    public IReadOnlyList<WolverineReplayConfirmationQuestion> Asked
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
    public Task<IReadOnlyList<string>> DescribeAsync(WolverineReplayConfirmationQuestion question, CancellationToken cancellationToken)
    {
        lock (asked)
        {
            asked.Add(question);
        }

        return AnswerAsync is { } later ? later(question, cancellationToken) : Task.FromResult(Lines);
    }
}

/// <summary>A host's write hook: it keeps what it was called with and does what a test scripted, which by default is to run the write.</summary>
public sealed class ScriptedWriteHook : IWolverineWriteHook
{
    private readonly List<WolverineWriteContext> calls = [];

    /// <summary>What the hook does.</summary>
    public Func<WolverineWriteContext, Func<CancellationToken, Task<WolverineWriteReceipt>>, CancellationToken, Task<WolverineWriteReceipt>> Behaviour { get; set; } = static (_, next, token) => next(token);

    /// <summary>Every write it was called around, in order.</summary>
    public IReadOnlyList<WolverineWriteContext> Calls
    {
        get
        {
            lock (calls)
            {
                return [.. calls];
            }
        }
    }

    /// <inheritdoc />
    public Task<WolverineWriteReceipt> RunAsync(WolverineWriteContext write, Func<CancellationToken, Task<WolverineWriteReceipt>> next, CancellationToken cancellationToken)
    {
        lock (calls)
        {
            calls.Add(write);
        }

        return Behaviour(write, next, cancellationToken);
    }
}
