using Bunit;

using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Components.Pages.Query;
using DataStudio.Database.Services.Query;
using DataStudio.Database.Services.Settings;
using DataStudio.Database.Services.Sources;
using DataStudio.Firebird.Tests.Support;

namespace DataStudio.Firebird.Tests.Pages;

/// <summary>
/// The kit's console panel as this module's run fills it: rows with their plan on a tab of its own, what the statement read under them, and nothing of that for a run
/// that says nothing of it. The engine answers without a server.
/// </summary>
public class FirebirdConsolePageTests
{
    private const string Host = "Data Source=db1;Database=/data/orders.fdb;User=app;Password=apppw";

    private static ConsoleOutcome Outcome(ConsoleReads? reads) =>
        new([new SqlResultColumn("ID", "INTEGER")], [[new SqlCell("1", SqlCellKind.Number, false, 1)]], false, TimeSpan.FromMilliseconds(3), [], null)
        {
            PlanTree = [new ConsolePlanNode(1, 0, "Select Expression"), new ConsolePlanNode(2, 1, "-> Table \"T\" Full Scan", ConsolePlanMark.FullScan)],
            PlanBesideRows = true,
            Reads = reads,
        };

    private static async Task<(FirebirdComponentContext Context, IRenderedComponent<SqlConsolePanel> Panel)> RanAsync(ConsoleOutcome outcome)
    {
        FirebirdComponentContext context = await new FirebirdComponentContext(
            static options =>
            {
                options.Capabilities.RunSql = true;
                options.AddDataSource("orders", static _ => new CountingFirebirdDataSource(Host));
            },
            services => services.AddSingleton<IDatabaseConsoleEngine>(new Answer(outcome))).ReadyAsync();

        IRenderedComponent<SqlConsolePanel> panel = context.Render<SqlConsolePanel>();
        panel.WaitForAssertion(() => panel.FindAll("textarea").Should().NotBeEmpty());
        await panel.Find("textarea").ChangeAsync("select id from t");
        await panel.Find(".ms-query-run").ClickAsync();
        panel.WaitForAssertion(() => panel.Find(".ms-query-status-text").TextContent.Should().Contain("1 row in "));

        return (context, panel);
    }

    [Fact]
    public async Task What_the_statement_read_is_a_line_and_a_table_under_its_rows()
    {
        ConsoleReads reads = new("This statement read: 7 page fetches.", "Records read per table", "Table", "Sequential reads", "Indexed reads",
            [new ConsoleTableReads("T", 12345, 2)]);
        (FirebirdComponentContext context, IRenderedComponent<SqlConsolePanel> panel) = await RanAsync(Outcome(reads));

        await using (context)
        {
            panel.Find(".ms-query-reads-summary").TextContent.Should().Be("This statement read: 7 page fetches.");

            // Written with the invariant culture: the suite runs in fi-FI.
            panel.FindAll(".ms-query-reads-table tbody tr > *").Select(static x => x.TextContent.Trim()).Should().Equal("T", "12,345", "2");
            panel.Markup.Should().Contain("Plan", "the rows are drawn, and the plan waits on its own tab");
        }
    }

    [Fact]
    public async Task A_run_that_says_nothing_of_its_reads_draws_nothing_of_them()
    {
        (FirebirdComponentContext context, IRenderedComponent<SqlConsolePanel> panel) = await RanAsync(Outcome(reads: null));

        await using (context)
        {
            panel.FindAll(".ms-query-reads").Should().BeEmpty();
        }
    }

    /// <summary>Firebird lets only the database's owner and SYSDBA stop a statement, so "Cancelled." alone would promise more than happened (D58).</summary>
    [Fact]
    public async Task A_cancelled_statement_says_that_the_server_may_work_on()
    {
        (FirebirdComponentContext context, IRenderedComponent<SqlConsolePanel> panel) = await RanAsync(Outcome(reads: null));

        await using (context)
        {
            QueryEditor editor = panel.FindComponent<QueryEditor>().Instance;
            context.Services.GetRequiredService<IDatabaseConsoleEngine>().Should().BeOfType<Answer>().Which.Gate = new TaskCompletionSource();

            Task running = panel.InvokeAsync(() => editor.RunAsync("select id from t"));
            panel.WaitForAssertion(() => panel.Find(".ms-query-running").Should().NotBeNull());
            await panel.InvokeAsync(() => editor.CancelAsync());
            await running;

            panel.WaitForAssertion(() => panel.Find(".ms-query-status-text").TextContent.Trim().Should().Be(
                "Cancelled. The studio asked the server to stop it. A login that is neither the database's owner nor SYSDBA may not: the server then works on, "
                + "on Firebird 4.0 and later until the time limit at most, on 3.0 possibly to the statement's end."));
        }
    }

    private sealed class Answer(ConsoleOutcome outcome) : IDatabaseConsoleEngine
    {
        /// <summary>What the next run waits for, until its token gives it up; <see langword="null" /> answers at once.</summary>
        public TaskCompletionSource? Gate { get; set; }

        public ConsoleExplainModes ExplainModes => ConsoleExplainModes.Plan;

        public bool HasNotices => false;

        public IReadOnlyList<(string Title, string Snippet, string? Alias)> Examples => [];

        public ConsoleGuardResult Check(string? statement) => new(true, string.Empty, string.Empty, "select", 0);

        public ConsoleSent Wrap(string statement, SqlExplain explain) => new(statement, 0);

        public async Task<ConsoleOutcome> RunAsync(ResolvedSource resolved, ConsoleStatement statement, ConsoleLimits limits, CancellationToken cancellationToken)
        {
            if (Gate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            return outcome;
        }

        public string? DescribeError(SqlError error, TimeSpan timeout, DatabaseText text) => null;
    }
}
