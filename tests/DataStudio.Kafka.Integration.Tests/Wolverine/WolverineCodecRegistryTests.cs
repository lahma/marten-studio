using System.Reflection;

using DataStudio.Kafka.Dekaf;

using global::Dekaf.Compression;

using Wolverine.Kafka.Internals;

using DekafCompressionType = global::Dekaf.Protocol.Records.CompressionType;

namespace DataStudio.Kafka.Integration.Tests.Wolverine;

/// <summary>
/// 400-W: WolverineFx.Kafka 7.0.0-rc.5 registers the LZ4, Zstd and Snappy codecs in Dekaf's process-wide <see cref="CompressionCodecRegistry.Default" /> when it connects
/// (<c>KafkaTransport.registerCompressionCodecs</c>, JasperFx/wolverine#6099), and the Dekaf driver registers the same three when it makes its wire factory
/// (<see cref="DekafDriver.RegisterCodecs" />). Each adds a codec only where the registry has none for its type, so a Wolverine 7 host that also uses the driver has the codecs of
/// whichever ran first, whatever the order, and neither replaces a codec of the other's or of the host's. No Docker: both write a registry that is in memory.
/// </summary>
public class WolverineCodecRegistryTests
{
    private static readonly DekafCompressionType[] Codecs = [DekafCompressionType.Lz4, DekafCompressionType.Zstd, DekafCompressionType.Snappy];

    /// <summary>Wolverine's own registration, private and static: the test fails if a later Wolverine renames it, which is when this finding needs reading again.</summary>
    private static void WolverineRegisters()
    {
        MethodInfo? method = typeof(KafkaTransport).GetMethod("registerCompressionCodecs", BindingFlags.Static | BindingFlags.NonPublic);

        method.Should().NotBeNull("WolverineFx.Kafka 7.0.0-rc.5 registers its codecs in KafkaTransport.registerCompressionCodecs; a later Wolverine that moved it needs 400-W's finding read again");
        method!.Invoke(null, null);
    }

    private static Dictionary<DekafCompressionType, ICompressionCodec> Snapshot() =>
        Codecs.ToDictionary(static x => x, static x => CompressionCodecRegistry.Default.GetCodec(x));

    [Fact]
    public void Wolverines_and_the_drivers_registrations_leave_each_others_codecs_in_force_in_either_order()
    {
        CompressionCodecRegistry registry = CompressionCodecRegistry.Default;

        // Whichever ran first (here, or in another test of this process) has put the three codecs in; the registry is process-wide, so the order below is what is proved, not the starting state.
        WolverineRegisters();
        DekafDriver.RegisterCodecs(registry);
        Dictionary<DekafCompressionType, ICompressionCodec> afterBoth = Snapshot();

        foreach (DekafCompressionType type in Codecs)
        {
            registry.IsSupported(type).Should().BeTrue("{0} is read by both Wolverine's listeners and the driver's scans", type);
        }

        // The driver after Wolverine's: it replaced nothing.
        DekafDriver.RegisterCodecs(registry);
        // Wolverine's after the driver's, which is the other order: it replaced nothing either.
        WolverineRegisters();

        foreach (DekafCompressionType type in Codecs)
        {
            registry.GetCodec(type).Should().BeSameAs(afterBoth[type], "a codec already registered is left alone by Wolverine's registration and by the driver's, so the order does not matter ({0})", type);
        }
    }

    [Fact]
    public void A_codec_the_host_registered_stays_in_force_through_both_registrations()
    {
        // A host's own Zstd (its own compression level) is the one in force after Wolverine connects and after the driver makes its wire factory, in either order, because each adds only where the registry has none.
        CompressionCodecRegistry registry = CompressionCodecRegistry.Default;
        WolverineRegisters();
        ICompressionCodec before = registry.GetCodec(DekafCompressionType.Zstd);
        global::Dekaf.Compression.Zstd.ZstdCompressionCodec host = new(19);
        registry.Register(host);

        try
        {
            WolverineRegisters();
            DekafDriver.RegisterCodecs(registry);
            registry.GetCodec(DekafCompressionType.Zstd).Should().BeSameAs(host, "Wolverine's registration and then the driver's leave the host's codec in force");

            DekafDriver.RegisterCodecs(registry);
            WolverineRegisters();
            registry.GetCodec(DekafCompressionType.Zstd).Should().BeSameAs(host, "and so do the driver's and then Wolverine's");
        }
        finally
        {
            registry.Register(before);
        }
    }
}
