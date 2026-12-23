using DataStudio.Database.Services.Health;
using DataStudio.Marten.Tests.Conventions;
using DataStudio.Sqlite.Services.Health;
using DataStudio.Sqlite.Services.Sqlite;

namespace DataStudio.Sqlite.Tests.Health;

/// <summary>
/// The <c>L</c> rows of <c>docs/health/codes.md</c> are the SQLite module's checks, and each check's heading is in <c>docs/health/sqlite.md</c>. The Marten suite's
/// <c>HealthCodesTests</c> holds the rest of the table, and the order of all of it.
/// </summary>
public sealed class SqliteHealthCodesTests
{
    private static string[] Lines(params string[] path) => File.ReadAllText(RepositoryRoot.Combine(path)).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static IReadOnlyList<HealthCheckInfo> Registered() =>
        [.. new SqliteHealthRegistry(SqliteDescriptor.Instance).All.Select(static x => x.Info).OrderBy(static x => x.Code, StringComparer.Ordinal)];

    [Fact]
    public void Every_check_has_its_row_and_every_L_row_is_a_check_or_retired()
    {
        string[] rows = [.. Lines("docs", "health", "codes.md").Where(static x => x.StartsWith("| [L", StringComparison.Ordinal))];
        IReadOnlyList<HealthCheckInfo> registered = Registered();

        registered.Should().HaveCount(7, "or this compares nothing");

        foreach (HealthCheckInfo check in registered)
        {
            string row = "| [" + check.Code + "](" + check.AreaInfo.DocsFile + "#" + check.DocsAnchor + ") | " + check.Title + " | " + check.AreaInfo.Title + " | - | ";

            rows.Where(x => x.StartsWith(row, StringComparison.Ordinal)).Should().ContainSingle("the table's row for {0} starts '{1}'", check.Code, row)
                .Which.Should().MatchRegex(@"\| SQLite \| [0-9]+\.[0-9]+(\.[0-9]+)? \| - \|\z");
        }

        rows.Should().HaveCount(registered.Count, "a row with no check is one marked retired, and none is yet");
    }

    [Fact]
    public void Every_check_has_its_heading_in_the_area_file()
    {
        foreach (HealthCheckInfo check in Registered())
        {
            Lines("docs", "health", check.AreaInfo.DocsFile).Should().ContainSingle(x => x == "## " + check.Code + " " + check.Title, "the page's About link opens that anchor");
        }
    }
}
