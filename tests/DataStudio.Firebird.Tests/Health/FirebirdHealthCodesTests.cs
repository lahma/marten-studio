using DataStudio.Database.Services.Health;
using DataStudio.Firebird.Services.Firebird;
using DataStudio.Firebird.Services.Health;
using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Firebird.Tests.Health;

/// <summary>
/// The <c>F</c> rows of <c>docs/health/codes.md</c> are the Firebird module's checks, and each check's heading is in <c>docs/health/firebird.md</c>. The Marten suite's
/// <c>HealthCodesTests</c> holds the rest of the table, and the order of all of it.
/// </summary>
public sealed class FirebirdHealthCodesTests
{
    private static string[] Lines(params string[] path) => File.ReadAllText(RepositoryRoot.Combine(path)).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static IReadOnlyList<HealthCheckInfo> Registered() =>
        [.. new FirebirdHealthRegistry(FirebirdDescriptor.Instance).All.Select(static x => x.Info).OrderBy(static x => x.Code, StringComparer.Ordinal)];

    [Fact]
    public void Every_check_has_its_row_and_every_F_row_is_a_check_or_retired()
    {
        string[] rows = [.. Lines("docs", "health", "codes.md").Where(static x => x.StartsWith("| [F", StringComparison.Ordinal))];
        IReadOnlyList<HealthCheckInfo> registered = Registered();

        registered.Select(static x => x.Code).Should().Equal(
            "F01", "F02", "F03", "F04", "F05", "F06", "F07", "F08", "F09", "F10", "F11", "F12", "F13");

        foreach (HealthCheckInfo check in registered)
        {
            string row = "| [" + check.Code + "](" + check.AreaInfo.DocsFile + "#" + check.DocsAnchor + ") | " + check.Title + " | " + check.AreaInfo.Title + " | - | ";

            rows.Where(x => x.StartsWith(row, StringComparison.Ordinal)).Should().ContainSingle("the table's row for {0} starts '{1}'", check.Code, row)
                .Which.Should().MatchRegex(@"\| Firebird \| [0-9]+\.[0-9]+(\.[0-9]+)? \| - \|\z");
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
