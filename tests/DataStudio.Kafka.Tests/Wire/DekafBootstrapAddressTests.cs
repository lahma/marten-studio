using Dekaf.Admin;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Dekaf;
using DataStudio.Kafka.Dekaf.Wire;

using DekafBuilder = Dekaf.ConsumerBuilder<string, byte[]>;
using DekafKafka = global::Dekaf.Kafka;

namespace DataStudio.Kafka.Tests.Wire;

/// <summary>
/// #146: a cluster's servers reach the Dekaf driver as the host wrote them, and Dekaf reads every entry as <c>host:port</c> (scheme and trailing slash dropped, host case kept). The driver normalizes once, with Dekaf's rule,
/// where it builds its endpoint, so every client it builds and the read-only check see the same text: a builder callback, even one that does nothing, no longer leaves a URI-form cluster unlisted as <c>OtherServers</c>, and a
/// callback that really names other servers still does. <see cref="DekafServers" /> is a port of Dekaf's internal parser, held to a Dekaf client's own report at the floor and at the latest tested Dekaf (<c>--dekaf-version latest</c>).
/// </summary>
public class DekafBootstrapAddressTests
{
    public static TheoryData<string> Addresses => new()
    {
        "plaintext://127.0.0.1:1/",
        "PLAINTEXT://Host.Example:1",
        "127.0.0.1:1/",
        "[::1]:1",
    };

    private static KafkaNeutralEndpoint Side(string servers, Delegate? callback) => new(servers, "host") { ClientCallback = callback };

    private static List<string> Validate(KafkaNeutralEndpoint consumer, KafkaNeutralEndpoint admin)
    {
        List<string> problems = [];

        new DekafDriver().Validate("Cluster 'main'", new KafkaNeutralConnection(consumer, admin), problems);
        return problems;
    }

    [Theory]
    [MemberData(nameof(Addresses))]
    public void A_consumer_callback_that_does_nothing_keeps_a_uri_form_cluster_listed(string servers) =>
        Validate(Side(servers, new Action<DekafBuilder>(static _ => { })), Side(servers, callback: null)).Should().BeEmpty();

    [Theory]
    [MemberData(nameof(Addresses))]
    public void An_admin_callback_that_does_nothing_keeps_a_uri_form_cluster_listed(string servers) =>
        Validate(Side(servers, callback: null), Side(servers, new Action<AdminClientBuilder>(static _ => { }))).Should().BeEmpty();

    [Theory]
    [InlineData("plaintext://127.0.0.1:1/", "other:1")]
    [InlineData("plaintext://127.0.0.1:1/", "plaintext://other:1/")]
    [InlineData("127.0.0.1:1", "plaintext://127.0.0.1:2/")]
    [InlineData("ς.example:1", "σ.example:1")]
    public void A_callback_that_names_other_servers_still_refuses_the_cluster(string servers, string other)
    {
        List<string> consumer = Validate(Side(servers, new Action<DekafBuilder>(b => b.WithBootstrapServers(other))), Side(servers, callback: null));
        List<string> admin = Validate(Side(servers, callback: null), Side(servers, new Action<AdminClientBuilder>(b => b.WithBootstrapServers(other))));

        consumer.Should().ContainSingle().Which.Should().Contain("other servers");
        admin.Should().ContainSingle().Which.Should().Contain("other servers");
    }

    [Fact]
    public void A_callback_that_adds_or_drops_a_scheme_changes_nothing()
    {
        // The scheme is syntax only to Dekaf: the same server written with one is the same server.
        Validate(
            Side("127.0.0.1:1", new Action<DekafBuilder>(static b => b.WithBootstrapServers("plaintext://127.0.0.1:1/"))),
            Side("plaintext://127.0.0.1:1/", new Action<AdminClientBuilder>(static b => b.WithBootstrapServers("127.0.0.1:1")))).Should().BeEmpty();
    }

    [Fact]
    public void The_host_name_is_compared_ignoring_ascii_case()
    {
        Validate(
            Side("Host.Example:1", new Action<DekafBuilder>(static b => b.WithBootstrapServers("host.example:1"))),
            Side("host.example:1", new Action<AdminClientBuilder>(static b => b.WithBootstrapServers("HOST.EXAMPLE:1")))).Should().BeEmpty();
    }

    [Fact]
    public void The_endpoint_carries_dekafs_text_and_nothing_else_of_the_connection_changes()
    {
        Action<AdminClientBuilder> callback = static _ => { };
        KafkaNeutralEndpoint side = new(" plaintext://A.example:1/ , b.example:2,,[::1]:3 ", "host", UseTls: true, KafkaSaslMechanism.Plain, "u", "p") { ClientCallback = callback };

        DekafEndpoint endpoint = DekafClientSettings.AdminProbe(side, null).Endpoint;

        endpoint.BootstrapServers.Should().Equal("A.example:1", "b.example:2", "[::1]:3");
        endpoint.ClientId.Should().Be(DekafClientSettings.ClientId("host"));
        endpoint.UseTls.Should().BeTrue();
        endpoint.Sasl.Should().Be(KafkaSaslMechanism.Plain);
        endpoint.Username.Should().Be("u");
        endpoint.Password.Should().Be("p");
        endpoint.Callback.Should().BeSameAs(callback);
    }

    [Theory]
    [InlineData("plaintext://127.0.0.1:59432/")]
    [InlineData("PLAINTEXT://Host.Example:1")]
    [InlineData("SASL_SSL://[::1]:9093/")]
    [InlineData("tcp+x.y_z://h-1.example:1//")]
    [InlineData("  host:9092  ")]
    [InlineData("127.0.0.1:1/")]
    [InlineData("[::1]:1")]
    [InlineData("[2001:DB8::1]:65535")]
    [InlineData("a:1,plaintext://B:2/,[::1]:3")]
    public async Task The_normalization_equals_what_a_built_dekaf_admin_client_reports(string servers)
    {
        string[] entries = [.. servers.Split(',')];

        await using IAdminClient client = DekafKafka.CreateAdminClient().WithBootstrapServers(entries).Build();

        client.Should().BeAssignableTo<IAdminClientConfigurationInfo>().Which.BootstrapServers
            .Should().Equal(DekafServers.NormalizeList(servers), "Dekaf's rule is internal, so a test holds the port to a built client's own report");
    }

    [Theory]
    [InlineData("host")]
    [InlineData("host:0")]
    [InlineData("host:65536")]
    [InlineData("host:+1")]
    [InlineData("://host:1")]
    [InlineData("1scheme://host:1")]
    [InlineData("sch eme://host:1")]
    [InlineData("::1:1")]
    [InlineData("[::1]")]
    [InlineData("[1.2.3.4]:1")]
    [InlineData("a:b:1")]
    [InlineData("ho st:1")]
    public void An_entry_the_rule_cannot_read_is_kept_as_written_and_dekafs_builder_refuses_it(string entry)
    {
        DekafServers.Normalize(entry).Should().Be(entry);

        Action build = () => DekafKafka.CreateAdminClient().WithBootstrapServers(entry).Build();

        build.Should().Throw<ArgumentException>("Dekaf's own builder refuses what its parser cannot read, which is the refusal the driver keeps");
    }
}
