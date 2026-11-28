using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Internal;
using DataStudio.Kafka.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

using Wolverine;
using Wolverine.Kafka;
using Wolverine.Kafka.Internals;

namespace DataStudio.Kafka.Wolverine.Tests.Discovery;

/// <summary>
/// Wolverine 7 keeps the Kafka transport's configuration in Wolverine's own option types and Wolverine 6 in Confluent's, and this build reads Wolverine 7's (#103). The
/// check that tells them apart is one internal method that takes the transport <see cref="Type" />, so a type of the 6.x shape is handed to it here, and the real 7
/// transport is what the rest of the suite runs on.
/// </summary>
public class WolverineShapeTests
{
    private const string Sentence =
        "Wolverine 6.61.0 keeps its Kafka configuration in a form Data Studio 3.0.0 cannot read, so no cluster was listed.";

    [Fact]
    public void The_real_transport_has_the_shape_this_build_reads()
    {
        WolverineClusterSource.HasWolverine7Shape(typeof(KafkaTransport)).Should().BeTrue();
        WolverineClusterSource.ShapeRefusal(typeof(KafkaTransport), "7.0.0", "3.0.0").Should().BeNull();
    }

    [Fact]
    public void A_transport_of_the_Wolverine_6_shape_is_refused_with_one_note()
    {
        WolverineClusterSource.HasWolverine7Shape(typeof(Wolverine6Transport)).Should().BeFalse();

        KafkaSourceNote note = WolverineClusterSource.ShapeRefusal(typeof(Wolverine6Transport), "6.61.0", "3.0.0")!;

        note.What.Should().Be("clusters");
        note.Reason.Should().Be("this Wolverine version keeps its Kafka configuration in a form Data Studio cannot read");
        note.Text.Should().Be(Sentence);
    }

    [Theory]
    [InlineData("8.0.0")]
    [InlineData("7.4.0")]
    public void A_later_Wolverine_whose_shape_changed_gets_the_same_sentence_and_no_advice_about_Data_Studio_2(string version)
    {
        KafkaSourceNote note = WolverineClusterSource.ShapeRefusal(typeof(OneOfThreeChanged), version, "3.0.0")!;

        note.Text.Should().Be($"Wolverine {version} keeps its Kafka configuration in a form Data Studio 3.0.0 cannot read, so no cluster was listed.");
    }

    [Theory]
    [InlineData(typeof(OnlyConsumerAndProducer))]
    [InlineData(typeof(OneOfThreeChanged))]
    [InlineData(typeof(NotPublic))]
    [InlineData(typeof(NoMembers))]
    public void A_transport_missing_one_member_or_with_one_of_another_type_is_refused(Type transport)
    {
        WolverineClusterSource.HasWolverine7Shape(transport).Should().BeFalse();
        WolverineClusterSource.ShapeRefusal(transport, "6.61.0", "3.0.0").Should().NotBeNull();
    }

    [Fact]
    public void A_wolverine_on_the_real_7_host_lists_its_clusters_and_no_shape_note()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options, "kafka-1:9092");

        KafkaClusterContribution contribution = WolverineRig.Contribute(options);

        contribution.Clusters.Should().ContainSingle().Which.Connection.Consumer.BootstrapServers.Should().Be("kafka-1:9092");
        contribution.Notes.Should().NotContain(static note => note.Reason.Contains("cannot read", StringComparison.Ordinal));
    }

    [Fact]
    public void A_source_over_a_Wolverine_of_the_6_shape_lists_no_cluster_and_says_why_and_never_throws()
    {
        WolverineOptions options = WolverineRig.Options();
        WolverineRig.Default(options, "kafka-1:9092");

        ServiceCollection services = new();
        services.AddSingleton(options);

        KafkaClusterContribution contribution = new WolverineClusterSource(
                services.BuildServiceProvider(),
                WolverineSourceSettings.Take(new KafkaWolverineOptions()))
            { TransportType = typeof(Wolverine6Transport) }
            .Contribute();

        contribution.Clusters.Should().BeEmpty("nothing of the transport was read");

        KafkaSourceNote note = contribution.Notes.Should().ContainSingle().Which;

        note.What.Should().Be("clusters");
        note.Reason.Should().Be("this Wolverine version keeps its Kafka configuration in a form Data Studio cannot read");
        note.Text.Should().StartWith("Wolverine ").And.EndWith("so no cluster was listed.").And.NotContain("Data Studio 2");
    }

    [Fact]
    public void The_note_names_the_loaded_Wolverines_version_and_this_adapters_own()
    {
        string wolverine = KafkaWolverineVersionGuard.ReleaseVersion(KafkaWolverineVersionGuard.InformationalVersion(typeof(WolverineOptions).Assembly));
        string own = KafkaWolverineVersionGuard.ReleaseVersion(KafkaWolverineVersionGuard.InformationalVersion(typeof(WolverineClusterSource).Assembly));

        wolverine.Should().NotBe("?").And.NotContain("+");
        own.Should().NotBe("?").And.NotContain("+");
        WolverineClusterSource.ShapeRefusal(typeof(Wolverine6Transport), wolverine, own)!.Text
            .Should().StartWith($"Wolverine {wolverine} keeps its Kafka configuration in a form Data Studio {own} cannot read");
    }

    // The shape of Wolverine 6's transport: another client's configuration types where 7.x has its own option types (Wolverine 6's were Confluent's).
    private sealed class Wolverine6Options
    {
    }

    private sealed class Wolverine6Transport
    {
        public Wolverine6Options ConsumerConfig { get; } = new();

        public Wolverine6Options ProducerConfig { get; } = new();

        public Wolverine6Options AdminClientConfig { get; } = new();
    }

    private sealed class OnlyConsumerAndProducer
    {
        public KafkaConsumerOptions ConsumerConfig { get; } = new();

        public KafkaProducerOptions ProducerConfig { get; } = new();
    }

    private sealed class OneOfThreeChanged
    {
        public KafkaConsumerOptions ConsumerConfig { get; } = new();

        public KafkaProducerOptions ProducerConfig { get; } = new();

        public Wolverine6Options AdminClientConfig { get; } = new();
    }

    private sealed class NotPublic
    {
        internal KafkaConsumerOptions ConsumerConfig { get; } = new();

        internal KafkaProducerOptions ProducerConfig { get; } = new();

        internal KafkaAdminClientOptions AdminClientConfig { get; } = new();
    }

    private sealed class NoMembers;
}
