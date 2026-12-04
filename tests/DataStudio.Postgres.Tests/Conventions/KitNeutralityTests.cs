using System.Text.RegularExpressions;

using DataStudio.Marten.Tests.Conventions;

namespace DataStudio.Postgres.Tests.Conventions;

/// <summary>
/// The database kit and its core are the engines' common ground (D51): outside a comment, no file of either names the Postgres catalog (<c>ctid</c>, <c>pg_class</c>), Postgres, Npgsql or
/// Marten. What a module alone knows reaches the kit through the module's registered seams and its words. The few places that still do are listed, each with the one thing it
/// says, so that a new one fails this test and an old one that goes is noticed; none of them is read by a SQLite host's visitor today. Each is listed with how many times its file
/// says it, so a new mention in a file that already has one fails too.
/// </summary>
public partial class KitNeutralityTests
{
    /// <summary>The five names, as a word or part of an identifier.</summary>
    [GeneratedRegex("ctid|pg_class|Postgres|Npgsql|Marten", RegexOptions.CultureInvariant)]
    private static partial Regex Names();

    /// <summary>Every file and name that is known and not yet neutral: identifiers of the store gate (<c>MartenReach</c>) and of the query modes, and pages' sentences about the engine's types.</summary>
    private static readonly string[] Known =
    [
        "src/DataStudio.Database/Components/Pages/Database/TableRowsTab.razor: Marten x2",
        "src/DataStudio.Database/Components/Pages/Query/SavedQueryDrawer.razor: Marten x1",
        "src/DataStudio.Database/Components/Shared/SqlCellView.razor: Postgres x1",
        "src/DataStudio.Database/Components/Shared/VectorIndexSummary.razor: pg_class x1",
        "src/DataStudio.Database/Services/Database/DatabaseGate.cs: Marten x7",
        "src/DataStudio.Database/Services/Query/QueryMode.cs: Marten x1",
        "src/DataStudio.Database/Services/Query/QuerySavedQueries.cs: Marten x1",
    ];

    private static readonly string[] Projects = ["DataStudio.Database", "DataStudio.Database.Core"];

    [Fact]
    public void No_file_of_the_kit_or_its_core_names_the_catalog_an_engine_or_a_store_outside_a_comment_beyond_the_known()
    {
        string[] files =
        [
            .. Projects.SelectMany(static project =>
                Directory.EnumerateFiles(RepositoryRoot.Combine("src", project), "*.*", SearchOption.AllDirectories)
                    .Where(static x => (x.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
                        && !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                        && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))),
        ];

        files.Should().HaveCountGreaterThan(100, "a scan of a fraction of the kit passes for the wrong reason");

        string[] found =
        [
            .. files
                .SelectMany(static x => Code(File.ReadAllText(x)).Split('\n')
                    .SelectMany(line => Names().Matches(line).Select(match => SourceScanner.Relative(x) + ": " + match.Value)))
                .GroupBy(static x => x, StringComparer.Ordinal)
                .Select(static x => x.Key + " x" + x.Count().ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Order(StringComparer.Ordinal),
        ];

        found.Should().Equal(Known.Order(StringComparer.Ordinal),
            "a new name is a leak of one engine into the kit, and a name that went should leave the list: " + string.Join("; ", found));
    }

    [Theory]
    [InlineData("var x = 1; // ctid", "var x = 1;")]
    [InlineData("/// <summary>Postgres</summary>", "")]
    [InlineData("@* Marten *@ <p>hi</p>", " <p>hi</p>")]
    [InlineData("<!-- Npgsql --><p>hi</p>", "<p>hi</p>")]
    [InlineData("/* pg_class */ var y = 2;", " var y = 2;")]
    [InlineData("var z = \"ctid\";", "var z = \"ctid\";")]
    public void The_scan_strips_comments_and_nothing_else(string source, string expected) =>
        Code(source).Trim().Should().Be(expected.Trim());

    [GeneratedRegex(@"@\*.*?\*@|<!--.*?-->|/\*.*?\*/", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex BlockComments();

    [GeneratedRegex(@"(?<![:""])//.*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex LineComments();

    /// <summary>The source with every comment taken out - block, markup and line - and every string left as it is.</summary>
    private static string Code(string source) =>
        LineComments().Replace(BlockComments().Replace(source, static m => new string('\n', m.Value.Count(static c => c == '\n'))), string.Empty);
}
