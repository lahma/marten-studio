using System.Reflection;

using Dekaf.Admin;
using Dekaf.Consumer;
using Dekaf.Metadata;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// What a test may read of a client the driver built, by reflection and in test code only. The driver itself reaches no private member of Dekaf (<c>ForbiddenDekafCallsTests</c> holds the allow-list empty): it
/// checks a built client through Dekaf's public views. A test that has to see a setting no view shows (a proxy, a timeout, the metadata refresh interval) reads Dekaf's own fields here, and fails with a sentence
/// naming the member when a Dekaf moves it.
/// </summary>
internal static class DekafBuilt
{
    private const BindingFlags NonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>The release of the Dekaf this run loaded, read as the driver does (<c>DekafDriver</c>): from <c>AssemblyInformationalVersion</c>, never from <c>AssemblyVersion</c>, which Dekaf keeps at 1.0.0.0.</summary>
    public static Version RunningDekaf { get; } =
        DataStudio.Kafka.Dekaf.DekafClientGuard.ReleaseVersion(typeof(global::Dekaf.Kafka).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
        ?? throw new InvalidOperationException("The loaded Dekaf has no release version in its AssemblyInformationalVersionAttribute.");

    /// <summary>The options an admin client was built with.</summary>
    /// <param name="client">The client a builder built.</param>
    public static AdminClientOptions AdminOptions(IAdminClient client) =>
        (AdminClientOptions) Field(typeof(AdminClient), "_options", client);

    /// <summary>The options of the metadata layer of an admin client (auto-creation and the refresh interval).</summary>
    /// <param name="client">The client a builder built.</param>
    public static MetadataOptions AdminMetadataOptions(IAdminClient client)
    {
        object manager = Field(typeof(AdminClient), "_metadataManager", client);

        return (MetadataOptions) (manager.GetType().GetProperty("Options", NonPublic)?.GetValue(manager)
            ?? throw new InvalidOperationException("Dekaf's MetadataManager has no Options: the floor moved, so read its source again."));
    }

    /// <summary>Whether the metadata layer of an admin client resolves broker names through its proxy (an internal setting of Dekaf's metadata options, set by the client from its proxy).</summary>
    /// <param name="client">The client a builder built.</param>
    public static bool ResolvesDnsThroughProxy(IAdminClient client)
    {
        MetadataOptions options = AdminMetadataOptions(client);

        return (bool) (typeof(MetadataOptions).GetProperty("ResolveDnsThroughProxy", NonPublic | BindingFlags.Public)?.GetValue(options)
            ?? throw new InvalidOperationException("Dekaf's MetadataOptions has no ResolveDnsThroughProxy: the floor moved, so read its source again."));
    }

    /// <summary>The options a consumer was built with.</summary>
    /// <param name="consumer">The consumer a builder built.</param>
    public static ConsumerOptions ConsumerOptions(IKafkaConsumer<string, byte[]> consumer) =>
        (ConsumerOptions) Field(typeof(KafkaConsumer<string, byte[]>), "_options", consumer);

    /// <summary>
    /// The exception Dekaf's consumer raises for a record batch that decompresses to more than <c>MaxDecompressedBatchBytes</c>: the <c>ConsumeException</c> Dekaf's own <c>ForRecordBatchReadFailure</c> makes from its internal
    /// <c>DecompressedBatchTooLargeException</c> (no error code, <c>SkipOffset</c> set). Both are internal, so it is made by reflection, in test code only, and fails with a sentence naming the member when a Dekaf moves it.
    /// </summary>
    /// <param name="topic">The topic.</param>
    /// <param name="partition">The partition.</param>
    /// <param name="baseOffset">The batch's first offset.</param>
    /// <param name="nextOffset">The offset after the batch's last record.</param>
    public static global::Dekaf.Errors.ConsumeException BatchTooLarge(string topic, int partition, long baseOffset, long nextOffset)
    {
        Assembly dekaf = typeof(global::Dekaf.Errors.ConsumeException).Assembly;
        Type tooLarge = dekaf.GetType("Dekaf.Compression.DecompressedBatchTooLargeException")
            ?? throw new InvalidOperationException("Dekaf has no DecompressedBatchTooLargeException: the floor moved, so read its source again.");
        object inner = Activator.CreateInstance(tooLarge, [baseOffset, nextOffset, DataStudio.Kafka.Dekaf.Wire.DekafConsumerSettings.MaxDecompressedBatchBytes, new InvalidOperationException("too large")])
            ?? throw new InvalidOperationException("Dekaf's DecompressedBatchTooLargeException was not made.");
        MethodInfo make = typeof(global::Dekaf.Errors.ConsumeException).GetMethod("ForRecordBatchReadFailure", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Dekaf's ConsumeException has no ForRecordBatchReadFailure: the floor moved, so read its source again.");

        return (global::Dekaf.Errors.ConsumeException) make.Invoke(null, [topic, partition, inner, true])!;
    }

    private static object Field(Type type, string name, object target) =>
        type.GetField(name, NonPublic)?.GetValue(target)
        ?? throw new InvalidOperationException($"Dekaf's {type.Name} has no field {name}: the floor moved, so read its source again.");
}
