using Microsoft.Extensions.DependencyInjection;

using Wolverine;
using Wolverine.Runtime;

namespace DataStudio.Wolverine.Services;

/// <summary>The durability settings the Stuck messages and Nodes and agents pages name: how long a row waits before Wolverine takes it for stuck, how often it polls for scheduled messages, how long a node may miss its health check, and whether an agent runs.</summary>
/// <param name="InboxStaleTime">How long a node may hold an inbox row before it is recoverable, or <see langword="null" /> when none is set.</param>
/// <param name="OutboxStaleTime">How long an outbox row may wait before it is stale, or <see langword="null" /> when none is set.</param>
/// <param name="RunsAgent">Whether the durability mode runs a durability agent.</param>
/// <param name="ScheduledJobPollingTime">How often Wolverine's poller looks for scheduled messages that are due, or <see langword="null" /> when it cannot be read: a scheduled message due a moment ago may not have been reached yet.</param>
/// <param name="StaleNodeTimeout">How long a node may go without a health check before Wolverine takes it for dormant, or <see langword="null" /> when it cannot be read.</param>
/// <param name="Mode">The durability mode's name (<c>Balanced</c>, <c>Solo</c>, ...), or <see langword="null" /> when it cannot be read.</param>
internal sealed record WolverineDurabilitySettings(
    TimeSpan? InboxStaleTime,
    TimeSpan? OutboxStaleTime,
    bool RunsAgent,
    TimeSpan? ScheduledJobPollingTime = null,
    TimeSpan? StaleNodeTimeout = null,
    string? Mode = null);

/// <summary>What the module reads of the application's Wolverine to say what a replay will do: whether a durability agent runs (D57, "Writes").</summary>
internal interface IWolverineDurabilityParts
{
    /// <summary>
    /// Whether the application's durability mode runs a durability agent, which moves dead letters marked replayable back to the inbox. <see langword="false" /> for <c>MediatorOnly</c>, <c>Serverless</c> and
    /// <c>ServerlessWithOutbox</c>; <see langword="true" /> otherwise, and when the mode cannot be read (no sentence is better than a wrong one).
    /// </summary>
    bool RunsDurabilityAgent { get; }

    /// <summary>The settings the Stuck messages page says: the two stale times in force and whether an agent runs. A reading that has no stale times says none.</summary>
    WolverineDurabilitySettings Settings => new(null, null, RunsDurabilityAgent);
}

/// <summary>
/// The real reading, of the host's own <c>IWolverineRuntime</c>: its options' durability mode, which is configuration in memory, no IO. Read only once the host has started, as every other read of the runtime is.
/// <c>WolverineCallAllowListTests</c> lists every call of it.
/// </summary>
/// <param name="services">The application's root service provider.</param>
internal sealed class WolverineRuntimeDurabilityParts(IServiceProvider services) : IWolverineDurabilityParts
{
    /// <inheritdoc />
    public WolverineDurabilitySettings Settings
    {
        get
        {
            IWolverineRuntime? runtime = services.GetService<IWolverineRuntime>();

            if (runtime is null)
            {
                return new WolverineDurabilitySettings(null, null, true);
            }

            DurabilitySettings durability = runtime.Options.Durability;

            return new WolverineDurabilitySettings(
                durability.InboxStaleTime,
                durability.OutboxStaleTime,
                durability.Mode is not (DurabilityMode.MediatorOnly or DurabilityMode.Serverless or DurabilityMode.ServerlessWithOutbox),
                durability.ScheduledJobPollingTime,
                durability.StaleNodeTimeout,
                durability.Mode.ToString());
        }
    }

    /// <inheritdoc />
    public bool RunsDurabilityAgent
    {
        get
        {
            IWolverineRuntime? runtime = services.GetService<IWolverineRuntime>();

            if (runtime is null)
            {
                return true;
            }

            return runtime.Options.Durability.Mode is not (DurabilityMode.MediatorOnly or DurabilityMode.Serverless or DurabilityMode.ServerlessWithOutbox);
        }
    }
}
