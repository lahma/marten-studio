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

    [Theory]
    [InlineData("https://hooks.slack.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token", "https://hooks.slack.com/services/T0123ABCD/B0123ABCD/•••")]
    [InlineData("https://discord.com/api/webhooks/123456789012345678/aBcDeFgHiJkLmNoPqRsTuVwXyZ0123456789aBcDeFgHiJkLmNoPqRsTuVwXyZ01", "https://discord.com/api/webhooks/•••/•••")]
    [InlineData("https://api.telegram.org/bot123456:ABC-DEF1234ghIkl/sendMessage", "https://api.telegram.org/•••/sendMessage")]
    [InlineData("http://h.example.com/app/page;jsessionid=Sess1on1d;other=x?q=1", "http://h.example.com/app/page;jsessionid=•••;other=•••?q=•••")]
    [InlineData("http://h.example.com/a/b%2Fc/d", "http://h.example.com/a/•••/d")]
    [InlineData("http://h.example.com/a/k=v/d", "http://h.example.com/a/•••/d")]
    public void A_secret_in_the_path_is_masked_whole_and_a_semicolon_parameters_value_is_masked(string address, string shown)
    {
        string text = WolverineDisplay.Address(address);

        text.Should().Be(shown);
        text.Should().NotContain("Secret").And.NotContain("aBcDeFg").And.NotContain("ABC-DEF").And.NotContain("Sess1on1d");
    }

    [Theory]
    [InlineData("http://api.example.com/api/orders", "http://api.example.com/api/orders")]
    [InlineData("http://api.example.com/api/orders/", "http://api.example.com/api/orders/")]
    [InlineData("http://api.example.com/v1/customers/42/profile", "http://api.example.com/v1/customers/42/profile")]
    [InlineData("local://datastudio.sample.wolverine.messaging.placeorder/", "local://datastudio.sample.wolverine.messaging.placeorder/")]
    [InlineData("http://api.example.com/users/me@corp", "http://api.example.com/users/me@corp")]
    public void A_short_meaningful_path_is_kept(string address, string shown) =>
        WolverineDisplay.Address(address).Should().Be(shown);

    [Theory]
    [InlineData("rabbitmq://queue/checkout-orders-queue", "rabbitmq://queue/checkout-orders-queue")]
    [InlineData("kafka://topic/checkout.confirmed.v1", "kafka://topic/checkout.confirmed.v1")]
    [InlineData("event-subscriptions://marten/main/DataStudio.Sample.OrderSummaryProjection/All", "event-subscriptions://marten/main/DataStudio.Sample.OrderSummaryProjection/All")]
    [InlineData("wolverinedb://postgresql/localhost/a_long_database_name/wolverine", "wolverinedb://postgresql/localhost/a_long_database_name/wolverine")]
    [InlineData("sqs://orders:v1/process-payments-queue", "sqs://orders:v1/process-payments-queue")]
    public void The_path_of_a_scheme_other_than_http_keeps_its_long_segments(string address, string shown) =>
        WolverineDisplay.Address(address).Should().Be(shown);

    [Theory]
    [InlineData("kafka://user:abc123@broker.example.com/topic/checkout.confirmed.v1?sasl=abc123#abc123", "kafka://broker.example.com/topic/checkout.confirmed.v1?sasl=•••")]
    [InlineData("rabbitmq://guest:abc123@host/queue/checkout-orders-queue;v=abc123?k=abc123", "rabbitmq://host/queue/checkout-orders-queue;v=•••?k=•••")]
    public void Another_scheme_is_still_cleaned_of_user_info_the_fragment_query_values_and_semicolon_parameters(string address, string shown)
    {
        string text = WolverineDisplay.Address(address);

        text.Should().Be(shown);
        text.Should().NotContain("abc123");
    }

    [Theory]
    [InlineData("hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token", "hooks.example.com/services/T0123ABCD/B0123ABCD/•••")]
    [InlineData("//hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token", "//hooks.example.com/services/T0123ABCD/B0123ABCD/•••")]
    [InlineData("HTTPS://hooks.slack.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token", "HTTPS://hooks.slack.com/services/T0123ABCD/B0123ABCD/•••")]
    public void An_http_address_in_any_case_and_one_with_no_scheme_still_mask_a_token_in_the_path(string address, string shown) =>
        WolverineDisplay.Address(address).Should().Be(shown);

    [Theory]
    [InlineData("Callbackhttps://hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token")]
    [InlineData("x-https://hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token")]
    [InlineData(" https://hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token")]
    [InlineData("git+https://hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token")]
    [InlineData("Callbackhttp://hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token")]
    public void A_scheme_that_ends_with_http_or_https_is_a_web_scheme_whatever_stands_before_it(string address)
    {
        string text = WolverineDisplay.Address(address);

        text.Should().EndWith("/services/T0123ABCD/B0123ABCD/•••").And.NotContain("xoxbSecret");
    }

    [Fact]
    public void A_web_address_glued_to_the_word_before_it_in_text_is_cleaned_too()
    {
        WolverineDisplay.AddressesIn("see.https://hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token failed").Should().NotContain("xoxbSecret");
        WolverineDisplay.AddressesIn("x-Callbackhttps://hooks.example.com/api/not-a-real-webhook-token").Should().NotContain("xoxbSecret");
    }

    [Theory]
    [InlineData("local://orders/queue-with-a-long-name-here", "local://orders/queue-with-a-long-name-here")]
    [InlineData("azureservicebus://queue/checkout-orders-queue-long", "azureservicebus://queue/checkout-orders-queue-long")]
    [InlineData("pubsub://project/checkout-orders-subscription", "pubsub://project/checkout-orders-subscription")]
    [InlineData("tcp://localhost:5000/checkout-orders-endpoint", "tcp://localhost:5000/checkout-orders-endpoint")]
    public void The_schemes_wolverine_has_keep_their_paths(string address, string shown) =>
        WolverineDisplay.Address(address).Should().Be(shown);

    [Theory]
    [InlineData("(see https://hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token) and more", "(see https://hooks.example.com/services/T0123ABCD/B0123ABCD/•••) and more")]
    [InlineData("failed at https://hooks.example.com/api/orders.", "failed at https://hooks.example.com/api/orders.")]
    [InlineData("to https://hooks.example.com/api/orders, then", "to https://hooks.example.com/api/orders, then")]
    [InlineData("https://hooks.example.com/api/not-a-real-webhook-token.", "https://hooks.example.com/api/•••.")]
    [InlineData("see https://en.example.com/wiki/Thing_(x) here", "see https://en.example.com/wiki/Thing_(x) here")]
    public void The_punctuation_that_ends_a_sentence_is_not_part_of_the_address_in_text(string text, string shown) =>
        WolverineDisplay.AddressesIn(text).Should().Be(shown);

    [Theory]
    [InlineData("rabbitmq://queue/a,https://hooks.slack.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token")]
    [InlineData("local://q;https://hooks.slack.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token")]
    [InlineData("kafka://topic/orders.v1,rabbitmq://queue/in;https://hooks.slack.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token")]
    public void Two_addresses_joined_in_text_are_one_match_and_the_second_ones_token_is_masked(string joined)
    {
        WolverineDisplay.AddressesIn(joined).Should().NotContain("not-a-real-webhook-token");
        WolverineDisplay.AddressesIn("Failed to send to " + joined + " twice.").Should().NotContain("not-a-real-webhook-token");
        WolverineDisplay.Address(joined).Should().NotContain("not-a-real-webhook-token");
    }

    [Theory]
    [InlineData("rabbitmq://queue/checkout-orders-queue")]
    [InlineData("kafka://topic/checkout.confirmed.v1")]
    [InlineData("local://datastudio.sample.wolverine.messaging.placeorder/")]
    public void A_single_address_of_a_wolverine_scheme_still_keeps_its_path_in_text(string address) =>
        WolverineDisplay.AddressesIn("Sent to " + address + " and failed").Should().Be("Sent to " + address + " and failed");

    [Fact]
    public void A_path_segment_of_sixteen_characters_is_masked_and_one_of_fifteen_is_kept()
    {
        WolverineDisplay.Address("http://h.example.com/" + new string('a', 15)).Should().EndWith("/" + new string('a', 15));
        WolverineDisplay.Address("http://h.example.com/" + new string('a', WolverineDisplay.TokenSegmentLength)).Should().EndWith("/•••");
    }

    [Fact]
    public void The_store_address_is_never_passed_through_the_rule_and_a_database_name_in_it_is_whole()
    {
        // The store's own Uri (wolverinedb://engine/server/database/schema) is shown by StoreName and never by Address.
        WolverineDisplay.StoreName("wolverinedb://postgresql/localhost/a_long_database_name/wolverine").Should().Be("a_long_database_name/wolverine");
    }

    [Fact]
    public void Text_that_holds_an_address_is_cleaned_whole_an_exception_message_a_failure_title_and_a_header_value()
    {
        const string Url = "http://u:abc123@hooks.example.com/services/T0123ABCD/B0123ABCD/abc123abc123abc123abc123?code=abc123";
        const string Cleaned = "http://hooks.example.com/services/T0123ABCD/B0123ABCD/•••?code=•••";

        WolverineDisplay.AddressesIn($"The outbound call to {Url} failed with 500.").Should().Be($"The outbound call to {Cleaned} failed with 500.");
        WolverineDisplay.AddressesIn("No http client is registered for " + Url).Should().Be("No http client is registered for " + Cleaned);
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
    [Theory]
    [InlineData("local://orders/")]
    [InlineData("local://datastudio.sample.wolve")]
    [InlineData("")]
    [InlineData("rabbitmq://queue/checkout")]
    public void An_address_of_at_most_32_characters_is_the_same_in_a_cell(string address)
    {
        address.Length.Should().BeLessThanOrEqualTo(WolverineDisplay.ShortAddressLength);
        WolverineDisplay.ShortAddress(address).Should().Be(address);
    }

    [Theory]
    [InlineData("placeorder")]
    [InlineData("notifypartner")]
    [InlineData("syncinventory")]
    public void A_long_address_keeps_its_scheme_and_its_ending_at_exactly_32_characters_so_what_tells_two_apart_is_shown(string queue)
    {
        string address = "local://datastudio.sample.wolverine.messaging." + queue + "/";

        string cell = WolverineDisplay.ShortAddress(address);

        cell.Length.Should().Be(WolverineDisplay.ShortAddressLength);
        cell.Should().StartWith("local://…").And.EndWith(queue + "/").And.Be("local://…" + address[^(WolverineDisplay.ShortAddressLength - "local://…".Length)..]);
    }

    [Fact]
    public void Different_local_queues_with_one_long_prefix_are_told_apart_by_their_cells()
    {
        string[] queues = ["placeorder", "notifypartner", "syncinventory", "remindcustomer"];

        queues.Select(static x => WolverineDisplay.ShortAddress("local://datastudio.sample.wolverine.messaging." + x + "/")).Distinct().Should().HaveCount(queues.Length);
    }

    [Fact]
    public void A_masked_value_stays_masked_in_the_cell_and_the_cell_shortens_only_what_is_cleaned()
    {
        string cleaned = WolverineDisplay.Address("http://user:pw@hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token?code=abc123");

        string cell = WolverineDisplay.ShortAddress(cleaned);

        cell.Length.Should().Be(WolverineDisplay.ShortAddressLength);
        cell.Should().NotContain("pw").And.NotContain("xoxb").And.NotContain("abc123");
        cell.Should().EndWith("?code=" + WolverineText.MaskedQueryValue);
    }

    [Fact]
    public void An_address_with_no_scheme_is_an_ellipsis_and_its_last_31_characters()
    {
        string text = "datastudio.sample.wolverine.messaging.placeorder";

        string cell = WolverineDisplay.ShortAddress(text);

        cell.Should().Be("…" + text[^31..]);
        cell.Length.Should().Be(WolverineDisplay.ShortAddressLength);
    }
}
