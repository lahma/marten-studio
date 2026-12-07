using Dekaf.Admin;
using Dekaf.Consumer;

using Microsoft.Extensions.Logging;

using DekafConsumerBuilder = global::Dekaf.ConsumerBuilder<string, byte[]>;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>Why a cluster's builder callback was refused: a kind, never a value or an exception's message, because a message can hold a secret.</summary>
internal enum DekafRefusalKind
{
    /// <summary>The client has a group id, or the consumer takes part in a group.</summary>
    Group,

    /// <summary>The client has an interceptor.</summary>
    Interceptor,

    /// <summary>The client has a record filter.</summary>
    RecordFilter,

    /// <summary>The client would connect to servers other than the cluster's, or to bootstrap controllers.</summary>
    OtherServers,

    /// <summary>The client subscribes to topics.</summary>
    Subscription,

    /// <summary>The callback threw: <see cref="DekafRefusal.Detail" /> is the exception's type.</summary>
    Threw,

    /// <summary>Dekaf's own <c>Build()</c> refused the options the callback built, which the callback did not throw: <see cref="DekafRefusal.Detail" /> is the exception's type.</summary>
    BuildRefused,

    /// <summary>The built client does not show its configuration through Dekaf's public view, so what the callback built cannot be seen.</summary>
    Unreadable,

    /// <summary>The built admin client still allows topic auto-creation after the driver's last-word override: a builder callback of it left that on, and the client would be one a metadata request could make write.</summary>
    AutoCreation,

    /// <summary>The callback is not an <c>Action</c> of the builder the driver builds.</summary>
    WrongType,
}

/// <summary>A refusal: the kind and, for two kinds, the one name that says which.</summary>
/// <param name="Kind">What was refused.</param>
/// <param name="Detail">The exception's type name, for <see cref="DekafRefusalKind.Threw" /> and <see cref="DekafRefusalKind.BuildRefused" />.</param>
internal sealed record DekafRefusal(DekafRefusalKind Kind, string? Detail = null)
{
    /// <summary>The code an error value carries: <c>CallbackRefused</c> and the kind.</summary>
    public string Code => "CallbackRefused" + Kind;
}

/// <summary>The refusal of a cluster's builder callback, as the exception a client's construction raises; the wire turns it into a value.</summary>
internal sealed class DekafCallbackRefusedException : Exception
{
    /// <summary>Creates the exception for a refusal.</summary>
    /// <param name="refusal">The refusal.</param>
    public DekafCallbackRefusedException(DekafRefusal refusal)
        : base(refusal?.Code)
    {
        Refusal = refusal!;
    }

    /// <summary>The refusal.</summary>
    public DekafRefusal Refusal { get; }
}

/// <summary>
/// The read-only check of a cluster's builder callback (D37, decision 6 of 360-C, decision 9 of the Critter Stack 7 plan taken in 370-D). A callback runs on Dekaf's own builder, after the neutral connection and
/// before the driver's overrides; the check then reads the client the builder built through Dekaf's <b>public views</b> of it (<see cref="IAdminClientConfigurationInfo" />, <see cref="IConsumerConfigurationInfo" /> and
/// <see cref="IConsumerCommitConfiguration" />, Dekaf 1.31.0), before the client connects, and refuses the cluster for what would make a read write or reach other servers. The driver reaches no private member of Dekaf.
/// Every other setting a callback can reach is replaced by an override applied last, harmless, or refused by Dekaf's own <c>Build()</c>: <c>DekafCallbackClassificationTests</c> classifies every public setting of
/// <c>ConsumerOptions</c> and <c>AdminClientOptions</c> and fails on one a later Dekaf adds until it is classified.
/// </summary>
internal static class DekafCallbackCheck
{
    /// <summary>
    /// Checks the consumer a callback shaped: builds it (it connects to nothing), checks what it built through the views, and disposes it.
    /// </summary>
    /// <param name="settings">The consumer's settings.</param>
    /// <param name="loggerFactory">The logger factory the client is built with.</param>
    /// <returns>The refusal, or <see langword="null" /> when the callback is allowed.</returns>
    public static DekafRefusal? CheckConsumer(DekafConsumerSettings settings, ILoggerFactory loggerFactory)
    {
        IKafkaConsumer<string, byte[]> probe;

        try
        {
            probe = BuildConsumer(settings, loggerFactory);
        }
        catch (DekafCallbackRefusedException exception)
        {
            return exception.Refusal;
        }

        try
        {
            return CheckBuilt(probe, settings);
        }
        finally
        {
            DisposeQuietly(probe);
        }
    }

    /// <summary>
    /// Runs a cluster's callback on a consumer builder and builds the consumer (it connects to nothing), telling apart what went wrong: an exception from the callback (or from the driver's own settings) is
    /// <see cref="DekafRefusalKind.Threw" />, and an exception from Dekaf's <c>Build()</c> of what the callback built (Dekaf validates its options there, and refuses, for one, an offset reset for new partitions on a consumer
    /// with no group) is <see cref="DekafRefusalKind.BuildRefused" />. Each names the exception's type and never its message, which can hold a secret.
    /// </summary>
    /// <param name="settings">The consumer's settings.</param>
    /// <param name="loggerFactory">The logger factory the client is built with.</param>
    /// <returns>The consumer, built and not connected.</returns>
    /// <exception cref="DekafCallbackRefusedException">The callback was refused, or Dekaf refused what it built.</exception>
    internal static IKafkaConsumer<string, byte[]> BuildConsumer(DekafConsumerSettings settings, ILoggerFactory loggerFactory)
    {
        DekafConsumerBuilder builder;

        try
        {
            builder = settings.CreateBuilder(loggerFactory);
        }
        catch (DekafCallbackRefusedException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.Threw, exception.GetType().Name));
        }

        try
        {
            return builder.Build();
        }
        catch (Exception exception)
        {
            throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.BuildRefused, exception.GetType().Name));
        }
    }

    /// <summary>
    /// Checks a consumer a builder has built but not connected: the scan reader runs this between <c>Build()</c> and <c>InitializeAsync</c>, so a refused consumer never reaches the cluster. Only Dekaf's public
    /// views are read: a client that does not show them is refused (<see cref="DekafRefusalKind.Unreadable" />), never let through.
    /// </summary>
    /// <param name="built">The built consumer.</param>
    /// <param name="settings">The settings it was built from.</param>
    /// <returns>The refusal, or <see langword="null" /> when the callback is allowed.</returns>
    public static DekafRefusal? CheckBuilt(IKafkaConsumer<string, byte[]> built, DekafConsumerSettings settings)
    {
        if (built is not IConsumerConfigurationInfo info || built is not IConsumerCommitConfiguration commit)
        {
            return new DekafRefusal(DekafRefusalKind.Unreadable);
        }

        // A group is what makes a scan consumer commit (measured: a callback's group id with auto-commit left a group with offsets on the broker).
        if (!string.IsNullOrEmpty(info.GroupId) || commit.HasConsumerGroup)
        {
            return new DekafRefusal(DekafRefusalKind.Group);
        }

        if (info.HasInterceptors)
        {
            return new DekafRefusal(DekafRefusalKind.Interceptor);
        }

        if (info.HasRecordFilter)
        {
            return new DekafRefusal(DekafRefusalKind.RecordFilter);
        }

        if (built.Subscription.Count > 0 || built.SubscriptionPattern is not null)
        {
            return new DekafRefusal(DekafRefusalKind.Subscription);
        }

        return SameServers(info.BootstrapServers, settings.Endpoint.BootstrapServers) ? null : new DekafRefusal(DekafRefusalKind.OtherServers);
    }

    /// <summary>
    /// Checks the admin client a callback shaped, as <see cref="CheckConsumer" /> does the consumer: builds it on the one path (it connects to nothing), checks what it built through the view, and disposes it
    /// quietly, so that nothing escapes but the answer (the driver's <c>Validate</c> never throws).
    /// </summary>
    /// <param name="settings">The admin settings.</param>
    /// <param name="loggerFactory">The logger factory the client is built with.</param>
    /// <returns>The refusal, or <see langword="null" /> when the callback is allowed.</returns>
    public static DekafRefusal? CheckAdmin(DekafAdminSettings settings, ILoggerFactory loggerFactory) =>
        CheckAdmin(() => BuildAdmin(settings, loggerFactory));

    /// <summary>The check of an admin probe with its build given, so that a test can give one whose disposal throws.</summary>
    /// <param name="build">Builds and checks the admin client, as <see cref="BuildAdmin" /> does.</param>
    /// <returns>The refusal, or <see langword="null" /> when the callback is allowed.</returns>
    internal static DekafRefusal? CheckAdmin(Func<IAdminClient> build)
    {
        IAdminClient probe;

        try
        {
            probe = build();
        }
        catch (DekafCallbackRefusedException exception)
        {
            return exception.Refusal;
        }

        DisposeQuietly(probe);
        return null;
    }

    /// <summary>
    /// Builds the admin client a cluster is read through, on the one path every cluster takes: the neutral connection, the cluster's callback when it has one, the driver's overrides last
    /// (<see cref="DekafAdminSettings.CreateBuilder" />), Dekaf's <c>Build()</c> (it connects to nothing), and the check of what was built through the public view.
    /// </summary>
    /// <param name="settings">The admin settings.</param>
    /// <param name="loggerFactory">The logger factory the client is built with.</param>
    /// <returns>The admin client, built, checked and not connected.</returns>
    /// <exception cref="DekafCallbackRefusedException">The callback was refused, or Dekaf refused what it built.</exception>
    public static IAdminClient BuildAdmin(DekafAdminSettings settings, ILoggerFactory loggerFactory)
    {
        AdminClientBuilder builder;

        try
        {
            builder = settings.CreateBuilder(loggerFactory);
        }
        catch (DekafCallbackRefusedException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.Threw, exception.GetType().Name));
        }

        IAdminClient built;

        try
        {
            built = builder.Build();
        }
        catch (Exception exception)
        {
            throw new DekafCallbackRefusedException(new DekafRefusal(DekafRefusalKind.BuildRefused, exception.GetType().Name));
        }

        if (CheckBuilt(built, settings) is { } refusal)
        {
            DisposeQuietly(built);
            throw new DekafCallbackRefusedException(refusal);
        }

        return built;
    }

    /// <summary>
    /// Checks an admin client a builder has built but not connected, through <see cref="IAdminClientConfigurationInfo" />: its servers are the cluster's and it has no bootstrap controllers. Auto-creation is off
    /// by the driver's last-word override, and the client has no group at all.
    /// </summary>
    /// <param name="built">The built admin client.</param>
    /// <param name="settings">The settings it was built from.</param>
    /// <returns>The refusal, or <see langword="null" /> when the callback is allowed.</returns>
    public static DekafRefusal? CheckBuilt(IAdminClient built, DekafAdminSettings settings)
    {
        if (built is not IAdminClientConfigurationInfo info)
        {
            return new DekafRefusal(DekafRefusalKind.Unreadable);
        }

        if (info.BootstrapControllers.Count > 0 || !SameServers(info.BootstrapServers, settings.Endpoint.BootstrapServers))
        {
            return new DekafRefusal(DekafRefusalKind.OtherServers);
        }

        // The driver's override says false after the callback; a client that says otherwise is not the one the driver built, and a metadata request of it could create a topic.
        return info.AllowAutoTopicCreation ? new DekafRefusal(DekafRefusalKind.AutoCreation) : null;
    }

    /// <summary>Whether a client's servers are the cluster's: the same set of <c>host:port</c> entries as Dekaf reads them, the host compared ignoring ASCII case (#146).</summary>
    private static bool SameServers(IReadOnlyList<string> built, IReadOnlyList<string> cluster) => DekafServers.Same(built, cluster);

    private static void DisposeQuietly(object? client)
    {
        try
        {
            switch (client)
            {
                case IAsyncDisposable asyncDisposable:
                    asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    break;
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
            }
        }
        catch (Exception)
        {
            // A probe that was never connected has nothing to say when it is disposed.
        }
    }
}
