using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace DataStudio.Kafka.Tests.Conventions;

/// <summary>
/// Spec B.6.2 and D33 for librdkafka: a cluster's raw settings never leave the driver's reader. <c>DataStudio.Kafka.dll</c> never refers to
/// <c>KafkaClusterDefinition.Connection</c> or <c>DriverState</c>, or to the Confluent driver's <c>ConfluentCluster</c> (the raw configuration of a cluster) - a call, a delegate over
/// them or a ldftn - so no page, service, log line or audit entry can hold a secret value; the page reads the settings reader's view, which classifies every key. The
/// scan reads the assembly's member references (every call in IL goes through one) the way <c>PostgresVersionGuardTests</c> reads IL.
/// </summary>
public class KafkaReadsNoRawSettingsTests
{
    private static readonly string[] RawGetters = ["get_Connection", "get_DriverState"];

    [Fact]
    public void Kafka_never_refers_to_the_definitions_raw_settings()
    {
        IReadOnlyList<string> offenders = MemberReferences(typeof(KafkaOptions).Assembly.Location)
            .Where(static x => (x.Type == "DataStudio.Kafka.Core.Clusters.KafkaClusterDefinition" && RawGetters.Contains(x.Member, StringComparer.Ordinal))
                || x.Type is "DataStudio.Kafka.Confluent.ConfluentCluster" or "DataStudio.Kafka.Dekaf.Wire.DekafClientSettings")
            .Select(static x => x.Type + "::" + x.Member)
            .ToList();

        offenders.Should().BeEmpty("the raw dictionaries of a cluster's configuration are read only inside a driver, by its settings reader");
    }

    [Fact]
    public void The_scan_sees_what_it_looks_for()
    {
        // Anti-vacuity: the same scan finds the call in the test assembly, whose ClusterRegistrationTests read the cloned dictionaries on purpose.
        MemberReferences(typeof(KafkaReadsNoRawSettingsTests).Assembly.Location)
            .Should().Contain(("DataStudio.Kafka.Confluent.ConfluentCluster", "ConsumerSettings"), "the scan resolves a call on the driver's raw configuration when one is made");

        MemberReferences(typeof(KafkaOptions).Assembly.Location)
            .Should().Contain(static x => x.Type == "DataStudio.Kafka.Core.Clusters.KafkaClusterDefinition", "the Kafka module does use the definition, for its declared topics");
    }

    private static List<(string Type, string Member)> MemberReferences(string assemblyPath)
    {
        using FileStream stream = File.OpenRead(assemblyPath);
        using PEReader pe = new(stream);
        MetadataReader reader = pe.GetMetadataReader();
        List<(string Type, string Member)> result = [];

        foreach (MemberReferenceHandle handle in reader.MemberReferences)
        {
            MemberReference member = reader.GetMemberReference(handle);

            if (member.Parent.Kind == HandleKind.TypeReference)
            {
                result.Add((FullName(reader, (TypeReferenceHandle) member.Parent), reader.GetString(member.Name)));
            }
        }

        return result;
    }

    /// <summary>The full name of a referenced type, a nested one as <c>Outer+Inner</c>.</summary>
    internal static string FullName(MetadataReader reader, TypeReferenceHandle handle)
    {
        TypeReference type = reader.GetTypeReference(handle);
        string name = reader.GetString(type.Name);

        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            return FullName(reader, (TypeReferenceHandle) type.ResolutionScope) + "+" + name;
        }

        string ns = reader.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }
}
