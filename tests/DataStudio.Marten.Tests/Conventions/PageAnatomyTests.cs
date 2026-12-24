using System.Text.RegularExpressions;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Every routable page in <c>src/</c> is either listed as not yet converted to D55's page anatomy, or listed as
/// converted with the file and marker that prove its main content is marked.
/// </summary>
/// <remarks>
/// <para>
/// D55 (<c>docs/maintainers/ui.md</c>) says every page leads with its main content, marked <c>data-ms-main</c>, and
/// keeps at most one line of standing text. The pages are converted one family at a time, so this test holds the
/// state in between: a page is a <c>.razor</c> file with a line that starts with <c>@page "</c>, and it must be in
/// exactly one of <see cref="NotYetConverted" /> and <see cref="Converted" />. A new page is therefore a failure
/// until somebody lists it, and it is born converted; a deleted page is a failure until somebody removes it.
/// </para>
/// <para>
/// A converting packet moves a page from <see cref="NotYetConverted" /> to <see cref="Converted" />, naming the
/// file whose markup carries the marker (<c>data-ms-main</c>, or <c>&lt;Workbench</c> where the shell's Workbench
/// component marks the result pane), and lowers <see cref="NotYetCeiling" /> to the new count. The list only
/// shrinks: the ceiling is what stops a page being added back.
/// </para>
/// </remarks>
public class PageAnatomyTests
{
    /// <summary>
    /// The most pages that may still be unconverted. Each converting packet lowers it to the new count of
    /// <see cref="NotYetConverted" />; a new page is born converted, so it never rises.
    /// </summary>
    private const int NotYetCeiling = 0;

    /// <summary>The marker a page marks its main content with.</summary>
    private const string MainMarker = "data-ms-main";

    /// <summary>The marker of a page whose result pane the shell's Workbench component marks.</summary>
    private const string WorkbenchMarker = "<Workbench";

    private static readonly Regex RazorComment = new(@"@\*.*?\*@", RegexOptions.Compiled | RegexOptions.Singleline, TimeSpan.FromSeconds(5));
    private static readonly Regex PageDirective = new(@"^@page """, RegexOptions.Compiled | RegexOptions.Multiline, TimeSpan.FromSeconds(5));

    /// <summary>Pages not yet converted, sorted by path. A converting packet removes the pages it converts.</summary>
    private static readonly string[] NotYetConverted =
    [

    ];

    /// <summary>
    /// Pages converted, each with the file that marks its main content and the text it must hold. A converting
    /// packet adds the page here.
    /// </summary>
    private static readonly Dictionary<string, (string File, string Marker)> Converted = new(StringComparer.Ordinal)
    {
        ["src/DataStudio.Database/Components/Pages/Database/ObjectDetail.razor"] = ("src/DataStudio.Database/Components/Pages/Database/ObjectDetail.razor", "data-ms-main"),
        ["src/DataStudio.Database/Components/Pages/Database/RowDetail.razor"] = ("src/DataStudio.Database/Components/Pages/Database/RowDetail.razor", "data-ms-main"),
        ["src/DataStudio.Database/Components/Pages/QueryPage.razor"] = ("src/DataStudio.Database/Components/Pages/Query/SqlConsolePanel.razor", "<Workbench"),
        ["src/DataStudio.Kafka/Components/Pages/KafkaSearchPage.razor"] = ("src/DataStudio.Kafka/Components/Pages/KafkaSearchBody.razor", "<Workbench"),
        ["src/DataStudio.Kafka/Components/Pages/KafkaTailPage.razor"] = ("src/DataStudio.Kafka/Components/Pages/KafkaTailBody.razor", "<Workbench"),
        ["src/DataStudio.Kafka/Components/Pages/KafkaRelatedPage.razor"] = ("src/DataStudio.Kafka/Components/Pages/KafkaRelatedBody.razor", "<Workbench"),
        ["src/DataStudio.JasperFx/Components/Pages/Documents/DocumentDetail.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Documents/DocumentDetail.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Events/StreamDetail.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Events/StreamDetail.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Events/StreamStepper.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Events/StreamStepper.razor", "data-ms-main"),
        ["src/DataStudio.Postgres/Components/Pages/Query/PlanPage.razor"] = ("src/DataStudio.Postgres/Components/Pages/Query/PlanPage.razor", "<Workbench"),
        ["src/DataStudio.Kafka/Components/Pages/KafkaRecordPage.razor"] = ("src/DataStudio.Kafka/Components/Pages/KafkaRecordBody.razor", MainMarker),
        ["src/DataStudio.Kafka/Components/Pages/KafkaTopicPage.razor"] = ("src/DataStudio.Kafka/Components/Pages/KafkaTopicBody.razor", MainMarker),
        ["src/DataStudio.JasperFx/Components/Pages/Documents/Documents.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Documents/DocumentTable.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Events/EventTypes.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Events/EventTypes.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Events/Feed.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Events/Feed.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Events/Streams.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Events/Streams.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Stores.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Stores.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Tenants.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Tenants.razor", "data-ms-main"),
        ["src/DataStudio.Postgres/Components/Pages/Health/HealthPage.razor"] = ("src/DataStudio.Database/Components/Health/HealthReportView.razor", "data-ms-main"),
        ["src/DataStudio.Sqlite/Components/Pages/SqliteHealthPage.razor"] = ("src/DataStudio.Database/Components/Health/HealthReportView.razor", "data-ms-main"),
        ["src/DataStudio.Firebird/Components/Pages/Health/FirebirdHealthPage.razor"] = ("src/DataStudio.Database/Components/Health/HealthReportView.razor", "data-ms-main"),
        // The database kit's home draws no marker of its own: it draws the module's overview, which carries it. The Postgres overview is the one named here; the SQLite
        // overview (SqliteOverview.razor) carries its own and is tested by the SQLite module's anatomy tests.
        ["src/DataStudio.Database/Components/Pages/StudioHome.razor"] = ("src/DataStudio.Postgres/Components/Pages/PostgresOverview.razor", MainMarker),
        ["src/DataStudio.JasperFx/Components/Pages/Overview.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Overview.razor", MainMarker),
        ["src/DataStudio.Database/Components/Pages/Relationships/Relationships.razor"] = ("src/DataStudio.Database/Components/Pages/Relationships/Relationships.razor", "data-ms-main"),
        ["src/DataStudio.Postgres/Components/Pages/Database/ConnectionPage.razor"] = ("src/DataStudio.Postgres/Components/Pages/Database/ConnectionPage.razor", "data-ms-main"),
        ["src/DataStudio.Sqlite/Components/Pages/SqliteConnectionPage.razor"] = ("src/DataStudio.Database/Components/Shared/ConnectionStringSection.razor", "data-ms-main"),
        ["src/DataStudio.Firebird/Components/Pages/FirebirdActivityPage.razor"] = ("src/DataStudio.Firebird/Components/Pages/FirebirdActivityPage.razor", "data-ms-main"),
        ["src/DataStudio.Firebird/Components/Pages/FirebirdConnectionPage.razor"] = ("src/DataStudio.Database/Components/Shared/ConnectionStringSection.razor", "data-ms-main"),
        ["src/DataStudio.Firebird/Components/Pages/FirebirdStoragePage.razor"] = ("src/DataStudio.Firebird/Components/Pages/FirebirdStoragePage.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Projections/ParkedIdentities.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Projections/ParkedIdentities.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Projections/Projections.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Projections/Projections.razor", "data-ms-main"),
        ["src/DataStudio.Database/Components/Pages/Database/DatabaseObjects.razor"] = ("src/DataStudio.Database/Components/Pages/Database/DatabaseObjects.razor", "data-ms-main"),
        ["src/DataStudio.Kafka/Components/Pages/KafkaHome.razor"] = ("src/DataStudio.Kafka/Components/Pages/KafkaTopicsBody.razor", "data-ms-main"),
        ["src/DataStudio/Components/Pages/Activity.razor"] = ("src/DataStudio/Components/Pages/Activity.razor", "data-ms-main"),
        ["src/DataStudio.Postgres/Components/Pages/Statements/Statements.razor"] = ("src/DataStudio.Postgres/Components/Pages/Statements/Statements.razor", "data-ms-main"),
        ["src/DataStudio.Postgres/Components/Pages/Server/Server.razor"] = ("src/DataStudio.Postgres/Components/Pages/Server/Server.razor", "data-ms-main"),
        ["src/DataStudio.Postgres/Components/Pages/Replication/Replication.razor"] = ("src/DataStudio.Postgres/Components/Pages/Replication/Replication.razor", "data-ms-main"),
        ["src/DataStudio.Postgres/Components/Pages/Database/Sessions.razor"] = ("src/DataStudio.Postgres/Components/Pages/Database/Sessions.razor", "data-ms-main"),
        ["src/DataStudio.Postgres/Components/Pages/Maintenance/Maintenance.razor"] = ("src/DataStudio.Postgres/Components/Pages/Maintenance/Maintenance.razor", "data-ms-main"),
        ["src/DataStudio.Postgres/Components/Pages/Storage/Storage.razor"] = ("src/DataStudio.Postgres/Components/Pages/Storage/Storage.razor", "data-ms-main"),
        ["src/DataStudio.Sqlite/Components/Pages/SqliteStoragePage.razor"] = ("src/DataStudio.Sqlite/Components/Pages/SqliteStoragePage.razor", "data-ms-main"),
        ["src/DataStudio.Fisher/Components/Pages/Schema/Schema.razor"] = ("src/DataStudio.Fisher/Components/Pages/Schema/SchemaBody.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Configuration/Configuration.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Configuration/Configuration.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Events/DeadLetters.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Events/DeadLetters.razor", "data-ms-main"),
        ["src/DataStudio.JasperFx/Components/Pages/Events/EventFlow.razor"] = ("src/DataStudio.JasperFx/Components/Pages/Events/EventFlow.razor", "data-ms-main"),
        ["src/DataStudio.Marten/Components/Pages/Schema/Schema.razor"] = ("src/DataStudio.Marten/Components/Pages/Schema/Schema.razor", "data-ms-main"),
        ["src/DataStudio/Components/Pages/Front.razor"] = ("src/DataStudio/Components/Pages/Front.razor", MainMarker),
        ["src/DataStudio.Kafka/Components/Pages/KafkaSettingsPage.razor"] = ("src/DataStudio.Kafka/Components/Pages/KafkaSettingsBody.razor", MainMarker),
        ["src/DataStudio.Wolverine/Components/Pages/WolverineHome.razor"] = ("src/DataStudio.Wolverine/Components/Pages/WolverineStoresBody.razor", "data-ms-main"),
        ["src/DataStudio.Wolverine/Components/Pages/WolverineDeadLetters.razor"] = ("src/DataStudio.Wolverine/Components/Pages/WolverineDeadLettersBody.razor", "data-ms-main"),
        ["src/DataStudio.Wolverine/Components/Pages/WolverineDeadLetter.razor"] = ("src/DataStudio.Wolverine/Components/Pages/WolverineDeadLetterBody.razor", "data-ms-main"),
        ["src/DataStudio.Wolverine/Components/Pages/WolverineStuck.razor"] = ("src/DataStudio.Wolverine/Components/Pages/WolverineStuckBody.razor", "data-ms-main"),
        ["src/DataStudio.Wolverine/Components/Pages/WolverineScheduled.razor"] = ("src/DataStudio.Wolverine/Components/Pages/WolverineScheduledBody.razor", "data-ms-main"),
        ["src/DataStudio.Wolverine/Components/Pages/WolverineHandlers.razor"] = ("src/DataStudio.Wolverine/Components/Pages/WolverineHandlersBody.razor", "data-ms-main"),
    };

    [Fact]
    public void Every_page_is_listed_once_and_every_listed_page_exists()
    {
        string[] pages = ScanPages();
        string[] sorted = [.. NotYetConverted.OrderBy(x => x, StringComparer.Ordinal)];

        NotYetConverted.Should().Equal(sorted, "the list is kept sorted so a diff shows what moved");

        string[] listed = [.. NotYetConverted, .. Converted.Keys];

        listed.Should().OnlyHaveUniqueItems("a page is either converted or not, never both and never twice");
        pages.Except(listed).Should().BeEmpty(
            "a page that is in neither list is new, and a new page is born converted: add it to Converted");
        listed.Except(pages).Should().BeEmpty(
            "a listed path that is not a page was deleted or renamed: remove it from the list");
    }

    [Fact]
    public void Every_converted_page_marks_its_main_content()
    {
        List<string> offenders = [];

        foreach ((string page, (string file, string marker)) in Converted)
        {
            string? problem = MarkerProblem(file, marker);
            if (problem is not null)
            {
                offenders.Add(page + ": " + problem);
            }
        }

        offenders.Should().BeEmpty("a converted page marks its main content: " + string.Join("; ", offenders));
    }

    [Fact]
    public void The_list_of_unconverted_pages_only_shrinks()
    {
        NotYetConverted.Length.Should().BeLessThanOrEqualTo(NotYetCeiling,
            "each converting packet lowers NotYetCeiling to the new count, and a new page is born converted");
    }

    /// <summary>The anti-vacuity check for the page scanner: it finds a page, and only a page.</summary>
    [Theory]
    [InlineData("@page \"/x\"\n<p>hi</p>", 1)]
    [InlineData("@using Foo\n@page \"/x\"\n@page \"/y\"\n", 2)]
    [InlineData("@* @page \"/x\" *@\n<p>hi</p>", 0)]
    [InlineData("@*\n@page \"/x\"\n*@", 0)]
    [InlineData("<p>@page \"/x\"</p>", 0)]
    [InlineData("<p>hi</p>", 0)]
    public void The_page_scanner_finds_a_page_directive_at_a_line_start_only(string markup, int expected)
    {
        PageDirectives(markup).Should().Be(expected);
    }

    /// <summary>The anti-vacuity check for the marker check: it can fail, and it can stop failing.</summary>
    [Theory]
    [InlineData("<div data-ms-main>x</div>", MainMarker, true)]
    [InlineData("<Workbench Label=\"x\" />", WorkbenchMarker, true)]
    [InlineData("<div>x</div>", MainMarker, false)]
    [InlineData("<Workbench />", MainMarker, false)]
    [InlineData("@* <div data-ms-main> *@<div>x</div>", MainMarker, false)]
    public void The_marker_check_sees_a_marker_outside_a_comment(string markup, string marker, bool expected)
    {
        HasMarker(markup, marker).Should().Be(expected);
    }

    /// <summary>And the real scan is looking at the whole tree: it finds the pages there are.</summary>
    [Fact]
    public void The_scan_of_the_real_tree_finds_the_pages()
    {
        ScanPages().Length.Should().BeGreaterThanOrEqualTo(40, "the studio ships forty-odd pages; finding fewer means the scan stopped seeing them");
    }

    private static string? MarkerProblem(string file, string marker)
    {
        string path = RepositoryRoot.Combine(file.Split('/'));
        if (!File.Exists(path))
        {
            return "its marker file " + file + " does not exist";
        }

        return HasMarker(File.ReadAllText(path), marker) ? null : file + " does not hold " + marker + " outside a Razor comment";
    }

    private static bool HasMarker(string markup, string marker) =>
        BlankComments(markup).Contains(marker, StringComparison.Ordinal);

    private static int PageDirectives(string markup) => PageDirective.Count(BlankComments(markup));

    /// <summary>Razor comments become spaces, keeping line breaks, so a directive inside one is not at a line start.</summary>
    private static string BlankComments(string markup) =>
        RazorComment.Replace(markup, static m => Regex.Replace(m.Value, @"[^\r\n]", " "));

    /// <summary>The repository-relative path of every <c>.razor</c> file in <c>src/</c> that is a page, sorted.</summary>
    private static string[] ScanPages() =>
        [.. SourceScanner.ShippedSourceFiles()
            .Where(x => x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Where(x => PageDirectives(File.ReadAllText(x)) > 0)
            .Select(SourceScanner.Relative)
            .OrderBy(x => x, StringComparer.Ordinal)];
}
