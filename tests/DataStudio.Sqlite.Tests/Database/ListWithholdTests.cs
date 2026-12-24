using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using DataStudio.Database.Services;
using DataStudio.Database.Services.Database;
using DataStudio.Database.Services.Settings;
using DataStudio.Sqlite.Services.Database;
using DataStudio.Sqlite.Services.Sqlite;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Database;

/// <summary>
/// The Rows list's withhold decision, through the kit's row service over a real file (REVIEW-2D, REVIEW-2E F8): a relation the catalog cannot size is sized by a bounded probe, and the probe
/// runs inside the one guarded call that reads the page - never a call of its own - and only when nothing else decides: not with an estimate, not with a filter an index serves, not for a
/// view, not for "Run anyway".
/// </summary>
public sealed class ListWithholdTests : IDisposable
{
    private const int Threshold = 5;

    private readonly TempFolder folder = new();
    private readonly string path;
    private readonly ServiceProvider host;

    public ListWithholdTests()
    {
        path = TestDatabase.Create(folder);

        using (SqliteConnection connection = new(TestDatabase.HostString(path)))
        {
            connection.Open();
            TestDatabase.Execute(connection, "CREATE TABLE unsized (id INTEGER PRIMARY KEY, a TEXT)");
            TestDatabase.Execute(connection, "CREATE TABLE small (id INTEGER PRIMARY KEY, a TEXT)");
            TestDatabase.Execute(connection, "CREATE TABLE sized (id INTEGER PRIMARY KEY, a TEXT)");
            TestDatabase.Execute(connection, "CREATE VIEW v_unsized AS SELECT id, a FROM unsized");

            for (int i = 1; i <= 50; i++)
            {
                TestDatabase.Execute(connection, "INSERT INTO unsized (a) VALUES ('row " + i + "')");
                TestDatabase.Execute(connection, "INSERT INTO sized (a) VALUES ('row " + i + "')");
            }

            TestDatabase.Execute(connection, "INSERT INTO small (a) VALUES ('one'), ('two')");

            // Only `sized` is analysed: sqlite_stat1 then has an estimate for it and for no other table.
            TestDatabase.Execute(connection, "ANALYZE sized");
        }

        RecordingRowSource? recorded = null;

        host = SqliteHost.Build(
            options =>
            {
                options.ExactCountThreshold = Threshold;
                options.Capabilities = new SqliteCapabilities { BrowseDatabase = true };
                options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)));
            },
            services => services.AddScoped<IDatabaseRowSource>(provider => recorded = new RecordingRowSource(new SqliteRowSource(provider.GetRequiredService<IDatabaseSettings>()))));

        Recorded = () => recorded!;
    }

    private Func<RecordingRowSource> Recorded { get; }

    public void Dispose()
    {
        host.Dispose();
        folder.Dispose();
    }

    private async Task<(TableRowPage Page, List<List<string>> Calls)> ListAsync(string table, string? filter, bool runAnyway = false, Exception? probeFails = null)
    {
        using IServiceScope scope = host.CreateScope();
        ITableRowService service = scope.ServiceProvider.GetRequiredService<ITableRowService>();
        ((RecordingRowSource) scope.ServiceProvider.GetRequiredService<IDatabaseRowSource>()).ProbeFails = probeFails;

        TableRowPage page = await service.ListRowsAsync(
            new StudioScope("db", "db", null),
            "main",
            table,
            new TableRowRequest { Filter = filter, RunAnyway = runAnyway },
            Xunit.TestContext.Current.CancellationToken);

        return (page, Recorded().Calls);
    }

    [Fact]
    public async Task A_relation_with_no_estimate_is_probed_on_the_call_that_reads_the_page_and_a_large_one_is_withheld_on_that_call()
    {
        (TableRowPage page, List<List<string>> calls) = await ListAsync("unsized", "a = \"row 3\"");

        page.State.Should().Be(TableRowPageState.Withheld);
        page.Reason.Should().Contain(" is a large table (more than ").And.Contain(" rows), and a filter no index serves would read every one of its rows.");
        calls.Should().HaveCount(1, "the probe is not a call of its own");
        calls[0].Should().Equal("probe");
    }

    [Fact]
    public async Task A_probe_that_fails_is_the_pages_failure_in_the_pages_own_sentence_and_nothing_else_is_refused()
    {
        (TableRowPage page, List<List<string>> calls) = await ListAsync("unsized", "a = \"row 3\"", probeFails: new SqliteException("disk I/O error", 10));

        page.State.Should().Be(TableRowPageState.Failed, "the probe is part of the page's read, so its failure is the page's");
        page.Error.Should().NotBeNull();
        page.Error!.Sentence.Should().Be(SqliteWords.ReadRefused, "SQLite's own words are withheld; the page says its own");
        page.Error.SqlState.Should().Be("SQLITE_IOERR");
        page.Refusal.Should().Be(DatabaseRefusal.None, "nothing was refused: the gate said yes and the read failed");
        page.Rows.Should().BeEmpty();
        calls.Should().ContainSingle().Which.Should().Equal("probe");
    }

    [Fact]
    public async Task A_small_relation_with_no_estimate_is_probed_and_then_read_in_the_same_call()
    {
        (TableRowPage page, List<List<string>> calls) = await ListAsync("small", "a = one");

        page.State.Should().Be(TableRowPageState.Loaded);
        page.Rows.Should().ContainSingle();
        calls.Should().HaveCount(1);
        calls[0].Should().Equal("probe", "rows");
    }

    [Fact]
    public async Task Run_anyway_reads_with_no_probe()
    {
        (TableRowPage page, List<List<string>> calls) = await ListAsync("unsized", "a = \"row 3\"", runAnyway: true);

        page.State.Should().Be(TableRowPageState.Loaded);
        calls.Should().ContainSingle().Which.Should().Equal("rows");
    }

    [Fact]
    public async Task A_filter_an_index_serves_is_never_probed()
    {
        (TableRowPage page, List<List<string>> calls) = await ListAsync("unsized", "id > 40");

        page.State.Should().Be(TableRowPageState.Loaded);
        calls.Should().ContainSingle().Which.Should().Equal("rows");
    }

    [Fact]
    public async Task A_relation_with_an_estimate_is_judged_from_it_with_no_probe_and_no_call_when_it_is_withheld()
    {
        (TableRowPage page, List<List<string>> calls) = await ListAsync("sized", "a = \"row 3\"");

        page.State.Should().Be(TableRowPageState.Withheld);
        page.Reason.Should().Contain("about 50 rows");
        calls.Should().BeEmpty("the catalog decided it: nothing was asked of the database after the grant");
    }

    [Fact]
    public async Task A_view_is_never_probed()
    {
        (TableRowPage page, List<List<string>> calls) = await ListAsync("v_unsized", "a = \"row 3\"");

        page.State.Should().Be(TableRowPageState.Loaded);
        calls.Should().ContainSingle().Which.Should().Equal("rows");
    }
}
