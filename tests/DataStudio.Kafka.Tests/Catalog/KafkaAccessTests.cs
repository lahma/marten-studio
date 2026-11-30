using DataStudio.Kafka.Core.Catalog;
using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Tests.Catalog;

/// <summary>Decision 5.4's table and sentences: what each call needs, and what a refusal tells the visitor to grant.</summary>
public class KafkaAccessTests
{
    [Theory]
    [InlineData("Metadata", "Describe", "Topic")]
    [InlineData("DescribeTopics", "Describe", "Topic")]
    [InlineData("ListOffsets", "Describe", "Topic")]
    [InlineData("Fetch", "Read", "Topic")]
    [InlineData("DescribeConfigs", "DescribeConfigs", "Topic")]
    [InlineData("GroupOffsets", "Describe", "Group")]
    [InlineData("DescribeGroup", "Describe", "Group")]
    [InlineData("DescribeCluster", "Describe", "Cluster")]
    public void Each_call_needs_the_operation_the_table_says(string call, string operation, string resource)
    {
        (KafkaAclOperation Operation, KafkaResourceType ResourceType) needs = KafkaAccess.Needs(Enum.Parse<WireCall>(call));

        needs.Should().Be((Enum.Parse<KafkaAclOperation>(operation), Enum.Parse<KafkaResourceType>(resource)));
    }

    [Fact]
    public void Every_wire_call_has_a_row()
    {
        foreach (WireCall call in Enum.GetValues<WireCall>())
        {
            Action needs = () => KafkaAccess.Needs(call);
            needs.Should().NotThrow();
        }
    }

    [Theory]
    [InlineData("Read", "Topic", "orders.v1", "Not available: needs `READ` on topic `orders.v1`")]
    [InlineData("DescribeConfigs", "Topic", "orders.v1", "Not available: needs `DESCRIBE_CONFIGS` on topic `orders.v1`")]
    [InlineData("Describe", "Group", "orders-service", "Not available: needs `DESCRIBE` on group `orders-service`")]
    [InlineData("Describe", "Topic", "orders.v1", "Not available: needs `DESCRIBE` on topic `orders.v1`")]
    [InlineData("Describe", "Cluster", "kafka-cluster", "Not available: needs `DESCRIBE` on the cluster")]
    public void A_refusal_says_what_to_grant(string operation, string resource, string name, string expected)
    {
        WireError.NotAuthorized refusal = new(Enum.Parse<KafkaAclOperation>(operation), Enum.Parse<KafkaResourceType>(resource), name);

        KafkaAccessText.Needs(refusal).Should().Be(expected);
        KafkaAccessText.Describe(refusal).Should().Be(expected);
    }

    [Fact]
    public void Other_errors_say_what_happened()
    {
        KafkaAccessText.Describe(new WireError.AuthenticationFailed("SaslAuthenticationFailed")).Should().Contain("refused Data Studio's credentials");
        KafkaAccessText.Describe(new WireError.Unsupported("ListOffsets")).Should().Be("Not available: this broker does not support ListOffsets");
        KafkaAccessText.Describe(new WireError.NotFound(KafkaResourceType.Topic, "orders")).Should().Be("Not found: topic `orders`");
        KafkaAccessText.Describe(new WireError.Unavailable("Local_TimedOut", true)).Should().Contain("did not answer");
        KafkaAccessText.Describe(new WireError.Failed("InvalidRequest", false)).Should().Contain("InvalidRequest");
    }

    [Fact]
    public void A_deadline_on_a_tls_cluster_says_that_a_listener_without_tls_looks_like_an_unreachable_host_and_no_other_does()
    {
        // The Dekaf driver ends a call that ran into its deadline on a TLS cluster with TimedOutTls, the one case measured (SPIKE-310 Q4); the visitor reads (TimedOut) and the sentence.
        string text = KafkaAccessText.Describe(new WireError.Unavailable("TimedOutTls", true));

        text.Should().Be("Not available: the cluster did not answer (TimedOut). A host that cannot be reached and a listener that does not speak TLS look the same here: check the servers and the cluster's use.tls.");
        text.Should().NotContain("TimedOutTls", "the code is the driver's way to say it, not something the visitor reads");

        KafkaAccessText.Describe(new WireError.Unavailable("TimedOut", true)).Should().Be("Not available: the cluster did not answer (TimedOut)", "a deadline on a cluster that is not TLS has no note");
        KafkaAccessText.Describe(new WireError.Unavailable("Local_TimedOut", true)).Should().NotContain("TLS", "librdkafka's own code says what it says");
        KafkaAccessText.Describe(new WireError.Unavailable("MetadataRefreshFailed", true)).Should().Be("Not available: the cluster did not answer (MetadataRefreshFailed)");
    }
}
