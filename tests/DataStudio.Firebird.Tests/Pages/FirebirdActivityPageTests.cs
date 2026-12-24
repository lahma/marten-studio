using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Firebird.Components.Pages;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Pages;

/// <summary>The monitoring page over a service that answers without a server.</summary>
public class FirebirdActivityPageTests
{
    private const string Host = "Data Source=db1;Database=/data/orders.fdb;User=app;Password=apppw";

    private static readonly ActivityAccess Open = new(true, false, true, DatabaseRefusal.None, null);

    private static async Task<(FirebirdComponentContext Context, IRenderedComponent<FirebirdActivityPage> Page)> RenderAsync(Answers answers)
    {
        FirebirdComponentContext context = await new FirebirdComponentContext(
            static options =>
            {
                options.AddDataSource("orders", static _ => new CountingFirebirdDataSource(Host));
                options.Capabilities.ViewDatabaseActivity = true;
            },
            services => services.AddScoped<IFirebirdActivityService>(_ => answers)).ReadyAsync();

        IRenderedComponent<FirebirdActivityPage> page = context.Render<FirebirdActivityPage>();
        page.WaitForAssertion(() => page.Markup.Should().NotContain("Reading..."));
        page.WaitForAssertion(() => page.FindAll(".ms-fbact-gap-section, .ms-fbact-refusal, .ms-capability-disabled").Should().NotBeEmpty());

        return (context, page);
    }

    private static Answers Admitted(FirebirdActivitySnapshot snapshot) => new(
        new FirebirdActivitySummary(DatabaseRefusal.None, null, Open, snapshot.Gap, snapshot.ReadAt),
        snapshot);

    private static string Text(AngleSharp.Dom.IElement element) => string.Join(' ', element.TextContent.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>A point of the drawing: its names and its number, which are lines of their own on the page.</summary>
    private static string Point(AngleSharp.Dom.IElement item) => string.Join(' ', item.Children.Select(Text));

    [Fact]
    public async Task An_idle_database_says_nothing_holds_cleanup_back_and_that_nothing_is_open()
    {
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(ActivitySamples.Empty()));
        await using FirebirdComponentContext disposed = context;

        page.Find(".ms-page-head h1").TextContent.Trim().Should().Be("Monitoring");
        page.FindAll("[data-ms-main]").Should().ContainSingle().Which.ClassList.Should().Contain("ms-fbact-gap-section");
        Text(page.Find(".ms-fbact-waiting")).Should().Be("Cleanup of old record versions waits behind no transaction.");
        Text(page.Find(".ms-fbact-holder")).Should().Be(FirebirdWords.GapNoHolder);
        Text(page.Find(".ms-fbact-transactions")).Should().Contain(FirebirdWords.TransactionsNone);
        Text(page.Find(".ms-fbact-statements")).Should().Contain(FirebirdWords.StatementsNone);
        Text(page.Find(".ms-fbact-reads")).Should().Contain(FirebirdWords.ReadsNone);
        page.FindAll(".ms-fbact-own-only").Should().BeEmpty();
    }

    [Fact]
    public async Task A_long_transaction_is_named_as_the_holder_with_its_user_program_and_age()
    {
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(ActivitySamples.Busy()));
        await using FirebirdComponentContext disposed = context;

        // Written out: the suite runs in fi-FI, and the numbers are the invariant culture's.
        Text(page.Find(".ms-fbact-gap")).Should().Contain("1,204,118").And.Contain("1,204,331").And.Contain("1,398,020");
        Text(page.Find(".ms-fbact-waiting")).Should().Contain("waits behind 193,689 transactions.");
        Text(page.Find(".ms-fbact-holder")).Should().StartWith(
            "The oldest transaction that holds it back is 1204331 of APP_USER (nightly-export), open for 3 h 12 min, since ");
        Text(page.Find(".ms-fbact-remedy")).Should().StartWith(FirebirdWords.GapRemedy(412));
        page.Find(".ms-fbact-remedy button").GetAttribute("aria-label").Should().Be(FirebirdWords.CopyEnd(412));

        string[] rows = [.. page.FindAll(".ms-fbact-transactions tbody tr").Select(Text)];
        rows[0].Should().Contain("snapshot").And.Contain("read and write").And.Contain(FirebirdWords.CleanupHeld);
        rows[1].Should().Contain("read committed, record versions").And.Contain("read-only").And.Contain(FirebirdWords.CleanupCannotHold);
    }

    [Fact]
    public async Task The_studios_own_connections_are_marked_left_out_of_the_counts_and_offered_no_statement_to_end_them()
    {
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(ActivitySamples.Busy()));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-connections .ms-fact-line")).Should().Contain("2 connections").And.Contain("1 running something");
        page.FindAll(".ms-fbact-connections tbody tr").Should().HaveCount(4);
        page.FindAll(".ms-fbact-connections tbody tr").Count(x => Text(x).Contains("Data Studio", StringComparison.Ordinal)).Should().Be(2);

        page.FindAll(".ms-fbact-connections .ms-copy-button").Select(static x => x.GetAttribute("aria-label")).Should().Equal(
            "Copy the statement that ends connection 412",
            "Copy the statement that ends connection 413");
        page.FindAll("button").Should().NotContain(static x => x.TextContent.Contains("Kill", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_reads_link_each_table_to_its_page_with_bars_and_show_what_grew_after_a_refresh()
    {
        Answers answers = Admitted(ActivitySamples.Busy());
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(answers);
        await using FirebirdComponentContext disposed = context;

        page.FindAll(".ms-fbact-reads tbody a").Select(static x => x.TextContent).Should().Equal("ORDERS", "CUSTOMERS");
        page.Find(".ms-fbact-reads tbody a").GetAttribute("href").Should().Contain("ORDERS");
        page.FindAll(".ms-fbact-reads .ms-storage-bar")[0].GetAttribute("style").Should().Be("--ms-storage-share: 100%");
        Text(page.Find(".ms-fbact-reads thead")).Should().NotContain(FirebirdWords.ReadsSinceLast);
        ACellUnderEachHeading(page);

        answers.Snapshot = ActivitySamples.Busy() with
        {
            ReadAt = ActivitySamples.ReadAt.AddSeconds(10),
            RecordReads = 700,
            Tables = [new FirebirdTableReads("ORDERS", 460, 100), new FirebirdTableReads("CUSTOMERS", 10, 200)],
        };
        await page.Find(".ms-fbact-refresh").ClickAsync(new());

        page.WaitForAssertion(() => Text(page.Find(".ms-fbact-reads tbody tr")).Should().Contain("+60 / +0"));
        ACellUnderEachHeading(page);

        // The same snapshot again, within its life, keeps what grew.
        await page.Find(".ms-fbact-refresh").ClickAsync(new());
        page.WaitForAssertion(() => Text(page.Find(".ms-fbact-reads tbody tr")).Should().Contain("+60 / +0"));
    }

    /// <summary>A cell that is a flex box itself shares one anonymous cell with the next, and its number stands under the wrong heading.</summary>
    private static void ACellUnderEachHeading(IRenderedComponent<FirebirdActivityPage> page)
    {
        int headings = page.FindAll(".ms-fbact-reads thead th").Count;

        page.FindAll(".ms-fbact-reads tbody tr").Should().NotBeEmpty().And.AllSatisfy(row => row.Children.Length.Should().Be(headings));
        page.FindAll(".ms-fbact-reads td.ms-storage-share").Should().BeEmpty("the bar's box is inside its cell");
    }

    [Fact]
    public async Task The_pages_sentences_are_apart()
    {
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(ActivitySamples.Busy()));
        await using FirebirdComponentContext disposed = context;

        PageText.AssertSentencesApart(page.Nodes);
    }

    [Fact]
    public async Task A_login_that_sees_only_its_own_connections_says_so_and_claims_no_holder()
    {
        FirebirdActivitySnapshot own = ActivitySamples.Empty() with
        {
            SeesEveryConnection = false,
            Gap = new FirebirdTransactionGap(100, 101, 101, 5000),
        };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(own));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-own-only")).Should().Be(FirebirdWords.ActivityOwnOnly);
        Text(page.Find(".ms-fbact-holder")).Should().Be(FirebirdWords.GapHolderHidden);
        page.FindAll("[role=alert]").Should().BeEmpty("seeing less is not an error");
    }

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    public async Task What_to_do_is_said_of_a_transaction_that_has_been_open_for_a_while(int seconds, bool said)
    {
        FirebirdActivitySnapshot held = ActivitySamples.Empty() with
        {
            Gap = new FirebirdTransactionGap(10, 11, 11, 12),
            Connections = [ActivitySamples.Connection(7, "DEMO", "report-builder")],
            Transactions = [new FirebirdActivityTransaction(11, 7, true, 4, true, 11, TimeSpan.FromSeconds(seconds))],
        };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(held));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-holder")).Should().Contain("report-builder");
        page.FindAll(".ms-fbact-remedy").Should().HaveCount(said ? 1 : 0);
    }

    [Fact]
    public async Task Nothing_is_said_of_ending_a_connection_the_list_does_not_have()
    {
        FirebirdActivitySnapshot cut = ActivitySamples.Empty() with
        {
            Gap = new FirebirdTransactionGap(10, 11, 11, 12),
            Transactions = [new FirebirdActivityTransaction(11, 7, true, 4, true, 11, TimeSpan.FromHours(1))],
            MoreConnections = true,
        };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(cut));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-holder")).Should().Contain("a user the server does not name");
        page.FindAll(".ms-fbact-remedy").Should().BeEmpty("it may be the studio's own, or one that somebody needs");
    }

    [Fact]
    public async Task A_transaction_behind_a_read_of_the_studios_own_is_not_named_in_its_place()
    {
        FirebirdActivitySnapshot behind = ActivitySamples.Empty() with
        {
            Gap = new FirebirdTransactionGap(100, 200, 200, 1000),
            Connections = [ActivitySamples.Connection(7, "DEMO", "Data Studio 01", own: true), ActivitySamples.Connection(8, "APP_USER", "orders-api")],
            Transactions =
            [
                new FirebirdActivityTransaction(200, 7, true, 4, true, 200, TimeSpan.FromSeconds(75)),
                new FirebirdActivityTransaction(950, 8, true, 1, false, 200, TimeSpan.FromSeconds(70)),
            ],
        };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(behind));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-holder")).Should().Be(FirebirdWords.GapHolderStudio);
        page.FindAll(".ms-fbact-remedy, .ms-fbact-transactions tr.ms-sessions-awaited").Should().BeEmpty();
    }

    [Fact]
    public async Task A_read_of_the_studios_own_is_not_named_as_the_holder_until_it_is_older_than_any()
    {
        FirebirdActivitySnapshot Held(TimeSpan age) => ActivitySamples.Empty() with
        {
            Gap = new FirebirdTransactionGap(10, 11, 11, 12),
            Connections = [ActivitySamples.Connection(7, "DEMO", "Data Studio", own: true)],
            Transactions = [new FirebirdActivityTransaction(11, 7, true, 4, true, 11, age)],
        };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(Held(TimeSpan.Zero)));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-holder")).Should().Be(FirebirdWords.GapHolderStudio);
        page.FindAll(".ms-fbact-remedy, .ms-fbact-transactions tr.ms-sessions-awaited").Should().BeEmpty();
        Text(page.Find(".ms-fbact-connections")).Should().Contain("0 connections besides the studio's");

        // A client says what it likes of itself, and no read of the studio's is this old.
        (FirebirdComponentContext second, IRenderedComponent<FirebirdActivityPage> old) = await RenderAsync(Admitted(Held(TimeSpan.FromHours(1))));
        await using FirebirdComponentContext disposedToo = second;

        Text(old.Find(".ms-fbact-holder")).Should().StartWith("The oldest transaction that holds it back is 11 of DEMO (Data Studio), open for 1 h");
    }

    [Fact]
    public async Task A_list_that_was_cut_before_the_holder_does_not_say_that_nothing_holds_cleanup_back()
    {
        FirebirdActivitySnapshot cut = ActivitySamples.Empty() with
        {
            Gap = new FirebirdTransactionGap(2, 3, 3, 21_000),
            Connections = [ActivitySamples.Connection(7, "APP_USER", "nightly")],
            Transactions = [new FirebirdActivityTransaction(20_105, 7, false, 1, false, 20_105, TimeSpan.FromHours(2))],
            MoreTransactions = true,
        };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(cut));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-holder")).Should().Be(FirebirdWords.GapHolderCut);
    }

    [Fact]
    public async Task A_login_that_sees_only_its_own_has_no_young_transaction_of_its_own_marked_as_the_holder()
    {
        FirebirdActivitySnapshot own = ActivitySamples.Empty() with
        {
            SeesEveryConnection = false,
            Gap = new FirebirdTransactionGap(100, 101, 101, 5000),
            Connections = [ActivitySamples.Connection(5, "STUDIO_RO", "report")],
            Transactions = [new FirebirdActivityTransaction(4000, 5, false, 1, true, 101, TimeSpan.FromMinutes(1))],
        };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(own));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-holder")).Should().Be(FirebirdWords.GapHolderHidden);
        Text(page.Find(".ms-fbact-transactions tbody tr")).Should().Contain(FirebirdWords.CleanupCanHold).And.NotContain(FirebirdWords.CleanupHeld);
        page.FindAll(".ms-fbact-transactions tr.ms-sessions-awaited").Should().BeEmpty();
    }

    [Fact]
    public async Task The_numbers_are_drawn_oldest_first_equal_ones_together_after_the_sentence_that_says_what_they_mean()
    {
        FirebirdActivitySnapshot snapshot = ActivitySamples.Empty() with { Gap = new FirebirdTransactionGap(90, 300, 120, 500) };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(snapshot));
        await using FirebirdComponentContext disposed = context;

        page.FindAll(".ms-fbact-gap li").Select(Point).Should().Equal(
            "Oldest interesting 90",
            "Oldest snapshot 120",
            "Oldest active 300",
            "Next 500");
        page.FindAll(".ms-fbact-gap li.ms-fbact-gap-behind").Select(Point).Should().Equal("Oldest snapshot 120", "Oldest active 300", "Next 500");
        page.Find(".ms-fbact-gap").HasAttribute("aria-hidden").Should().BeFalse("the numbers stand nowhere else on the page");
        page.Markup.IndexOf("ms-fbact-waiting", StringComparison.Ordinal).Should().BeLessThan(page.Markup.IndexOf("<ol", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Equal_numbers_are_one_point_with_their_names()
    {
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(ActivitySamples.Busy()));
        await using FirebirdComponentContext disposed = context;

        page.FindAll(".ms-fbact-gap li").Select(Point).Should().Equal(
            "Oldest interesting 1,204,118",
            "Oldest active Oldest snapshot 1,204,331",
            "Next 1,398,020");
    }

    [Fact]
    public async Task No_connection_of_an_ordinary_login_is_said_to_be_one_it_may_end()
    {
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(ActivitySamples.Busy()));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-connections")).Should().Contain("SYSDBA and the database's owner may end any connection").And.NotContain("their own");
    }

    [Fact]
    public async Task An_open_plan_says_it_is_being_read_stays_when_its_statement_ends_and_is_closed_there()
    {
        const string Focus = "Blazor._internal.domWrapper.focus";
        Answers answers = Admitted(ActivitySamples.Busy());
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        answers.PlanGate = read.Task;
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(answers);
        await using FirebirdComponentContext disposed = context;

        Task opening = page.Find(".ms-fbact-plan-button").ClickAsync(new());

        page.WaitForAssertion(() => Text(page.Find(".ms-fbact-plan")).Should().Contain(FirebirdWords.ActivityPlanReading));
        page.Find(".ms-fbact-plan-title").GetAttribute("tabindex").Should().Be("-1");
        page.WaitForAssertion(() => context.JSInterop.Invocations[Focus].Should().ContainSingle("the focus goes to where the plan will be"));

        read.SetResult();
        await opening;
        page.WaitForAssertion(() => page.FindAll(".ms-fbact-plan .ms-query-plan-tree").Should().NotBeEmpty());
        Text(page.Find(".ms-fbact-plan")).Should().NotContain(FirebirdWords.ActivityStatementEnded);

        answers.Snapshot = ActivitySamples.Busy() with { ReadAt = ActivitySamples.ReadAt.AddSeconds(10), Statements = [] };
        await page.Find(".ms-fbact-refresh").ClickAsync(new());

        page.WaitForAssertion(() => Text(page.Find(".ms-fbact-plan")).Should().Contain(FirebirdWords.ActivityStatementEnded));
        page.FindAll(".ms-fbact-plan .ms-query-plan-tree").Should().NotBeEmpty("the plan stays readable");
        page.FindAll(".ms-fbact-plan-button").Should().BeEmpty();

        await page.Find(".ms-fbact-plan-close").ClickAsync(new());

        page.FindAll(".ms-fbact-plan").Should().BeEmpty();
        page.WaitForAssertion(() => context.JSInterop.Invocations[Focus].Should().HaveCount(2, "the statement's button is gone: the focus goes to the heading"));
    }

    [Fact]
    public async Task A_cut_list_of_statements_does_not_say_that_a_statement_it_leaves_out_has_ended()
    {
        Answers answers = Admitted(ActivitySamples.Busy());
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(answers);
        await using FirebirdComponentContext disposed = context;

        await page.Find(".ms-fbact-plan-button").ClickAsync(new());
        answers.Snapshot = ActivitySamples.Busy() with { ReadAt = ActivitySamples.ReadAt.AddSeconds(10), Statements = [], MoreStatements = true };
        await page.Find(".ms-fbact-refresh").ClickAsync(new());

        page.WaitForAssertion(() => page.FindAll(".ms-fbact-plan-button").Should().BeEmpty());
        Text(page.Find(".ms-fbact-plan")).Should().NotContain(FirebirdWords.ActivityStatementEnded);
    }

    [Fact]
    public async Task A_server_that_keeps_no_reads_of_the_whole_database_says_so()
    {
        FirebirdActivitySnapshot classic = ActivitySamples.Empty() with { KeptDatabaseWide = false, RecordReads = 0 };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(classic));
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-reads")).Should().Contain(FirebirdWords.ReadsNotKept).And.NotContain("conflict");
    }

    [Fact]
    public async Task A_server_that_does_not_say_whether_the_wire_is_encrypted_has_no_column_and_no_count_of_it()
    {
        FirebirdActivitySnapshot three = ActivitySamples.Empty() with
        {
            Connections = [ActivitySamples.Connection(5, "APP_USER", "web") with { Encrypted = null }],
        };
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(Admitted(three));
        await using FirebirdComponentContext disposed = context;

        page.FindAll(".ms-fbact-connections th").Select(Text).Should().NotContain("Encryption", "a column of nothing but \"not reported\" is in the way");
        page.FindAll(".ms-fbact-connections tbody td").Should().HaveCount(page.FindAll(".ms-fbact-connections th").Count);
        Text(page.Find(".ms-fbact-connections .ms-fact-line")).Should().NotContain(FirebirdWords.FactUnencrypted);
    }

    [Fact]
    public async Task With_the_capability_off_the_page_says_only_that()
    {
        ActivityAccess off = new(false, false, null, DatabaseRefusal.CapabilityOff, "off");
        Answers answers = new(new FirebirdActivitySummary(DatabaseRefusal.CapabilityOff, "off", off, null, null), null);
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(answers);
        await using FirebirdComponentContext disposed = context;

        page.FindAll(".ms-capability-disabled").Should().ContainSingle();
        page.FindAll(".ms-sessions-section").Should().BeEmpty();
        answers.Details.Should().Be(0);
    }

    [Fact]
    public async Task A_visitor_the_write_policy_refuses_sees_the_numbers_and_no_list_and_the_lists_are_not_asked()
    {
        ActivityAccess closed = new(true, false, false, DatabaseRefusal.WritePolicy, "Your account may not see who is using this database.");
        FirebirdActivitySnapshot busy = ActivitySamples.Busy();
        Answers answers = new(new FirebirdActivitySummary(DatabaseRefusal.None, null, closed, busy.Gap, busy.ReadAt), busy);
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(answers);
        await using FirebirdComponentContext disposed = context;

        Text(page.Find(".ms-fbact-waiting")).Should().Contain("193,689");
        Text(page.Find(".ms-fbact-refusal")).Should().Be(closed.Denial);
        page.FindAll(".ms-fbact-holder, .ms-fbact-connections, .ms-fbact-transactions").Should().BeEmpty();
        page.Markup.Should().NotContain("APP_USER").And.NotContain("nightly-export");
        answers.Details.Should().Be(0);
    }

    [Fact]
    public async Task A_statements_plan_is_read_when_it_is_opened_and_closes_again()
    {
        Answers answers = Admitted(ActivitySamples.Busy());
        (FirebirdComponentContext context, IRenderedComponent<FirebirdActivityPage> page) = await RenderAsync(answers);
        await using FirebirdComponentContext disposed = context;

        answers.Plans.Should().BeEmpty();

        await page.Find(".ms-fbact-plan-button").ClickAsync(new());
        page.WaitForAssertion(() => page.FindAll(".ms-fbact-plan .ms-query-plan-tree").Should().NotBeEmpty());
        answers.Plans.Should().Equal(77);
        Text(page.Find(".ms-fbact-plan")).Should().Contain("Full Scan");

        await page.Find(".ms-fbact-plan-button").ClickAsync(new());
        page.FindAll(".ms-fbact-plan").Should().BeEmpty();
    }

    private sealed class Answers(FirebirdActivitySummary summary, FirebirdActivitySnapshot? snapshot) : IFirebirdActivityService
    {
        public FirebirdActivitySnapshot? Snapshot { get; set; } = snapshot;

        public int Details { get; private set; }

        public List<long> Plans { get; } = [];

        /// <summary>What a plan's read waits for.</summary>
        public Task PlanGate { get; set; } = Task.CompletedTask;

        public Task<FirebirdActivitySummary> GetSummaryAsync(StudioScope scope, CancellationToken cancellationToken = default) =>
            Task.FromResult(summary);

        public Task<FirebirdActivityDetails> GetDetailsAsync(StudioScope scope, CancellationToken cancellationToken = default)
        {
            Details++;
            return Task.FromResult(new FirebirdActivityDetails(DatabaseRefusal.None, null, Snapshot));
        }

        public async Task<FirebirdStatementPlan> GetPlanAsync(StudioScope scope, long statementId, CancellationToken cancellationToken = default)
        {
            Plans.Add(statementId);
            await PlanGate;
            return new FirebirdStatementPlan(statementId, DatabaseRefusal.None, null, "\nSelect Expression\n    -> Table \"ORDERS\" Full Scan");
        }
    }
}
