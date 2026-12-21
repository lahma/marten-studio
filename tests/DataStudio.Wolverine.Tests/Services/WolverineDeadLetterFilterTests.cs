using DataStudio.Wolverine.Services;

namespace DataStudio.Wolverine.Tests.Services;

/// <summary>The view of the Dead letter queue an address names: read tolerantly, written back to the same view, and bounded.</summary>
public class WolverineDeadLetterFilterTests
{
    private const string Page = "https://host/studio/wolverine/dead-letters";

    [Fact]
    public void An_address_with_no_query_is_the_unfiltered_first_page()
    {
        WolverineDeadLetterFilter view = WolverineDeadLetterFilter.FromAddress(Page);

        view.Should().Be(new WolverineDeadLetterFilter());
        view.HasFilters.Should().BeFalse();
        view.Page.Should().Be(1);
    }

    [Fact]
    public void A_view_written_to_an_address_is_read_back_whole()
    {
        WolverineDeadLetterFilter view = new()
        {
            MessageType = "Orders.A+B",
            ExceptionType = "E",
            ExceptionMessage = "a & b = c",
            Endpoint = "local://orders/",
            From = new DateTimeOffset(2026, 12, 1, 8, 30, 0, TimeSpan.Zero),
            To = new DateTimeOffset(2026, 12, 2, 8, 30, 0, TimeSpan.Zero),
            Replayable = false,
            Archived = WolverineArchived.Any,
            FailureGroup = "g/1",
            Grouping = WolverineGrouping.Endpoint,
            Page = 7,
        };

        string href = view.Href("wolverine/dead-letters", "wolverinedb://postgresql/localhost/app/wolverine", "t1");

        WolverineDeadLetterFilter.FromAddress("https://host/" + href).Should().Be(view);
        WolverineAddress.Get("https://host/" + href, WolverineAddress.StoreParameter).Should().Be("wolverinedb://postgresql/localhost/app/wolverine");
        WolverineAddress.Get("https://host/" + href, WolverineAddress.TenantParameter).Should().Be("t1");
        view.HasFilters.Should().BeTrue();
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?page=-3")]
    [InlineData("?page=x")]
    [InlineData("?page=99999999999")]
    public void A_page_that_is_not_a_page_is_the_first(string query) =>
        WolverineDeadLetterFilter.FromAddress(Page + query).Page.Should().Be(1);

    [Theory]
    [InlineData("?from=garbage")]
    [InlineData("?to=2026-13-45T99:99")]
    [InlineData("?replayable=maybe")]
    [InlineData("?archived=sometimes")]
    [InlineData("?group=nothing")]
    public void A_value_that_is_malformed_is_no_filter(string query) =>
        WolverineDeadLetterFilter.FromAddress(Page + query).Should().Be(new WolverineDeadLetterFilter());

    [Fact]
    public void A_text_over_the_bound_is_no_filter_and_a_blank_one_is_none()
    {
        WolverineDeadLetterFilter.FromAddress(Page + "?type=" + new string('x', WolverineDeadLetterFilter.MaxTextLength + 1)).MessageType.Should().BeNull();
        WolverineDeadLetterFilter.FromAddress(Page + "?type=" + new string('x', WolverineDeadLetterFilter.MaxTextLength)).MessageType.Should().HaveLength(WolverineDeadLetterFilter.MaxTextLength);
        WolverineDeadLetterFilter.FromAddress(Page + "?type=%20%20&exception=").Should().Be(new WolverineDeadLetterFilter());
    }

    [Fact]
    public void A_time_is_utc_to_the_minute_and_a_detail_link_names_the_id_and_keeps_the_view()
    {
        WolverineDeadLetterFilter.ParseTime("2026-12-01T08:30").Should().Be(new DateTimeOffset(2026, 12, 1, 8, 30, 0, TimeSpan.Zero));
        WolverineDeadLetterFilter.ParseTime("2026-12-01T08:30:15Z").Should().Be(new DateTimeOffset(2026, 12, 1, 8, 30, 15, TimeSpan.Zero));
        WolverineDeadLetterFilter.FormatTime(new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.FromHours(2))).Should().Be("2026-12-01T08:30Z", "the address is UTC with a Z, so that a link means the same instant in every zone");
        WolverineDeadLetterFilter.ParseTime("2026-12-01T08:30Z").Should().Be(new DateTimeOffset(2026, 12, 1, 8, 30, 0, TimeSpan.Zero));

        Guid id = Guid.NewGuid();
        string href = new WolverineDeadLetterFilter { MessageType = "T", Page = 3 }.DetailHref("s", null, id);

        href.Should().Contain("wolverine/dead-letters/message?").And.Contain("id=" + id.ToString("D")).And.Contain("type=T").And.Contain("page=3");
        WolverineDeadLetterFilter.FromAddress("https://host/" + href).Should().Be(new WolverineDeadLetterFilter { MessageType = "T", Page = 3 });
    }

    [Theory]
    [InlineData("Orders.PlaceOrder", "PlaceOrder")]
    [InlineData("PlaceOrder", "PlaceOrder")]
    [InlineData("Orders.Command`1[[X.Y]]", "Orders.Command`1[[X.Y]]")]
    [InlineData("Outer+Inner", "Outer+Inner")]
    [InlineData("Orders.", "Orders.")]
    [InlineData("com.example.session.reserved.v1", "reserved.v1")]
    [InlineData("com.example.session.completed.v1", "completed.v1")]
    [InlineData("com.example.session.reserved.V2", "reserved.V2")]
    [InlineData("com.example.session.reserved.v1beta1", "reserved.v1beta1")]
    [InlineData("Orders.v1", "Orders.v1")]
    [InlineData("v1", "v1")]
    [InlineData("Orders.Version1", "Version1")]
    [InlineData("Orders.v", "v")]
    [InlineData("Orders.vNext", "vNext")]
    [InlineData("Some.Namespace.LabelQueueItemsAdded[]", "LabelQueueItemsAdded[]")]
    [InlineData("Some.Namespace.LabelQueueItemsAdded[][]", "LabelQueueItemsAdded[][]")]
    [InlineData("Orders.Placed.v1[]", "Placed.v1[]")]
    [InlineData("Some.Namespace.Envelope`1[[System.Int32, System.Private.CoreLib]][]", "Some.Namespace.Envelope`1[[System.Int32, System.Private.CoreLib]][]")]
    [InlineData("Some.Namespace.Outer+Inner[]", "Some.Namespace.Outer+Inner[]")]
    [InlineData("[]", "[]")]
    [InlineData("Orders.v1-beta", "v1-beta")]
    [InlineData("com.example.Outer+reserved.v1", "com.example.Outer+reserved.v1")]
    public void A_type_is_shown_by_its_short_name_only_when_the_shape_is_plain(string name, string shown) =>
        WolverineDisplay.ShortName(name).Should().Be(shown);

    [Theory]
    [InlineData("Some.Namespace.LabelQueueItemsAdded[]", "LabelQueueItemsAdded")]
    [InlineData("Some.Namespace.LabelQueueItemsAdded[][]", "LabelQueueItemsAdded[]")]
    [InlineData("Some.Namespace.Envelope`1[[System.Int32, System.Private.CoreLib]][]", "Some.Namespace.Envelope`1[[System.Int32, System.Private.CoreLib]]")]
    [InlineData("Some.Namespace.LabelQueueItemsRemoved", null)]
    [InlineData("[]", null)]
    public void What_a_batch_handler_is_handed_is_the_array_type_with_its_last_brackets_removed(string name, string? element) =>
        WolverineDisplay.BatchElementName(name).Should().Be(element);

    [Fact]
    public void The_first_line_of_a_message_is_cut_at_a_line_break_and_at_160_characters()
    {
        WolverineDisplay.FirstLine("one\r\ntwo").Should().Be("one");
        WolverineDisplay.FirstLine("one").Should().Be("one");
        WolverineDisplay.FirstLine(new string('x', 200)).Should().HaveLength(161).And.EndWith("…");
        WolverineDisplay.FirstLine(string.Empty).Should().BeEmpty();
    }
}
