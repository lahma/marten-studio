using Microsoft.Extensions.DependencyInjection;

namespace DataStudio.Kafka.Core.Clusters;

/// <summary>
/// The clock the engine, its drivers and the Kafka module run on: the host's <see cref="TimeProvider" /> when its container has one (registered before
/// or after <c>AddKafka()</c>, since it is looked up on first use), and <see cref="TimeProvider.System" /> when it has none. The engine registers this
/// and never a <see cref="TimeProvider" /> of its own, because a host's <c>TryAddSingleton&lt;TimeProvider&gt;</c> that came after it would silently lose
/// to the system clock (AGENTS.md: registering Data Studio never changes host behaviour).
/// </summary>
/// <param name="time">The clock.</param>
internal sealed class KafkaEngineClock(TimeProvider time)
{
    /// <summary>The clock every engine service reads.</summary>
    public TimeProvider Time { get; } = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>Resolves the clock of <paramref name="provider" />: the host's <see cref="TimeProvider" />, or the system's.</summary>
    /// <param name="provider">The container.</param>
    public static KafkaEngineClock Resolve(IServiceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return new KafkaEngineClock(provider.GetService<TimeProvider>() ?? TimeProvider.System);
    }

    /// <summary>
    /// Builds <typeparamref name="T" /> from the container with the engine's clock as its <see cref="TimeProvider" />, and everything else resolved from
    /// <paramref name="provider" />: the constructors keep taking a <see cref="TimeProvider" />, so a test builds one with a clock of its own.
    /// </summary>
    /// <typeparam name="T">The service.</typeparam>
    /// <param name="provider">The container.</param>
    public static T Create<T>(IServiceProvider provider)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(provider);

        return ActivatorUtilities.CreateInstance<T>(provider, provider.GetRequiredService<KafkaEngineClock>().Time);
    }
}
