using DataStudio.Ci;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Tests the pure functions that decide what a CI job runs: the shard table's filters and rules (<c>build/TestShards.cs</c>) and the version
/// switches' reach and resolver (<c>build/VersionSwitches.cs</c>). Every case builds its own small table or scratch project files; none depends on the
/// repository's state (<see cref="VersionSwitchReachTests"/> and <see cref="WorkflowGenerationTests"/> hold what does).
/// </summary>
/// <remarks>
/// <c>build/_build.csproj</c> is an executable no test project may reference, so this assembly compiles the two files itself (see its project file). A wrong
/// answer from either means a suite silently not run on a leg: a filter that selects a test twice or never, a table that lets a project part-run, a reach that
/// misses a package.
/// </remarks>
public class TestShardPlanTests
{
    private const string SplitProject = "Acme.Tests";

    private static ShardEntry Whole(string project) => new(project);

    private static ShardEntry InNamespace(string project, string @namespace) => new(project, @namespace);

    private static TestShard Shard(string name, params ShardEntry[] entries) => new(name, entries);

    /// <summary>One project split over three namespaces and a rest, the shape of the Marten integration suite.</summary>
    private static TestShard[] SplitTable() =>
    [
        Shard("health", InNamespace(SplitProject, $"{SplitProject}.Health")),
        Shard("browser", InNamespace(SplitProject, $"{SplitProject}.Browser")),
        Shard("query", InNamespace(SplitProject, $"{SplitProject}.Query")),
        Shard("rest", Whole(SplitProject)),
    ];

    /// <summary>Evaluates the two operators the plan emits - <c>FullyQualifiedName~x</c> (contains) and <c>FullyQualifiedName!~x</c> - joined by <c>&amp;</c>, as VSTest does.</summary>
    private static bool Selects(string? filter, string fullyQualifiedName) =>
        filter == null
        || filter.Split('&').All(term => term.StartsWith("FullyQualifiedName!~", StringComparison.Ordinal)
            ? !fullyQualifiedName.Contains(term["FullyQualifiedName!~".Length..], StringComparison.Ordinal)
            : fullyQualifiedName.Contains(term["FullyQualifiedName~".Length..], StringComparison.Ordinal));

    [Fact]
    public void A_whole_project_has_no_filter_and_a_namespace_entry_is_a_contains_filter_with_a_trailing_dot()
    {
        var table = SplitTable();

        TestShards.FilterOf([Shard("only", Whole("Other.Tests"))], Whole("Other.Tests")).Should().BeNull();
        TestShards.FilterOf(table, table[0].Entries[0]).Should().Be("FullyQualifiedName~Acme.Tests.Health.");
    }

    [Fact]
    public void The_rest_entry_is_the_conjunction_of_the_negations_of_every_namespace_of_that_project_and_of_no_other()
    {
        var table = SplitTable().Append(Shard("other", InNamespace("Other.Tests", "Other.Tests.Wire"), Whole("Third.Tests"))).Append(Shard("other-rest", Whole("Other.Tests"))).ToArray();

        TestShards.FilterOf(table, table[3].Entries[0]).Should().Be(
            "FullyQualifiedName!~Acme.Tests.Health.&FullyQualifiedName!~Acme.Tests.Browser.&FullyQualifiedName!~Acme.Tests.Query.");
        TestShards.FilterOf(table, table[5].Entries[0]).Should().Be("FullyQualifiedName!~Other.Tests.Wire.");
        TestShards.FilterOf(table, table[4].Entries[1]).Should().BeNull("a project that is whole in its shard has no filter");
    }

    /// <summary>
    /// The split is exhaustive and disjoint: every test is selected by exactly one shard's filter, whichever namespace it is in, including one nested under a
    /// namespace of the table, one that only shares a prefix with it (<c>Health</c> against <c>HealthChecks</c>), the project's root, and another assembly's
    /// namespace (the shape of the linked contract suites).
    /// </summary>
    [Fact]
    public void Every_test_is_selected_by_exactly_one_shard()
    {
        var table = SplitTable();

        var tests = new Dictionary<string, string>
        {
            [$"{SplitProject}.Health.PageTests.Renders"] = "health",
            [$"{SplitProject}.Browser.WalkTests.Walks"] = "browser",
            [$"{SplitProject}.Query.QueryTests.Runs"] = "query",
            [$"{SplitProject}.Health.Live.LiveTests.Polls"] = "health",
            [$"{SplitProject}.Browser.Pages.Nested.DeepTests.Walks"] = "browser",
            [$"{SplitProject}.HealthChecks.CheckTests.Runs"] = "rest",
            [$"{SplitProject}.QueryPlans.PlanTests.Draws"] = "rest",
            [$"{SplitProject}.RootTests.Runs"] = "rest",
            ["Other.Contract.WireContract.Reads"] = "rest",
        };

        foreach (var (name, expected) in tests)
        {
            var selectedBy = table
                .Where(shard => shard.Entries.Any(entry => Selects(TestShards.FilterOf(table, entry), name)))
                .Select(shard => shard.Name)
                .ToList();

            selectedBy.Should().Equal([expected], $"{name} must run in exactly one shard");
        }
    }

    [Fact]
    public void The_evaluator_used_above_refuses_what_a_filter_excludes()
    {
        Selects("FullyQualifiedName~A.B.", "A.B.C.D").Should().BeTrue();
        Selects("FullyQualifiedName~A.B.", "A.BC.D").Should().BeFalse();
        Selects("FullyQualifiedName!~A.B.&FullyQualifiedName!~A.C.", "A.C.D").Should().BeFalse();
        Selects("FullyQualifiedName!~A.B.&FullyQualifiedName!~A.C.", "A.D.E").Should().BeTrue();
        Selects(null, "Anything").Should().BeTrue();
    }

    [Fact]
    public void A_sound_table_has_no_problem()
    {
        var table = SplitTable().Append(Shard("fast", Whole("Fast.Tests"))).ToArray();

        TestShards.Validate(table, [SplitProject, "Fast.Tests"]).Should().BeEmpty();
        TestShards.Validate(TestShards.Table, TestShards.Table.SelectMany(x => x.Entries).Select(x => x.Project).Distinct().ToList()).Should().BeEmpty(
            "the repository's own table is sound over its own projects");
    }

    [Theory]
    [InlineData("a shard name used twice")]
    [InlineData("a name that is not lower-case kebab")]
    [InlineData("a shard with no entry")]
    [InlineData("a project twice in one shard")]
    [InlineData("a namespace entry with no rest")]
    [InlineData("two rests")]
    [InlineData("no rest among several entries")]
    [InlineData("an empty namespace")]
    [InlineData("a namespace twice")]
    [InlineData("a namespace inside another")]
    [InlineData("two entries of a project in one shard")]
    [InlineData("a solution test project in no shard")]
    [InlineData("a table project the solution lacks")]
    public void Each_rule_of_the_table_is_refused_naming_the_offender(string rule)
    {
        var (table, solution, offender) = Refusals[rule];

        TestShards.Validate(table, solution).Should().Contain(x => x.Contains(offender, StringComparison.Ordinal), $"the table breaks this rule: {rule}");
    }

    [Fact]
    public void Every_refusal_the_table_has_is_covered_above()
    {
        Refusals.Keys.Should().HaveCount(13, "one case for each rule of TestShards.Validate; a new rule needs a case and a line in the theory above");
    }

    private static readonly Dictionary<string, (TestShard[] Table, string[] Solution, string Offender)> Refusals = new()
    {
        ["a shard name used twice"] = ([Shard("dup", Whole("A.Tests")), Shard("dup", Whole("B.Tests"))], ["A.Tests", "B.Tests"], "'dup' is used more than once"),
        ["a name that is not lower-case kebab"] = ([Shard("Bad_Name", Whole("A.Tests"))], ["A.Tests"], "'Bad_Name' does not match"),
        ["a shard with no entry"] = ([Shard("empty"), Shard("full", Whole("A.Tests"))], ["A.Tests"], "shard 'empty' has no entry"),
        ["a project twice in one shard"] = ([Shard("twice", Whole("A.Tests"), Whole("A.Tests"))], ["A.Tests"], "shard 'twice' lists project 'A.Tests' more than once"),
        ["a namespace entry with no rest"] = ([Shard("lonely", InNamespace("A.Tests", "A.Tests.X"))], ["A.Tests"], "project 'A.Tests' is in shard 'lonely' with a namespace, and nowhere else"),
        ["two rests"] = ([Shard("one", Whole("A.Tests")), Shard("two", Whole("A.Tests"))], ["A.Tests"], "project 'A.Tests' is split over 2 entries and has 2 without a namespace"),
        ["no rest among several entries"] = ([Shard("one", InNamespace("A.Tests", "A.Tests.X")), Shard("two", InNamespace("A.Tests", "A.Tests.Y"))], ["A.Tests"], "project 'A.Tests' is split over 2 entries and has 0 without a namespace"),
        ["an empty namespace"] = ([Shard("one", InNamespace("A.Tests", " ")), Shard("two", Whole("A.Tests"))], ["A.Tests"], "with an empty namespace"),
        ["a namespace twice"] = ([Shard("one", InNamespace("A.Tests", "A.Tests.X")), Shard("two", InNamespace("A.Tests", "A.Tests.X")), Shard("rest", Whole("A.Tests"))], ["A.Tests"], "lists the namespace 'A.Tests.X' more than once"),
        ["a namespace inside another"] = ([Shard("one", InNamespace("A.Tests", "A.Tests.X")), Shard("two", InNamespace("A.Tests", "A.Tests.X.Y")), Shard("rest", Whole("A.Tests"))], ["A.Tests"], "namespace 'A.Tests.X.Y' inside the namespace 'A.Tests.X'"),
        ["two entries of a project in one shard"] = ([Shard("one", InNamespace("A.Tests", "A.Tests.X"), Whole("A.Tests"))], ["A.Tests"], "has 2 entries in shard 'one'"),
        ["a solution test project in no shard"] = ([Shard("one", Whole("A.Tests"))], ["A.Tests", "Lost.Tests"], "test project 'Lost.Tests' is in no shard"),
        ["a table project the solution lacks"] = ([Shard("one", Whole("A.Tests"), Whole("Ghost.Tests"))], ["A.Tests"], "names project 'Ghost.Tests'"),
    };

    private static IReadOnlySet<string> None => new HashSet<string>();

    private static HashSet<string> Set(params string[] names) => new HashSet<string>(names);

    private static Func<string, IReadOnlySet<string>> Reach(Dictionary<string, string[]> reach) =>
        project => reach.TryGetValue(project, out var names) ? Set(names) : None;

    /// <summary>A fast shard of two projects, a split project and a project that is in the Npgsql pass.</summary>
    private static TestShard[] PlanTable() =>
    [
        Shard("fast", Whole("A.Tests"), Whole("Pg.Tests")),
        Shard("health", InNamespace("Live.Tests", "Live.Tests.Health")),
        Shard("rest", Whole("Live.Tests")),
    ];

    [Fact]
    public void Without_a_shard_the_plan_is_every_project_once_with_no_filter_in_table_order()
    {
        var plan = TestShards.ComputeTestPlan(PlanTable(), null, null, false, Reach(new Dictionary<string, string[]>()), None);

        plan.Select(x => x.Project).Should().Equal("A.Tests", "Pg.Tests", "Live.Tests");
        plan.Should().OnlyContain(x => x.Filter == null && x.Pass == TestPass.Solution && x.Shard == null);
    }

    [Fact]
    public void A_shard_is_its_entries_with_their_filters()
    {
        var plan = TestShards.ComputeTestPlan(PlanTable(), "rest", null, false, Reach(new Dictionary<string, string[]>()), None);

        plan.Should().ContainSingle().Which.Should().Be(new TestPlanEntry("rest", "Live.Tests", "FullyQualifiedName!~Live.Tests.Health.", TestPass.Solution));
        TestShards.ComputeTestPlan(PlanTable(), "fast", null, false, Reach(new Dictionary<string, string[]>()), None).Select(x => x.Project).Should().Equal("A.Tests", "Pg.Tests");
    }

    [Fact]
    public void The_npgsql_pass_has_exactly_the_npgsql_test_projects_of_the_shard()
    {
        var plan = TestShards.ComputeTestPlan(PlanTable(), "fast", ["Pg.Tests", "Elsewhere.Tests"], false, Reach(new Dictionary<string, string[]>()), None);

        plan.Select(x => (x.Project, x.Pass)).Should().Equal(("A.Tests", TestPass.Solution), ("Pg.Tests", TestPass.Solution), ("Pg.Tests", TestPass.Npgsql));
        TestShards.ComputeTestPlan(PlanTable(), "rest", ["Pg.Tests"], false, Reach(new Dictionary<string, string[]>()), None).Should().OnlyContain(x => x.Pass == TestPass.Solution);
    }

    [Fact]
    public void With_the_flag_on_a_project_is_kept_exactly_when_a_moved_switch_reaches_it()
    {
        var reach = Reach(new Dictionary<string, string[]> { ["A.Tests"] = ["Marten"], ["Pg.Tests"] = ["Sqlite"], ["Live.Tests"] = ["Marten", "Dekaf"] });

        TestShards.ComputeTestPlan(PlanTable(), "fast", null, true, reach, Set("Marten")).Select(x => x.Project).Should().Equal("A.Tests");
        TestShards.ComputeTestPlan(PlanTable(), "rest", null, true, reach, Set("Dekaf")).Select(x => x.Project).Should().Equal("Live.Tests");
        TestShards.ComputeTestPlan(PlanTable(), null, null, true, reach, Set("Sqlite", "Dekaf")).Select(x => x.Project).Should().Equal("Pg.Tests", "Live.Tests");
        TestShards.ComputeTestPlan(PlanTable(), "fast", null, false, reach, Set("Marten")).Select(x => x.Project).Should().Equal(["A.Tests", "Pg.Tests"], "the flag off changes nothing");
    }

    [Fact]
    public void With_the_flag_on_the_npgsql_pass_is_unchanged_and_nothing_moved_runs_everything()
    {
        var reach = Reach(new Dictionary<string, string[]> { ["A.Tests"] = ["Marten"] });

        // Npgsql is moved and nothing reaches Pg.Tests in the whole-solution pass: only its Npgsql-pass entry stays.
        TestShards.ComputeTestPlan(PlanTable(), "fast", ["Pg.Tests"], true, reach, Set("Npgsql")).Select(x => (x.Project, x.Pass)).Should().Equal(("Pg.Tests", TestPass.Npgsql));

        // Nothing moved: this is the floor run.
        TestShards.ComputeTestPlan(PlanTable(), "fast", null, true, reach, None).Select(x => x.Project).Should().Equal("A.Tests", "Pg.Tests");
    }

    [Fact]
    public void A_shard_no_moved_switch_reaches_has_an_empty_plan()
    {
        var reach = Reach(new Dictionary<string, string[]> { ["A.Tests"] = ["Marten"], ["Live.Tests"] = ["Marten"] });

        TestShards.ComputeTestPlan(PlanTable(), "fast", null, true, reach, Set("Dekaf")).Should().BeEmpty();
        TestShards.ComputeTestPlan(PlanTable(), "health", null, true, reach, Set("Dekaf")).Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, "1.0.0")]
    [InlineData("", "1.0.0")]
    [InlineData("  ", "1.0.0")]
    [InlineData("floor", "1.0.0")]
    [InlineData("FLOOR", "1.0.0")]
    [InlineData("latest", "2.0.0")]
    [InlineData("Latest", "2.0.0")]
    [InlineData(" latest ", "2.0.0")]
    [InlineData("1.5.3", "1.5.3")]
    [InlineData("10.0.0-rc.5", "10.0.0-rc.5")]
    public void A_requested_version_resolves_to_a_floor_a_latest_or_itself(string? requested, string expected)
    {
        VersionSwitches.TryResolveRequestedVersion(requested, "1.0.0", "2.0.0").Should().Be(expected);
    }

    [Theory]
    [InlineData("[1.0.0,2.0.0)")]
    [InlineData("10.*")]
    [InlineData("1.0")]
    [InlineData("abc")]
    [InlineData("latest-ish")]
    [InlineData("1.0.0+build")]
    public void An_invalid_requested_version_resolves_to_nothing(string requested)
    {
        VersionSwitches.TryResolveRequestedVersion(requested, "1.0.0", "2.0.0").Should().BeNull();
    }

    private static string Scratch() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "marten-studio-shard-plan-tests", Guid.NewGuid().ToString("N"))).FullName;

    private static void WriteProject(string root, string relativePath, string items)
    {
        var file = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $"<Project Sdk=\"Microsoft.NET.Sdk\">{items}</Project>");
    }

    private static void WithScratch(Action<string> test)
    {
        var root = Scratch();

        try
        {
            test(root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Reach_finds_a_direct_reference_and_ignores_the_npgsql_switch()
    {
        WithScratch(root =>
        {
            WriteProject(root, "tests/A/A.csproj", "<ItemGroup><PackageReference Include=\"Marten\" /><PackageReference Include=\"Npgsql\" /></ItemGroup>");

            VersionSwitches.ReachOf(root, "A").Should().BeEquivalentTo(["Marten"]);
        });
    }

    [Fact]
    public void Reach_follows_project_references_transitively_written_with_either_slash()
    {
        WithScratch(root =>
        {
            WriteProject(root, "tests/A/A.csproj", "<ItemGroup><ProjectReference Include=\"..\\..\\src\\B\\B.csproj\" /></ItemGroup>");
            WriteProject(root, "src/B/B.csproj", "<ItemGroup><ProjectReference Include=\"../C/C.csproj\" /></ItemGroup>");
            WriteProject(root, "src/C/C.csproj", "<ItemGroup><PackageReference Include=\"Confluent.Kafka\" /></ItemGroup>");

            VersionSwitches.ReachOf(root, "A").Should().BeEquivalentTo(["Confluent"], "a package two project references away reaches the test project");
        });
    }

    [Fact]
    public void Reach_reads_a_conditioned_item_group_and_a_reference_cycle_ends()
    {
        WithScratch(root =>
        {
            WriteProject(root, "tests/A/A.csproj",
                "<ItemGroup Condition=\"'$(Flavour)' == 'x'\"><PackageReference Include=\"Dekaf\" /></ItemGroup><ItemGroup><ProjectReference Include=\"../../src/B/B.csproj\" /></ItemGroup>");
            WriteProject(root, "src/B/B.csproj", "<ItemGroup><ProjectReference Include=\"../../tests/A/A.csproj\" /><PackageReference Include=\"Microsoft.Data.Sqlite.Core\" /></ItemGroup>");

            VersionSwitches.ReachOf(root, "A").Should().BeEquivalentTo(["Dekaf", "Sqlite"]);
        });
    }

    [Fact]
    public void Reach_of_a_project_with_none_of_the_packages_is_empty()
    {
        WithScratch(root =>
        {
            WriteProject(root, "tests/A/A.csproj", "<ItemGroup><PackageReference Include=\"xunit.v3\" /><ProjectReference Include=\"../../src/B/B.csproj\" /></ItemGroup>");
            WriteProject(root, "src/B/B.csproj", "<ItemGroup><PackageReference Include=\"Marten.Extras\" /></ItemGroup>");

            VersionSwitches.ReachOf(root, "A").Should().BeEmpty("a package id that merely starts like a switch's is not the switch's");
        });
    }

    [Fact]
    public void Reach_of_a_missing_project_file_fails_naming_the_file()
    {
        WithScratch(root =>
        {
            WriteProject(root, "tests/A/A.csproj", "<ItemGroup><ProjectReference Include=\"../../src/Gone/Gone.csproj\" /></ItemGroup>");

            var act = () => VersionSwitches.ReachOf(root, "A");

            act.Should().Throw<FileNotFoundException>().Which.Message.Should().Contain("Gone.csproj");
            var missingStart = () => VersionSwitches.ReachOf(root, "NoSuchTests");
            missingStart.Should().Throw<FileNotFoundException>().Which.Message.Should().Contain("NoSuchTests.csproj");
        });
    }

    [Fact]
    public void Reading_a_property_needs_exactly_one_exact_version()
    {
        var props = System.Xml.Linq.XDocument.Parse(
            "<Project><PropertyGroup><DataStudioXFloor>1.2.3</DataStudioXFloor><DataStudioYFloor>1.*</DataStudioYFloor><Dup>1.0.0</Dup><Dup>2.0.0</Dup></PropertyGroup></Project>");

        VersionSwitches.ReadPackagesProperty(props, "DataStudioXFloor").Should().Be("1.2.3");
        ((Action)(() => VersionSwitches.ReadPackagesProperty(props, "DataStudioYFloor"))).Should().Throw<ArgumentException>().WithMessage("*not an exact version*");
        ((Action)(() => VersionSwitches.ReadPackagesProperty(props, "Dup"))).Should().Throw<ArgumentException>().WithMessage("*exactly once; found 2*");
        ((Action)(() => VersionSwitches.ReadPackagesProperty(props, "Missing"))).Should().Throw<ArgumentException>().WithMessage("*exactly once; found 0*");
    }
}
