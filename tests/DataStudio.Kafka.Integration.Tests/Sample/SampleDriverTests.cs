using DataStudio.Sample.Kafka.Kafka;

using Microsoft.Extensions.Configuration;

namespace DataStudio.Kafka.Integration.Tests.Sample;

/// <summary>
/// The sample's <c>DataStudioKafkaSample:Driver</c> setting, without Docker: which driver <see cref="SampleKafkaRegistration.Configure" /> registers, and the refusal
/// of a value that is neither. These start no container and read no broker.
/// </summary>
public class SampleDriverTests
{
    private static string DriverOf(string? setting)
    {
        KafkaOptions options = new();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(setting is null ? [] : [new KeyValuePair<string, string?>(SampleKafkaRegistration.DriverSetting, setting)])
            .Build();

        SampleKafkaRegistration.Configure(options, "localhost:9092", configuration);

        options.Driver.Should().NotBeNull();
        return options.Driver!.Name;
    }

    [Theory]
    [InlineData("dekaf", "Dekaf")]
    [InlineData("DEKAF", "Dekaf")]
    [InlineData("confluent", "Confluent.Kafka")]
    [InlineData("Confluent", "Confluent.Kafka")]
    [InlineData(null, "Confluent.Kafka")]
    public void The_setting_picks_the_driver(string? setting, string driver) => DriverOf(setting).Should().Be(driver);

    [Fact]
    public void No_configuration_keeps_the_Confluent_driver()
    {
        KafkaOptions options = new();

        SampleKafkaRegistration.Configure(options, "localhost:9092");

        options.Driver!.Name.Should().Be("Confluent.Kafka");
    }

    [Fact]
    public void The_Dekaf_cluster_is_the_same_cluster()
    {
        KafkaOptions options = new();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(SampleKafkaRegistration.DriverSetting, "dekaf")])
            .Build();

        SampleKafkaRegistration.Configure(options, "localhost:9092", configuration);

        options.Clusters.Should().ContainSingle(static x => x.Key == SampleKafkaRegistration.ClusterKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("confluent")]
    [InlineData("DeKaf")]
    public void A_known_value_is_not_refused(string? value) => SampleKafkaRegistration.RefuseDriver(value).Should().BeNull();

    [Theory]
    [InlineData("librdkafka")]
    [InlineData("dekaf2")]
    public void An_unknown_value_is_refused_with_a_sentence_that_names_the_setting_and_both_values(string value)
    {
        string? refusal = SampleKafkaRegistration.RefuseDriver(value);

        refusal.Should().NotBeNull()
            .And.Contain(SampleKafkaRegistration.DriverSetting)
            .And.Contain("confluent")
            .And.Contain("dekaf")
            .And.Contain(value);
    }
}
