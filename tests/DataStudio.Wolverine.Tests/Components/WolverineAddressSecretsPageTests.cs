using Bunit;

using DataStudio.Wolverine.Components.Pages;
using DataStudio.Wolverine.Services;
using DataStudio.Wolverine.Tests.Support;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Wolverine;
using Wolverine.Persistence.Durability;
using Wolverine.Runtime.Agents;

namespace DataStudio.Wolverine.Tests.Components;

/// <summary>
/// An address can carry a secret (a webhook's <c>?code=</c>, a <c>user:password@</c>), and Wolverine's HTTP transport makes an endpoint's address the outbound URL itself (D57): every page that draws an address draws it
/// through <see cref="WolverineDisplay.Address(string)" />, and the secret never reaches the markup. One test for each page that shows one.
/// </summary>
public class WolverineAddressSecretsPageTests
{
    private const string Main = "wolverinedb://postgresql/localhost/app/wolverine";
    private const string Secret = "abc123";
    private const string Hook = "http://hook-user:" + Secret + "@hooks.example.com:8443/in?code=" + Secret + "&sig=" + Secret + "#" + Secret;
    private const string Cleaned = "http://hooks.example.com:8443/in?code=•••&sig=•••";

    /// <summary>The same, as markup writes it.</summary>
    private const string CleanedHtml = "http://hooks.example.com:8443/in?code=•••&amp;sig=•••";

    /// <summary>A webhook whose token is a segment of the path, as Slack's is.</summary>
    private const string PathHook = "http://hooks.example.com/services/T0123ABCD/B0123ABCD/not-a-real-webhook-token";

    private const string PathHookCleaned = "http://hooks.example.com/services/T0123ABCD/B0123ABCD/•••";

    private static void NoSecret(string markup) => markup.Should().NotContain(Secret).And.NotContain("hook-user").And.NotContain("xoxbSecret");

    [Fact]
    public void The_handlers_page_draws_an_endpoints_address_its_name_and_a_sticky_endpoint_without_the_secret()
    {
        WolverineHandlersSnapshot snapshot = new(
            [FakeHandlerParts.Chain("Orders.Cancel", "Orders.CancelHandler", sticky: Hook), FakeHandlerParts.Chain("Orders.Notify", "Orders.NotifyHandler", sticky: PathHook)],
            [FakeHandlerParts.Endpoint(Hook), FakeHandlerParts.Endpoint(PathHook)],
            ["Orders.Api"]);
        using WolverineShellContext context = new(
            new FakeStoreParts { Main = FakeMessageStore.Make(Main) },
            null,
            services => services.Replace(ServiceDescriptor.Singleton<IWolverineHandlerParts>(new FakeHandlerParts(snapshot))));
        context.Navigate("studio/wolverine/handlers");

        IRenderedComponent<WolverineHandlers> page = context.Render<WolverineHandlers>();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
        page.FindAll("[data-ms-main] table.ms-table tbody td div").Select(static x => x.TextContent).Should().Contain(Cleaned, "the sticky endpoint");

        // The endpoints are folded below, in the markup though closed: the address and the name (an HTTP endpoint's name is its address too).
        page.Markup.Should().Contain("title=\"" + CleanedHtml + "\"");
        // The cell shows the address's ending, cleaned, and the whole cleaned address is its title (the table must fit at 1440 px with the Sending and Listening columns). The name repeats the address, so it has no column.
        page.FindAll("td").Count(static x => x.GetAttribute("title") == Cleaned).Should().BeGreaterThanOrEqualTo(1, "the endpoint's address");
        page.FindAll("td").Where(static x => x.GetAttribute("title") == Cleaned).Select(static x => x.TextContent).Should().OnlyContain(static x => x == WolverineDisplay.ShortAddress(Cleaned), "what the cell shows is the cleaned address cut to its ending");
        page.FindAll("[data-ms-main] table.ms-table tbody td div").Select(static x => x.TextContent).Should().Contain(PathHookCleaned, "a token in the path is masked");
        NoSecret(page.Markup);
    }

    [Fact]
    public void The_nodes_page_draws_agents_restrictions_and_records_without_the_secret()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeNodes nodes = FakeMessageStore.NodesOf(store);
        nodes.Nodes.Add(FakeNodes.Node(1, DateTimeOffset.UtcNow.AddSeconds(-10), leader: true, agents: [Hook], description: "web on " + Hook));
        nodes.Restrictions.Add(new AgentRestriction(Guid.NewGuid(), new Uri(Hook), AgentRestrictionType.Paused, 0));
        nodes.Records.Add(new NodeRecord { NodeNumber = 1, RecordType = NodeRecordType.AgentStarted, Timestamp = DateTimeOffset.UtcNow.AddMinutes(-2), Description = "Started " + Hook + " ok", AgentUri = new Uri(Hook) });
        using WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            null,
            services => services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(new WolverineDurabilitySettings(null, null, true, null, TimeSpan.FromMinutes(1), "Balanced")))));
        context.Navigate("studio/wolverine/nodes");

        IRenderedComponent<WolverineNodes> page = context.Render<WolverineNodes>();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        // Open each node's agents (a button of the page); the restrictions and the records are in the markup, folded.
        foreach (AngleSharp.Dom.IElement toggle in page.FindAll("button").Where(static x => x.TextContent.Contains("Agents (", StringComparison.Ordinal)))
        {
            toggle.Click();
        }

        page.WaitForAssertion(() => page.Markup.Should().Contain(CleanedHtml));
        page.Markup.Should().Contain("web on " + CleanedHtml).And.Contain("Started " + CleanedHtml + " ok");
        NoSecret(page.Markup);
    }

    [Fact]
    public void The_dead_letter_page_draws_received_at_source_destination_and_reply_without_the_secret()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(endpoint: Hook);
        letter.Envelope.ReplyUri = new Uri(Hook);
        letters.Items.Add(letter);
        using WolverineShellContext context = new(new FakeStoreParts { Main = store });
        context.Navigate("studio/wolverine/dead-letters/message?id=" + letter.Id.ToString("D"));

        IRenderedComponent<WolverineDeadLetter> page = context.Render<WolverineDeadLetter>();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        // A type name or an address is drawn with soft breaks (<wbr>), which add no character: the text is the cleaned address whole.
        page.FindAll(".ms-kv-value").Count(static x => x.TextContent.Contains(Cleaned, StringComparison.Ordinal)).Should().BeGreaterThanOrEqualTo(3, "received at, destination and reply to");
        NoSecret(page.Markup);
    }

    [Fact]
    public void The_dead_letter_page_draws_the_exception_message_the_failure_title_and_a_header_value_without_the_secret()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(exceptionMessage: "The outbound call to " + Hook + " and to " + PathHook + " failed with 500.");
        letter.FailureTitle = "Call to " + PathHook + " failed";
        letter.Envelope.Headers["x-callback"] = Hook;
        letter.Envelope.Headers["x-hook"] = "see " + PathHook;
        letters.Items.Add(letter);
        using WolverineShellContext context = new(new FakeStoreParts { Main = store });
        context.Navigate("studio/wolverine/dead-letters/message?id=" + letter.Id.ToString("D"));

        IRenderedComponent<WolverineDeadLetter> page = context.Render<WolverineDeadLetter>();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        string markup = page.Markup.Replace("<wbr>", string.Empty, StringComparison.Ordinal);

        markup.Should().Contain("The outbound call to " + CleanedHtml + " and to " + PathHookCleaned + " failed with 500.");
        markup.Should().Contain("Call to " + PathHookCleaned + " failed");
        page.FindAll("table.ms-table tbody tr").Select(static x => x.TextContent).Should().Contain(static x => x.Contains("x-callback", StringComparison.Ordinal) && x.Contains(Cleaned, StringComparison.Ordinal));
        NoSecret(page.Markup);
    }

    [Fact]
    public void The_dead_letters_list_draws_the_first_line_of_an_exception_message_without_the_secret_and_the_failure_group_title_too()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        DeadLetterEnvelope letter = FakeDeadLetters.Letter(exceptionMessage: "The outbound call to " + Hook + " failed with 500.");
        letter.FailureTitle = "Call to " + PathHook + " failed";
        letters.Items.Add(letter);

        foreach (string query in new[] { "", "?group=failure" })
        {
            using WolverineShellContext context = new(new FakeStoreParts { Main = store });
            context.Navigate("studio/wolverine/dead-letters" + query);

            IRenderedComponent<WolverineDeadLetters> page = context.Render<WolverineDeadLetters>();
            page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

            // A breakable name carries <wbr> hints between its words.
            page.Markup.Replace("<wbr>", string.Empty, StringComparison.Ordinal).Should().Contain(query.Length == 0 ? "The outbound call to " + CleanedHtml + " failed with 500." : "Call to " + PathHookCleaned + " failed");
            NoSecret(page.Markup);
        }
    }

    [Fact]
    public void The_dead_letters_list_draws_the_endpoint_column_and_an_endpoint_group_without_the_secret_and_links_no_group_whose_address_was_cleaned()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeDeadLetters letters = FakeMessageStore.DeadLettersOf(store);
        letters.Items.Add(FakeDeadLetters.Letter(endpoint: Hook));
        letters.Items.Add(FakeDeadLetters.Letter(endpoint: "local://orders/"));
        letters.Items.Add(FakeDeadLetters.Letter(endpoint: "rabbitmq://queue/checkout-orders-queue"));

        foreach (string query in new[] { "", "?group=endpoint" })
        {
            using WolverineShellContext context = new(new FakeStoreParts { Main = store });
            context.Navigate("studio/wolverine/dead-letters" + query);

            IRenderedComponent<WolverineDeadLetters> page = context.Render<WolverineDeadLetters>();
            page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

            page.Markup.Should().Contain(CleanedHtml);
            NoSecret(page.Markup);

            if (query.Length > 0)
            {
                string[] links = [.. page.FindAll("table.ms-table tbody a").Select(static x => x.GetAttribute("href") ?? string.Empty)];

                links.Should().HaveCount(2, "the groups whose address is what Wolverine matches are links (a queue name is no secret, so it is unchanged), and the cleaned one is not");
                links.Should().Contain(static x => x.Contains("endpoint=local", StringComparison.Ordinal)).And.Contain(static x => x.Contains("checkout-orders-queue", StringComparison.Ordinal));
                links.Should().NotContain(static x => x.Contains("hooks.example.com", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void The_stuck_messages_page_draws_an_address_without_the_secret()
    {
        IFakeDurableStore store = FakeDurableStore.Make(Main);
        Envelope stuck = FakeDurableStore.Stuck(sentAt: DateTimeOffset.UtcNow.AddMinutes(-7));
        stuck.Destination = new Uri(Hook);
        FakeDurableStore.Of(store).Incoming.Add(stuck);
        using WolverineShellContext context = new(
            new FakeStoreParts { Main = store },
            null,
            services => services.Replace(ServiceDescriptor.Singleton<IWolverineDurabilityParts>(new FakeDurability(new WolverineDurabilitySettings(null, null, true)))));
        context.Navigate("studio/wolverine/stuck");

        IRenderedComponent<WolverineStuck> page = context.Render<WolverineStuck>();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));
        page.WaitForAssertion(() => page.Markup.Should().Contain(CleanedHtml));
        NoSecret(page.Markup);
    }

    [Fact]
    public void The_scheduled_messages_page_draws_a_destination_without_the_secret()
    {
        IMessageStore store = FakeMessageStore.Make(Main);
        FakeMessageStore.ScheduledOf(store).Items.Add(FakeScheduledMessages.Message(destination: Hook));
        FakeMessageStore.ScheduledOf(store).Items.Add(FakeScheduledMessages.Message(destination: PathHook));
        using WolverineShellContext context = new(new FakeStoreParts { Main = store });
        context.Navigate("studio/wolverine/scheduled");

        IRenderedComponent<WolverineScheduled> page = context.Render<WolverineScheduled>();
        page.WaitForAssertion(() => page.FindAll("[data-ms-main]").Should().HaveCount(1));

        page.Markup.Should().Contain(CleanedHtml).And.Contain(PathHookCleaned);
        NoSecret(page.Markup);
    }
}
