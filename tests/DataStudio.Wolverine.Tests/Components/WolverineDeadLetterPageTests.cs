using AngleSharp.Dom;

using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Tests.Support;

using Wolverine.Persistence.Durability;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// One dead letter (D55, the detail shape; D57) rendered in the real shell: its message type as the title with the id, one identity line, the body as the page's one main content (the shell's JSON viewer, or its size),
/// the exception, the envelope's facts and the headers at the side with a credential masked, the link back to the queue with the view the visitor came from, and one sentence for a dead letter that is malformed, missing or
/// refused, drawn alike so that a refusal does not say that the id exists.
/// </summary>
public class WolverineDeadLetterPageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Shared = "wolverinedb://postgresql/localhost/two/wolverine";

    private static (WolverineShellContext Context, FakeDeadLetters Letters) Rig(string uri = Main, MessageStoreRole role = MessageStoreRole.Main, string[]? tenants = null, bool policy = false)
    {
        IMessageStore store = FakeMessageStore.Make(uri, role, tenants ?? []);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);

        return (new WolverineShellContext(new FakeStoreParts { Main = store }, policy ? static o => o.StoreAuthorizationPolicy = "stores" : null), letters);
    }

    private static IRenderedComponent<WolverineDeadLetter> Open(WolverineShellContext context, string id, string query = "")
    {
        context.Navigate("studio/wolverine/dead-letters/message?id=" + id + query);
        IRenderedComponent<WolverineDeadLetter> page = context.Render<WolverineDeadLetter>();

        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        return page;
    }

    private static string Text(IElement element) => System.Text.RegularExpressions.Regex.Replace(element.TextContent.Trim(), @"\s+", " ");

    [Fact]
    public void A_dead_letter_is_its_message_type_and_id_as_the_title_its_identity_line_and_its_body_as_the_one_main()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(tenant: "t1", replayable: true);
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        // The head is the document detail's: the title and the id in it, the way back and the message type inside the head, and an identity line of what the dead letter is that the side does not repeat.
        Text(page.Find("h1")).Should().Be("Dead letter " + letter.Id.ToString("D"));
        page.Find("h1 .ms-detail-id").ClassList.Should().Contain("ms-mono");
        page.FindAll(".ms-db-breadcrumb").Should().BeEmpty("the way back is inside the head, not a row of its own above it");
        page.Find(".ms-page-head nav.ms-breadcrumb.ms-detail-crumb").Children.Select(Text).Should().Equal("Dead letter queue", "/", "PlaceOrder");
        page.Find(".ms-page-head nav.ms-breadcrumb a:nth-of-type(2)").GetAttribute("href").Should().Contain("wolverine/dead-letters?").And.Contain("type=Orders.PlaceOrder");
        string identity = Text(page.Find(".ms-page-identity"));
        identity.Should().Contain("Orders.PlaceOrder").And.Contain("Failed at 2026-12-01 10:00:00").And.Contain("Tenant t1").And.Contain("marked for replay");
        identity.Should().NotContain("Exception").And.NotContain("attempt");
        page.Find(".ms-page-identity .ms-detail-type").ClassList.Should().Contain("ms-mono");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector(".ms-json-view, [aria-label='Message body']").Should().NotBeNull("the body is the main content");
        page.Markup.Should().Contain("orderId");
        page.FindAll("[style]").Where(static x => x.Closest("[aria-label='Message body'], .ms-hint") is null).Should().BeEmpty("no inline style of the page's own: the shell's viewer draws its own rows");
        page.FindAll("a[download], [data-ms-download]").Should().BeEmpty("the viewer's download stays off: a data link can be neither gated nor audited");
        page.FindAll("button.ms-btn-primary").Should().BeEmpty("no primary on the page: a replay's primary is the confirming button of its dialog");
        page.Find(".ms-page-head-actions").QuerySelectorAll("button:not(.ms-about-toggle):not(.ms-hint-button)").Select(Text).Should().Equal("Replay", "Discard");
    }

    [Fact]
    public void The_exception_the_envelope_and_the_headers_are_at_the_side_and_a_credential_is_masked()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(exceptionMessage: "the whole message");
        letter.Envelope.Headers["Authorization"] = "Bearer very-secret";
        letter.Envelope.Headers["x-trace"] = "abc";
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        // The side is the document detail's metadata panel: a heading and a key and value list a section, each fact once (failed at and the tenant are the identity line's).
        page.FindAll("aside h3.ms-doc-meta-title").Select(static x => x.TextContent).Should().Equal("Exception", "Envelope", "Headers");
        string[] facts = [.. page.FindAll("aside .ms-kv-row").Select(static x => Text(x.QuerySelector(".ms-kv-key")!) + "=" + Text(x.QuerySelector(".ms-kv-value")!))];
        facts.Should().Equal(
            "Type=System.InvalidOperationException",
            "Message=the whole message",
            "Failure=Order failed",
            "Failure group=System.InvalidOperationException#1",
            "Source=orders-service",
            "Destination=local://orders/",
            "Received on=local://orders/",
            "Sent at=2026-12-01 10:00:00",
            "Correlation id=corr-1",
            "Conversation id=11111111-2222-3333-4444-555555555555",
            "Attempts=3",
            "Replays=0");
        page.Find("aside .ms-kv-row:nth-child(1) .ms-kv-value").ClassList.Should().Contain("ms-mono");
        page.FindAll("aside .ms-kv-row").Single(static x => Text(x.QuerySelector(".ms-kv-key")!) == "Sent at").QuerySelector(".ms-kv-value")!.ClassList.Should().NotContain("ms-mono", "a time is in the UI font");
        page.FindAll("aside table tbody tr").Select(static x => string.Join('|', x.QuerySelectorAll("td").Select(Text))).Should().Equal("Authorization|masked", "x-trace|abc");
        page.Markup.Should().NotContain("very-secret");
        page.FindAll("aside table").Select(static x => x.ParentElement!.ClassList).Should().OnlyContain(static x => x.Contains("ms-table-scroll"));
    }

    [Fact]
    public void The_stack_trace_is_a_block_of_the_exception_panel_in_its_own_scroll_region_folded_after_its_first_lines_and_the_raw_header_row_stays()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        string[] frames = [.. Enumerable.Range(1, 10).Select(static i => $"   at Orders.Handler.Step{i}(String a) in /src/Orders/Handler.cs:line {i}")];
        letter.Envelope.Headers["exception-stack"] = "System.InvalidOperationException: boom\r\n" + string.Join("\r\n", frames);
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        IElement exception = page.Find("aside section.ms-doc-meta-section");
        IElement block = exception.QuerySelector(".ms-wm-stack")!;
        Text(block.QuerySelector("h4")!).Should().Be("Stack trace");
        IElement region = block.QuerySelector(".ms-wm-stack-scroll")!;
        region.TagName.Should().Be("DIV");
        region.ClassList.Should().NotContain("ms-table-scroll", "a stack trace is a code block, not a data table (D25)");
        region.GetAttribute("role").Should().Be("region");
        region.GetAttribute("aria-label").Should().Be("Stack trace");
        region.GetAttribute("tabindex").Should().Be("0", "a region only a mouse can scroll is not reachable by keyboard");

        // The first six lines are drawn, one a line as written; the other five are the fold's body.
        IElement[] pre = [.. region.QuerySelectorAll("pre.ms-wm-stack-lines")];
        pre.Should().HaveCount(2);
        pre[0].TextContent.Split('\n').Should().Equal(["System.InvalidOperationException: boom", .. frames.Take(5)]);
        region.QuerySelector("details.ms-line-disclosure summary")!.TextContent.Trim().Should().Be("5 more lines");
        pre[1].TextContent.Split('\n').Should().Equal(frames.Skip(5));
        pre[1].ParentElement!.TagName.Should().Be("DETAILS");
        pre[1].ParentElement!.HasAttribute("open").Should().BeFalse("the rest is folded");

        // The raw header row is as it was.
        page.FindAll("aside table tbody tr").Select(static x => x.QuerySelector("td")!.TextContent).Should().Contain("exception-stack");
    }

    [Theory]
    [InlineData(6, false, null)]
    [InlineData(7, true, "1 more line")]
    [InlineData(8, true, "2 more lines")]
    public void A_stack_of_six_lines_has_no_fold_and_a_longer_one_counts_what_it_folds_in_the_singular_or_the_plural(int lines, bool folds, string? summary)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letter.Envelope.Headers["exception-stack"] = string.Join('\n', Enumerable.Range(1, lines).Select(static i => "   at A.B" + i + "()"));
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        page.FindAll(".ms-wm-stack details").Any().Should().Be(folds);

        if (summary is not null)
        {
            Text(page.Find(".ms-wm-stack details summary")).Should().Be(summary);
        }
    }

    [Fact]
    public void A_stack_header_of_only_whitespace_draws_no_block()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letter.Envelope.Headers["exception-stack"] = " \n  \t ";
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        page.FindAll(".ms-wm-stack").Should().BeEmpty();
    }

    [Fact]
    public void A_short_stack_trace_has_no_fold_and_a_dead_letter_with_no_stack_header_draws_no_block_and_the_stack_is_cleaned_of_an_addresss_secret()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope shortStack = FakeDeadLetters.Letter();
        shortStack.Envelope.Headers["Exception-Stack"] = "System.Exception: x\n   at A.B() reading amqp://user:hunter2@broker/q?code=abc";
        DeadLetterEnvelope none = FakeDeadLetters.Letter();
        letters.Items.AddRange([shortStack, none]);

        IRenderedComponent<WolverineDeadLetter> withStack = Open(context, shortStack.Id.ToString("D"));

        withStack.FindAll(".ms-wm-stack pre").Should().ContainSingle();
        withStack.FindAll(".ms-wm-stack details").Should().BeEmpty("a stack of a few lines has nothing to fold");
        withStack.Find(".ms-wm-stack").TextContent.Should().NotContain("hunter2").And.NotContain("code=abc");

        IRenderedComponent<WolverineDeadLetter> without = Open(context, none.Id.ToString("D"));

        without.FindAll(".ms-wm-stack").Should().BeEmpty();
    }

    [Fact]
    public void A_dead_letter_with_no_sent_time_says_not_recorded_muted_in_the_envelope_and_the_identity_line_and_never_the_first_year()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(unrecordedTime: true);
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        IElement sent = page.FindAll("aside .ms-kv-row").Single(static x => Text(x.QuerySelector(".ms-kv-key")!) == "Sent at").QuerySelector(".ms-kv-value")!;
        Text(sent).Should().Be("Not recorded");
        sent.ClassList.Should().Contain("ms-muted");
        Text(page.Find(".ms-page-identity")).Should().Contain("Failed at Not recorded");
        page.Markup.Should().NotContain("0001-01-01");
    }

    [Fact]
    public void A_dead_letter_that_predates_failure_times_says_its_failed_at_is_not_recorded_and_when_it_was_sent_muted()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(predatesFailureTimes: true);
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        Text(page.Find(".ms-page-identity")).Should().Contain("Failed at Not recorded (sent 2026-12-01 10:00:00)");
        page.Find(".ms-page-identity .ms-muted").TextContent.Should().Be("Not recorded (sent 2026-12-01 10:00:00)");
        Text(page.FindAll("aside .ms-kv-row").Single(static x => Text(x.QuerySelector(".ms-kv-key")!) == "Sent at").QuerySelector(".ms-kv-value")!).Should().Be("2026-12-01 10:00:00");
    }

    [Fact]
    public void The_optional_rows_of_the_envelope_are_each_there_once_when_the_dead_letter_has_the_value_and_in_the_sections_order()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(tenant: "t1", executionTime: new DateTimeOffset(2026, 12, 1, 11, 30, 0, TimeSpan.Zero));
        letter.Envelope.SagaId = "saga-7";
        letter.Envelope.ReplyUri = new Uri("local://replies/");
        letter.LastReplayedAt = new DateTimeOffset(2026, 12, 3, 9, 15, 0, TimeSpan.Zero);
        letter.ArchivedAt = new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        string[] envelope = [.. page.FindAll("aside section.ms-doc-meta-section")[1].QuerySelectorAll(".ms-kv-row").Select(static x => Text(x.QuerySelector(".ms-kv-key")!) + "=" + Text(x.QuerySelector(".ms-kv-value")!))];
        envelope.Should().Equal(
            "Source=orders-service",
            "Destination=local://orders/",
            "Received on=local://orders/",
            "Reply to=local://replies/",
            "Sent at=2026-12-01 10:00:00",
            "Execution time=2026-12-01 11:30:00",
            "Correlation id=corr-1",
            "Conversation id=11111111-2222-3333-4444-555555555555",
            "Saga id=saga-7",
            "Attempts=3",
            "Replays=0",
            "Last replayed=2026-12-03 09:15:00",
            "Archived=2026-12-04 08:00:00");

        // The facts of the identity line (failed at, the tenant) are not repeated in the side.
        page.FindAll("aside .ms-kv-key").Select(static x => Text(x)).Should().NotContain("Failed at").And.NotContain("Tenant");
    }

    [Theory]
    [InlineData(null, "no body is stored", "No body is stored for this dead letter.")]
    [InlineData("\u0008\u0001binary", "neither JSON nor text", "8 bytes of text/plain. The studio shows a body only when it is JSON or text.")]
    public void A_body_that_is_not_shown_is_one_line_that_is_the_main(string? body, string because, string sentence)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(body: body, contentType: body is null ? null : "text/plain");
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        Text(page.Find("[data-ms-main]")).Should().Be(sentence, because);
    }

    /// <summary>A body that is text and not JSON (#317): one line that says so, a copy of the whole text, and the text as it was written, encoded, in a labelled region the keyboard reaches.</summary>
    [Fact]
    public void A_text_body_is_drawn_encoded_with_why_it_is_not_json_and_a_copy()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        const string body = "{ \"name\": \"<img src=x onerror=alert(1)>\",\n  oops";
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(body: body, contentType: "application/json");
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        IElement region = page.Find("[data-ms-main] [role=region]");
        (region.GetAttribute("aria-label"), region.GetAttribute("tabindex")).Should().Be(("Message body", "0"));
        region.QuerySelector("pre")!.TextContent.Should().Be(body);
        page.FindAll("[data-ms-main] img").Should().BeEmpty("the text is encoded, never markup");
        Text(page.Find("[data-ms-main] .ms-line-disclosure")).Should().Be("48 bytes of application/json, shown as text: it could not be read as JSON (LineNumber: 1 | BytePositionInLine: 2).");
        page.FindComponent<DataStudio.Components.Shared.CopyButton>().Instance.Value.Should().Be(body);
        page.Find("[data-ms-main] .ms-copy-button").GetAttribute("aria-label").Should().Be("Copy message body");
    }

    [Fact]
    public void A_body_over_a_mebibyte_is_not_drawn_and_says_its_size()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(body: new string('1', (1024 * 1024) + 1));
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        Text(page.Find("[data-ms-main]")).Should().Be("The body is 1,048,577 bytes, too large to show here.");
        page.Markup.Length.Should().BeLessThan(200_000, "the body is not in the page");
    }

    [Fact]
    public void A_malformed_a_missing_and_a_refused_id_are_one_sentence_in_the_same_markup()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        using WolverineShellContext owner = context;
        DeadLetterEnvelope theirs = FakeDeadLetters.Letter(tenant: "t2");
        letters.Items.Add(theirs);
        context.Authorization.Allow(static resource => resource.TenantId == "t1");
        string query = "&mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t1";

        string refused = Open(context, theirs.Id.ToString("D"), query).Markup;
        string missing = Open(context, Guid.NewGuid().ToString("D"), query).Markup;
        string malformed = Open(context, "x", query).Markup;

        refused.Should().Contain("That dead letter was not found.");
        Normalize(refused, theirs.Id.ToString("D")).Should().Be(Normalize(missing, null));
        Normalize(malformed, null).Should().Be(Normalize(missing, null));
        refused.Should().NotContain("PlaceOrder").And.NotContain("t2");
    }

    private static string Normalize(string markup, string? id) =>
        System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(markup, @"<!--[^>]*-->", string.Empty), @"id=[0-9a-fx-]+|[0-9a-f]{8}-[0-9a-f-]{27}", "ID").Replace(id ?? "\u0001", "ID", StringComparison.Ordinal);

    [Fact]
    public void A_tenant_only_visitor_opens_a_dead_letter_of_its_own_tenant_by_id_and_not_one_of_another()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig(Shared, MessageStoreRole.Tenant, ["t1", "t2"], policy: true);
        using WolverineShellContext owner = context;
        DeadLetterEnvelope mine = FakeDeadLetters.Letter(tenant: "t1", messageType: "Mine.Message");
        DeadLetterEnvelope theirs = FakeDeadLetters.Letter(tenant: "t2", messageType: "Their.Message");
        letters.Items.AddRange([mine, theirs]);
        context.Authorization.Allow(static resource => resource.TenantId == "t1");
        string query = "&mstore=" + Uri.EscapeDataString(Shared) + "&mtenant=t1";

        Open(context, mine.Id.ToString("D"), query).Find("nav.ms-breadcrumb").TextContent.Should().Contain("Message");
        Open(context, theirs.Id.ToString("D"), query).Markup.Should().NotContain("Their");
    }

    [Fact]
    public void The_link_back_to_the_queue_keeps_the_view_the_visitor_came_from()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"), "&type=Orders.PlaceOrder&replayable=no&page=2&group=type");

        string href = page.Find("nav a").GetAttribute("href")!;
        href.Should().Contain("wolverine/dead-letters").And.Contain("type=Orders.PlaceOrder").And.Contain("replayable=no").And.Contain("page=2").And.Contain("group=type").And.NotContain("id=");
    }

    [Fact]
    public void A_store_that_cannot_be_read_is_one_main_that_says_so_and_does_not_say_the_dead_letter_is_missing()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        letters.Before = () => Task.FromException(new FakeDbException("42501"));

        IRenderedComponent<WolverineDeadLetter> page = Open(context, Guid.NewGuid().ToString("D"));

        Text(page.Find("[data-ms-main]")).Should().Contain("Could not read this dead letter.").And.NotContain("not found");
    }

    [Fact]
    public void A_page_that_has_not_read_yet_shows_the_loading_line_and_no_main()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        TaskCompletionSource never = new();
        letters.Before = () => never.Task;
        context.Navigate("studio/wolverine/dead-letters/message?id=" + Guid.NewGuid().ToString("D"));

        IRenderedComponent<WolverineDeadLetter> page = context.Render<WolverineDeadLetter>();

        Polling.Until(() => letters.Lookups.Count == 1, "the page to look the dead letter up");
        page.FindAll("[data-ms-main]").Should().BeEmpty();

        never.SetResult();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
    }

    [Fact]
    public async Task The_raw_view_of_the_body_says_wolverine_serialized_it_and_never_the_jsonb_note()
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter();
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));
        await page.FindAll("button").Single(static x => x.TextContent.Trim() == "Raw").ClickAsync();

        page.WaitForAssertion(() => page.Find(".ms-json-footnote").TextContent.Trim().Should().Be("The message body as Wolverine serialized it, re-indented for reading."));
        page.Markup.Should().NotContain("jsonb");
    }
}
