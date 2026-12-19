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
        context.Navigate("studio/wolverine/dead-letter?id=" + id + query);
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

        Text(page.Find("h1")).Should().Be("PlaceOrder " + letter.Id.ToString("D"));
        Text(page.Find(".ms-page-identity")).Should().Contain("Failed at 2026-12-01 10:00:00").And.Contain("Exception InvalidOperationException").And.Contain("3 attempts").And.Contain("Tenant t1").And.Contain("replayable");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.QuerySelector(".ms-json-view, [aria-label='Message body']").Should().NotBeNull("the body is the main content");
        page.Markup.Should().Contain("orderId");
        page.FindAll("[style]").Where(static x => x.Closest("[aria-label='Message body'], .ms-hint") is null).Should().BeEmpty("no inline style of the page's own: the shell's viewer draws its own rows");
        page.FindAll("a[download], [data-ms-download]").Should().BeEmpty("the viewer's download stays off: a data link can be neither gated nor audited");
        page.FindAll("button.ms-btn-primary, button.ms-button-primary").Should().BeEmpty("no primary on the page: a replay's primary is the confirming button of its dialog");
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

        string side = Text(page.Find("aside"));
        side.Should().Contain("Type System.InvalidOperationException").And.Contain("Message the whole message").And.Contain("Failure Order failed").And.Contain("Failure group System.InvalidOperationException#1");
        side.Should().Contain("Source orders-service").And.Contain("Received at local://orders/").And.Contain("Correlation id corr-1").And.Contain("Conversation id 11111111-2222-3333-4444-555555555555").And.Contain("Attempts 3");
        page.FindAll("aside table tbody tr").Select(static x => string.Join('|', x.QuerySelectorAll("td").Select(Text))).Should().Equal("Authorization|masked", "x-trace|abc");
        page.Markup.Should().NotContain("very-secret");
        page.FindAll("aside table").Select(static x => x.ParentElement!.ClassList).Should().OnlyContain(static x => x.Contains("ms-table-scroll"));
    }

    [Theory]
    [InlineData(null, "no body is stored", "No body is stored for this dead letter.")]
    [InlineData("a plain body", "not JSON", "12 bytes of text/plain. The studio shows a body only when it is JSON.")]
    public void A_body_that_is_not_shown_is_one_line_that_is_the_main(string? body, string because, string sentence)
    {
        (WolverineShellContext context, FakeDeadLetters letters) = Rig();
        using WolverineShellContext owner = context;
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(body: body, contentType: body is null ? null : "text/plain");
        letters.Items.Add(letter);

        IRenderedComponent<WolverineDeadLetter> page = Open(context, letter.Id.ToString("D"));

        Text(page.Find("[data-ms-main]")).Should().Be(sentence, because);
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

        Open(context, mine.Id.ToString("D"), query).Find("h1").TextContent.Should().Contain("Message");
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
        context.Navigate("studio/wolverine/dead-letter?id=" + Guid.NewGuid().ToString("D"));

        IRenderedComponent<WolverineDeadLetter> page = context.Render<WolverineDeadLetter>();

        Polling.Until(() => letters.Lookups.Count == 1, "the page to look the dead letter up");
        page.FindAll("[data-ms-main]").Should().BeEmpty();

        never.SetResult();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
    }
}
