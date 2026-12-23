using Bunit;

using DataStudio.Database.Services.Health;
using DataStudio.Sqlite.Components.Pages;
using DataStudio.Sqlite.Tests.Support;

namespace DataStudio.Sqlite.Tests.Health;

/// <summary>A report no check of which ran is no all-clear: the page says that nothing could be checked.</summary>
public sealed class NothingCheckedTests
{
    private static readonly HealthAreaInfo Area = new('L', "SQLite", "sqlite.md", 0);

    private static HealthReport Report(params (HealthCheckOutcome Outcome, string? Problem)[] checks) => new()
    {
        Checks = [.. checks.Select(static (x, i) => new HealthCheckStatus($"L0{i + 1}", "t", Area, HealthCostTier.Catalog, x.Outcome, 0, null, x.Problem, null, "https://example.invalid/docs", []))],
    };

    [Fact]
    public void Nothing_was_checked_only_where_no_check_of_the_report_ran()
    {
        HealthPresentation.NothingChecked(Report()).Should().BeFalse("a report with no check has its own words");
        HealthPresentation.NothingChecked(Report((HealthCheckOutcome.Unavailable, "a"), (HealthCheckOutcome.NotApplicable, "b"))).Should().BeTrue();
        HealthPresentation.NothingChecked(Report((HealthCheckOutcome.Unavailable, "a"), (HealthCheckOutcome.Checked, null))).Should().BeFalse();
    }

    [Fact]
    public void One_reason_that_every_check_gives_is_said_in_place_of_the_list()
    {
        HealthPresentation.NothingCheckedText(Report((HealthCheckOutcome.Unavailable, "Gone."), (HealthCheckOutcome.Unavailable, "Gone.")))
            .Should().Be("No check could run in this database, so this says nothing about its health. Gone.");
        HealthPresentation.NothingCheckedText(Report((HealthCheckOutcome.Unavailable, "Gone."), (HealthCheckOutcome.Unavailable, "Locked.")))
            .Should().Be("No check could run in this database, so this says nothing about its health. The list below says why.");
    }

    [Fact]
    public async Task The_page_of_a_database_file_that_is_not_there_gives_no_all_clear()
    {
        using TempFolder folder = new();
        string path = folder.File("absent.db");

        await using SqliteComponentContext context = await new SqliteComponentContext(
            options => options.AddDataSource("db", _ => new SqliteTestDataSource(TestDatabase.HostString(path)))).ReadyAsync();

        IRenderedComponent<SqliteHealthPage> page = context.Render<SqliteHealthPage>();

        page.WaitForAssertion(() => page.Find(".ms-empty-title").TextContent.Should().Be("Nothing could be checked"), TimeSpan.FromSeconds(10));
        page.Find(".ms-empty-description").TextContent.Should().Contain("The database file does not exist yet, and looking creates nothing.");
        page.Markup.Should().NotContain("Nothing to report").And.NotContain("worth your attention");
        page.FindAll(".ms-fact .ms-fact-label").Select(static x => x.TextContent.Trim()).Should().Contain("tried").And.NotContain("checked").And.NotContain("findings");
        File.Exists(path).Should().BeFalse("reading makes no file");
    }
}
