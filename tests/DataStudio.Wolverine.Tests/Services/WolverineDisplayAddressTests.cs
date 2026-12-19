using DataStudio.Wolverine.Services;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>
/// The one rule every address the module draws goes through (D57): no user info, the value of every query parameter masked (the names kept), no fragment, and scheme, host, port and path as they were. An address that carries
/// none of the three is returned as it is, so that it still equals what a filter compares it with.
/// </summary>
public class WolverineDisplayAddressTests
{
    [Theory]
    [InlineData("http://hooks.example.com:8443/in/orders", "http://hooks.example.com:8443/in/orders")]
    [InlineData("tcp://localhost:5000", "tcp://localhost:5000")]
    [InlineData("wolverine://leader", "wolverine://leader")]
    [InlineData("kafka://topic/orders.v1", "kafka://topic/orders.v1")]
    [InlineData("rabbitmq://queue/in", "rabbitmq://queue/in")]
    [InlineData("", "")]
    public void An_address_that_carries_nothing_is_the_same_text(string address, string shown) =>
        WolverineDisplay.Address(address).Should().Be(shown);

    [Theory]
    [InlineData("http://user:s3cret@hooks.example.com/in", "http://hooks.example.com/in")]
    [InlineData("http://user@hooks.example.com:8443/in", "http://hooks.example.com:8443/in")]
    [InlineData("http://a@b:s3cret@hooks.example.com/in", "http://hooks.example.com/in")]
    [InlineData("http://user%40corp:s3cret@hooks.example.com/in", "http://hooks.example.com/in")]
    [InlineData("amqps://guest:guest@broker.example.com:5671/vhost", "amqps://broker.example.com:5671/vhost")]
    [InlineData("http://user:s3cret@hooks.example.com", "http://hooks.example.com")]
    public void User_info_is_removed_with_its_at_sign(string address, string shown)
    {
        string text = WolverineDisplay.Address(address);

        text.Should().Be(shown);
        text.Should().NotContain("s3cret");
    }

    [Theory]
    [InlineData("http://hooks.example.com/in?code=abc123", "http://hooks.example.com/in?code=•••")]
    [InlineData("http://hooks.example.com/in?code=abc123&sig=f00&flag=", "http://hooks.example.com/in?code=•••&sig=•••&flag=")]
    [InlineData("http://hooks.example.com/in?abc123", "http://hooks.example.com/in?•••")]
    [InlineData("http://hooks.example.com/in?a=1&&b=2", "http://hooks.example.com/in?a=•••&b=•••")]
    [InlineData("http://hooks.example.com/in?next=/a?b=c", "http://hooks.example.com/in?next=•••")]
    [InlineData("http://hooks.example.com/in?", "http://hooks.example.com/in")]
    public void The_value_of_every_query_parameter_is_masked_and_its_name_kept(string address, string shown)
    {
        string text = WolverineDisplay.Address(address);

        text.Should().Be(shown);
        text.Should().NotContain("abc123").And.NotContain("f00");
    }

    [Theory]
    [InlineData("http://hooks.example.com/in#token=abc123", "http://hooks.example.com/in")]
    [InlineData("http://hooks.example.com/in?code=abc123#frag", "http://hooks.example.com/in?code=•••")]
    [InlineData("http://u:abc123@hooks.example.com/in?code=abc123#abc123", "http://hooks.example.com/in?code=•••")]
    public void The_fragment_is_never_shown(string address, string shown) =>
        WolverineDisplay.Address(address).Should().Be(shown);

    [Theory]
    [InlineData("http://hooks.example.com/@user/in", "http://hooks.example.com/@user/in")]
    [InlineData("http://hooks.example.com/users/me@corp.example", "http://hooks.example.com/users/me@corp.example")]
    public void An_at_sign_in_the_path_stays(string address, string shown) =>
        WolverineDisplay.Address(address).Should().Be(shown);

    [Theory]
    [InlineData("/hooks/in?code=abc123", "/hooks/in?code=•••")]
    [InlineData("hooks/in#abc123", "hooks/in")]
    [InlineData("//user:abc123@hooks.example.com/in", "//hooks.example.com/in")]
    [InlineData("user:abc123@hooks.example.com/in", "hooks.example.com/in")]
    [InlineData("/hooks/in", "/hooks/in")]
    public void A_relative_address_gets_the_same_rule_by_hand(string address, string shown)
    {
        string text = WolverineDisplay.Address(address);

        text.Should().Be(shown);
        text.Should().NotContain("abc123");
    }

    [Theory]
    [InlineData("ht tp://user:abc123@exa mple.com/in?code=abc123", "ht tp://exa mple.com/in?code=•••")]
    [InlineData("::::user:abc123@host?x=abc123#abc123", "host?x=•••")]
    [InlineData("not an address", "not an address")]
    [InlineData("http://user:abc123@", "http://")]
    public void A_malformed_address_is_shown_without_what_it_carried(string address, string shown)
    {
        string text = WolverineDisplay.Address(address);

        text.Should().Be(shown);
        text.Should().NotContain("abc123");
    }

    [Fact]
    public void Masking_an_address_again_changes_nothing() =>
        WolverineDisplay.Address(WolverineDisplay.Address("http://u:p@h/x?code=abc123&sig=1#f")).Should().Be(WolverineDisplay.Address("http://u:p@h/x?code=abc123&sig=1#f"));

    [Fact]
    public void Addresses_in_free_text_are_cleaned_and_the_rest_is_kept()
    {
        WolverineDisplay.AddressesIn("Starting agent http://u:abc123@h/x?code=abc123 on node 2, then wolverine://leader.")
            .Should().Be("Starting agent http://h/x?code=••• on node 2, then wolverine://leader.");

        WolverineDisplay.AddressesIn("Node started on HOST/4242").Should().Be("Node started on HOST/4242");
    }
}
