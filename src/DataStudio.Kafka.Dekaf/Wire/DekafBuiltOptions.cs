using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

using Dekaf.Admin;
using Dekaf.Consumer;

namespace DataStudio.Kafka.Dekaf.Wire;

/// <summary>What the driver read of a built consumer: its options, and the interceptors Dekaf keeps on them.</summary>
/// <param name="Options">The options the consumer was built with.</param>
/// <param name="Interceptors">The interceptors registered on the builder, or <see langword="null" /> when none.</param>
internal sealed record DekafConsumerView(ConsumerOptions Options, IReadOnlyList<object>? Interceptors);

/// <summary>
/// The only place the driver reads Dekaf's private state (D37, hard rule 17): the options a built client was given, which a host's builder callback shaped and Dekaf's builder offers no way to read
/// back. A cluster's callback is run on Dekaf's own builder, and the driver must see what it did before the client connects, so the read-only check (<see cref="DekafCallbackCheck" />) reads the built
/// options through these accessors and nowhere else: <c>AdminClient._options</c>, <c>KafkaConsumer&lt;TKey, TValue&gt;._options</c> and the internal getter <c>ConsumerOptions.Interceptors</c>, the one
/// setting a callback can make that is neither public on the options nor visible on the consumer (<c>ForbiddenDekafCallsTests</c> names these three as the only private members the driver reaches).
/// </summary>
/// <remarks>
/// <b>Why, and what removes it.</b> Dekaf has no public view of a built client's options: thomhurst/Dekaf#4268 asks for one. When a Dekaf release has it, the floor moves to that release and this class
/// goes. Until then the read is guarded three ways: it happens only for a cluster that carries a callback (a cluster without one is built as before, with no probe and no private read), a read that
/// throws is a value (<see langword="false" />, "cannot read") and never an exception out of the driver, and a cluster whose options cannot be read is not listed.
/// </remarks>
internal static class DekafBuiltOptions
{
    /// <summary>The name of the private field both clients keep their options in.</summary>
    internal const string OptionsField = "_options";

    /// <summary>The name of the internal getter of the interceptors on <see cref="ConsumerOptions" />.</summary>
    internal const string InterceptorsGetter = "get_Interceptors";

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = OptionsField)]
    private static extern ref AdminClientOptions AdminOptionsOf(AdminClient client);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = OptionsField)]
    private static extern ref ConsumerOptions ConsumerOptionsOf<TKey, TValue>(KafkaConsumer<TKey, TValue> consumer);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = InterceptorsGetter)]
    private static extern IReadOnlyList<object>? InterceptorsOf(ConsumerOptions options);

    /// <summary>Reads the options of a built admin client.</summary>
    /// <param name="client">The client a builder built.</param>
    /// <param name="options">What it was built with, when it could be read.</param>
    /// <returns>Whether the options could be read: <see langword="false" /> when Dekaf's private shape is not the one this build reads.</returns>
    public static bool TryReadAdmin(object? client, [NotNullWhen(true)] out AdminClientOptions? options)
    {
        options = null;

        try
        {
            if (client is AdminClient admin)
            {
                options = AdminOptionsOf(admin);
            }
        }
        catch (Exception)
        {
            // MissingFieldException, a type that changed, a field that is no longer there: "cannot read" is a value.
            options = null;
        }

        return options is not null;
    }

    /// <summary>Reads the options of a built consumer, and its interceptors.</summary>
    /// <param name="consumer">The consumer a builder built.</param>
    /// <param name="view">What it was built with, when it could be read.</param>
    /// <returns>Whether the options could be read.</returns>
    public static bool TryReadConsumer(IKafkaConsumer<string, byte[]>? consumer, [NotNullWhen(true)] out DekafConsumerView? view)
    {
        view = null;

        try
        {
            if (consumer is KafkaConsumer<string, byte[]> built)
            {
                ConsumerOptions options = ConsumerOptionsOf(built);
                view = new DekafConsumerView(options, InterceptorsOf(options));
            }
        }
        catch (Exception)
        {
            view = null;
        }

        return view is not null;
    }
}
