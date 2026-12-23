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

    /// <summary>
    /// A string literal that is a Postgres SQLSTATE - five characters, in one of the classes Postgres uses (an error class, then three of digits and capitals) - or a class alone,
    /// two characters, compared as a prefix (<c>code.StartsWith("22")</c>), which is the same table of one engine's codes in shorter form. The classes are every class of Appendix A
    /// of Postgres' manual, <c>0Z</c> and <c>10</c> included.
    /// </summary>
    [GeneratedRegex(@"""(?:00|01|02|03|08|09|0A|0B|0F|0L|0P|0Z|10|20|21|22|23|24|25|26|27|28|2B|2D|2F|34|38|39|3B|3D|3F|40|42|44|53|54|55|57|58|72|F0|HV|P0|XX)[0-9A-Z]{3}""|\.StartsWith\(""(?:00|01|02|03|08|09|0A|0B|0F|0L|0P|0Z|10|20|21|22|23|24|25|26|27|28|2B|2D|2F|34|38|39|3B|3D|3F|40|42|44|53|54|55|57|58|72|F0|HV|P0|XX)""", RegexOptions.CultureInvariant)]
    private static partial Regex SqlStates();

    /// <summary>
    /// Every SQLSTATE-shaped literal the kit and its core still hold, as <c>file: literal xN</c>, and none is allowed: an engine's table of its own codes is the engine's, which says what a
    /// failure was (<c>IDatabaseEngine.FailureTitle</c>, the row source's <c>Describe</c>), so a SQLite visitor reads its own words. A literal that really is not a code is listed here
    /// with its file, so that it is a decision and not an accident.
    /// </summary>
    private static readonly string[] KnownSqlStates = [];

    [Fact]
    public void No_file_of_the_kit_or_its_core_holds_a_postgres_sqlstate_beyond_the_known()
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
                .SelectMany(static x => SqlStates().Matches(Code(File.ReadAllText(x))).Select(match => SourceScanner.Relative(x) + ": " + match.Value))
                .GroupBy(static x => x, StringComparer.Ordinal)
                .Select(static x => x.Key + " x" + x.Count().ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Order(StringComparer.Ordinal),
        ];

        found.Should().Equal(KnownSqlStates.Order(StringComparer.Ordinal), "a Postgres code in the kit is one engine's table in common ground: " + string.Join("; ", found));
    }

    [Theory]
    [InlineData("\"42P01\"", true)]
    [InlineData("\"55P03\"", true)]
    [InlineData("\"22003\"", true)]
    [InlineData("\"57014\"", true)]
    [InlineData("\"0Z002\"", true)]
    [InlineData("\"10608\"", true)]
    [InlineData("code.StartsWith(\"22\", StringComparison.Ordinal)", true)]
    [InlineData("code.StartsWith(\"0Z\")", true)]
    [InlineData("code.StartsWith(\"10\")", true)]
    [InlineData("code.StartsWith(\"SQLITE_BUSY\", StringComparison.Ordinal)", false)]
    [InlineData("code.StartsWith(\"2\")", false)]
    [InlineData("\"SQLITE_BUSY\"", false)]
    [InlineData("\"12345\"", false)]
    [InlineData("\"4201\"", false)]
    public void A_sqlstate_shaped_literal_is_five_characters_or_a_class_prefix_in_a_class_postgres_uses(string literal, bool matches) =>
        SqlStates().IsMatch(literal).Should().Be(matches);

    /// <summary>An engine's name, or its own name for a row's place or for its catalog.</summary>
    [GeneratedRegex(@"ctid|rowid|rdb\$|pg_|postgres|npgsql|marten|sqlite|fisher|firebird|sqlserver", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EngineNames();

    /// <summary>A word of one engine's SQL and not of every engine's: how it pages, casts, joins to itself and reads a text.</summary>
    [GeneratedRegex(@"::|\boffset\s*(?:@|\d|""|$)|\b(limit|top\s*\(?\d+|returning|fetch\s+first|fetch\s+next|rows\s+only|lateral|substring|substr|strpos|instr|octet_length|typeof|cast)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EngineWords();

    /// <summary>A string literal: a raw one, over as many lines as it has, or one of a line.</summary>
    [GeneratedRegex(@"""{3}[\s\S]*?""{3}|""(?:[^""\\\n]|\\.)*""", RegexOptions.CultureInvariant)]
    private static partial Regex StringLiterals();

    [Fact]
    public void The_kits_row_statements_hold_no_engines_name_and_no_engines_word()
    {
        string[] files = Directory.GetFiles(RepositoryRoot.Combine("src", "DataStudio.Database", "Internal", "Sql"), "*.cs", SearchOption.AllDirectories);

        files.Should().HaveCountGreaterThan(3, "the builder, its dialect, its statement and its collectors are here");

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);

            EngineNames().Matches(text).Select(static x => x.Value).Should().BeEmpty(
                SourceScanner.Relative(file) + " names an engine: what one engine says is its module's dialect, comments included");
            StringLiterals().Matches(Code(text)).SelectMany(static literal => EngineWords().Matches(literal.Value)).Select(static x => x.Value).Should().BeEmpty(
                SourceScanner.Relative(file) + " writes a word of one engine's SQL, which is a dialect's to write");
        }
    }

    [Theory]
    [InlineData("\"t.ctid::text\"", true)]
    [InlineData("\"limit 1\"", true)]
    [InlineData("\" fetch first 1 rows only\"", true)]
    [InlineData("\"cast(\"", true)]
    [InlineData("\" offset 1\"", true)]
    [InlineData("\" offset \"", true)]
    [InlineData("\" offset @offset\"", true)]
    [InlineData("\"select top 1 \"", true)]
    [InlineData("\" returning x\"", true)]
    [InlineData("\"select \"", false)]
    [InlineData("\"A keyset page needs an order.\"", false)]
    [InlineData("\"An offset page takes no cursor.\"", false)]
    public void An_engines_word_is_told_from_one_every_engine_says(string literal, bool matches) =>
        EngineWords().IsMatch(literal).Should().Be(matches);

    [Fact]
    public void A_raw_literal_of_several_lines_is_read_whole()
    {
        const string quotes = "\"\"\"";

        StringLiterals().Matches("x = " + quotes + "\n    select 1\n    limit 1\n    " + quotes + "; y = \"b\";").Select(static x => x.Value)
            .Should().HaveCount(2).And.Contain(static x => x.Contains("limit 1", StringComparison.Ordinal));
    }

    /// <summary>The files of the SQL console's shared half (P205A): the kit holds the gate, the audit and the panel, and none of the engine's own words.</summary>
    private static readonly string[] ConsoleFiles =
    [
        "src/DataStudio.Database/Services/Query/DatabaseConsoleService.cs",
        "src/DataStudio.Database/Services/Query/IDatabaseConsoleEngine.cs",
        "src/DataStudio.Database/Services/Query/IDatabaseConsoleService.cs",
        "src/DataStudio.Database/Services/Query/ConsolePlanTree.cs",
        "src/DataStudio.Database/Services/Query/SqlConsoleModels.cs",
        "src/DataStudio.Database/Services/Query/QuerySqlErrors.cs",
        "src/DataStudio.Database/Components/Pages/Query/SqlConsolePanel.razor",
        "src/DataStudio.Database/Components/Pages/Query/QueryPlanTree.razor",
        "src/DataStudio.Database/Components/Pages/Query/DatabaseSqlQuery.razor",
        "src/DataStudio.Database.Core/Services/Query/SqlExplain.cs",
        "src/DataStudio.Database.Core/Services/Query/ConsoleCellCaps.cs",
    ];

    [Fact]
    public void The_consoles_shared_half_holds_no_sql_text_and_no_engine_type_or_error_code()
    {
        foreach (string relative in ConsoleFiles)
        {
            string code = Code(File.ReadAllText(RepositoryRoot.Combine(relative.Split('/'))));

            Names().Matches(code).Select(static x => x.Value).Should().BeEmpty(relative + " names an engine");
            ErrorCodes().Matches(code).Select(static x => x.Value).Should().BeEmpty(relative + " names an engine's error code or session setting");

            if (relative.EndsWith(".cs", StringComparison.Ordinal))
            {
                SqlLiterals().Matches(code).Select(static x => x.Value).Should().BeEmpty(relative + " holds a string that is SQL: the engine's own text is the engine's (hard rule 4)");
            }
        }
    }

    /// <summary>A Postgres SQLSTATE the console used to explain, or the session setting that makes it safe.</summary>
    [GeneratedRegex(@"\b(25006|57014|55P03|42501|READ ONLY|statement_timeout|lock_timeout|hypopg|set_config)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ErrorCodes();

    /// <summary>A string literal that reads as a statement: a verb and its first word.</summary>
    [GeneratedRegex(@"""[^""]*\b(select\s+\w|insert\s+into|delete\s+from|update\s+\w+\s+set|explain\s+[(\w])[^""]*""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SqlLiterals();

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
