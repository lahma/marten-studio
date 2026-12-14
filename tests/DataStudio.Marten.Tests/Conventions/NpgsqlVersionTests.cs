using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The Postgres module's Npgsql floor and latest-tested Npgsql are defined once, in <c>Directory.Packages.props</c>, are
/// exact, reach only the projects that ask for them, and never raise the Npgsql a Marten module host already resolves.
/// </summary>
/// <remarks>
/// <para>
/// The row is conditional on <c>DataStudioPostgresPinsNpgsql</c> because, with transitive pinning on, an unconditional
/// <c>Npgsql</c> row would pin Npgsql in the Marten module too, below Weasel's own requirement (NU1109) - and would break
/// D3's "no direct Npgsql for the Marten module" (design doc 6.2).
/// </para>
/// <para>
/// The floor invariant is read from the Marten module's restore rather than stated: The Postgres module's <c>Npgsql &gt;= floor</c>
/// reaches every Marten module host through the exact <c>DataStudio.Postgres</c> dependency, so a floor above what Marten's
/// own packages already require would move every one of those hosts' Npgsql. Compared against what those packages
/// <em>declare</em>, not against what the Marten module resolved - that is the larger of the two and would always pass.
/// </para>
/// </remarks>
public class NpgsqlVersionTests
{
    private static readonly Regex ExactVersion = new(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant);

    private static readonly Regex FirstVersion = new(@"\d+(\.\d+){1,3}", RegexOptions.CultureInvariant);

    private static readonly Lazy<XDocument> PackagesProps =
        new(() => XDocument.Load(RepositoryRoot.Combine("Directory.Packages.props")));

    private static string MartenAssetsFile => RepositoryRoot.Combine("src", StudioProjects.Marten, "obj", "project.assets.json");

    private static string Floor => SingleProperty("DataStudioNpgsqlFloor");

    private static string Latest => SingleProperty("DataStudioNpgsqlLatest");

    [Fact]
    public void The_floor_and_the_latest_tested_version_are_exact_and_in_order()
    {
        Floor.Should().MatchRegex(ExactVersion.ToString());
        Latest.Should().MatchRegex(ExactVersion.ToString());

        Version.Parse(Latest).Should().BeGreaterThanOrEqualTo(Version.Parse(Floor),
            "the latest-tested pass exists to test something newer than the floor, never older");
    }

    [Fact]
    public void Npgsql_is_restored_at_the_version_property_and_only_where_a_project_asks_for_it()
    {
        XElement npgsql = PackagesProps.Value.Descendants()
            .Where(static x => x.Name.LocalName == "PackageVersion" && (string?) x.Attribute("Include") == "Npgsql")
            .Should().ContainSingle().Subject;

        ((string?) npgsql.Attribute("Version")).Should().Be("$(DataStudioNpgsqlVersion)",
            "the version must come from the property the build and `-p:` set, or the latest-tested pass tests the floor twice");
        ((string?) npgsql.Attribute("Condition")).Should().Be("'$(DataStudioPostgresPinsNpgsql)' == 'true'",
            "an unconditional row would pin Npgsql in the Marten module too, through transitive pinning");

        XElement defaulted = PackagesProps.Value.Descendants()
            .Where(static x => x.Name.LocalName == "DataStudioNpgsqlVersion")
            .Should().ContainSingle().Subject;

        ((string?) defaulted.Attribute("Condition")).Should().Be("'$(DataStudioNpgsqlVersion)' == ''");
        defaulted.Value.Trim().Should().Be("$(DataStudioNpgsqlFloor)");
    }

    [Fact]
    public void The_five_Microsoft_Extensions_rows_take_their_version_from_the_extensions_property_and_the_floor_is_10_0_0()
    {
        string[] ids =
        [
            "Microsoft.Extensions.DependencyInjection.Abstractions",
            "Microsoft.Extensions.Logging.Abstractions",
            "Microsoft.Extensions.Options",
            "Microsoft.Extensions.Diagnostics.HealthChecks",
            "Microsoft.Extensions.Hosting",
        ];

        foreach (string id in ids)
        {
            // One row in the engine's conditional group, and from 3.0 (2026-11-28) one in the Kafka projects' own group beside it.
            XElement row = PackagesProps.Value.Descendants()
                .Where(x => x.Name.LocalName == "PackageVersion" && (string?) x.Attribute("Include") == id
                    && ((string?) x.Parent!.Attribute("Condition"))!.Contains("DataStudioDiagnosticsPinsExtensions", StringComparison.Ordinal))
                .Should().ContainSingle($"Directory.Packages.props has one row for {id} in the engine's group").Subject;

            ((string?) row.Attribute("Version")).Should().Be("$(DataStudioExtensionsVersion)",
                $"{id} must follow the property, or the latest-Npgsql pass restores the floor and Npgsql 11's net10.0 asset beats the pin (and Pack, which reads the floor, would not know the row)");
        }

        // The Kafka projects' rows are their own groups, so the Postgres engine's floors never move for Dekaf's 10.0.14 or 10.0.15 (Package budget changes, 2026-11-28 and 2026-12-03), and under the rule for
        // floors (AGENTS.md D3) each group is the lowest version that works for the package that takes it: the Kafka engine and the Confluent driver take neither Dekaf nor Wolverine and ask for 10.0.0, the
        // adapter and its tests ask for the 10.0.15 that the Dekaf of WolverineFx.Kafka 7.0.0-rc.9 asks for, and the Dekaf driver for the same 10.0.15 from Dekaf 1.31.0 (400-W2).
        string[] abstractionIds = ["Microsoft.Extensions.DependencyInjection.Abstractions", "Microsoft.Extensions.Logging.Abstractions", "Microsoft.Extensions.Options"];

        XElement KafkaRow(string id, string switchName) => PackagesProps.Value.Descendants()
            .Where(x => x.Name.LocalName == "PackageVersion" && (string?) x.Attribute("Include") == id
                && ((string?) x.Parent!.Attribute("Condition"))!.Contains(switchName, StringComparison.Ordinal))
            .Should().ContainSingle($"Directory.Packages.props has one row for {id} in the group of {switchName}").Subject;

        // DataStudio.Kafka.Core and DataStudio.Kafka.Confluent: DataStudioExtensionsFloor, never DataStudioExtensionsVersion (the latest-Npgsql pass moves that one to 11.0.0 and must not reach them).
        foreach (string id in abstractionIds)
        {
            ((string?) KafkaRow(id, "DataStudioKafkaCorePinsExtensions").Attribute("Version")).Should().Be("$(DataStudioExtensionsFloor)",
                $"{id} is the Kafka engine's and the Confluent driver's floor: nothing they take raises it, so it is the lowest Microsoft.Extensions 10, which the Postgres engine packs at too");
        }

        PackagesProps.Value.Descendants()
            .Where(static x => x.Name.LocalName == "PackageVersion" && (string?) x.Attribute("Include") == "Microsoft.Extensions.Hosting"
                && ((string?) x.Parent!.Attribute("Condition"))!.Contains("DataStudioKafkaCorePinsExtensions", StringComparison.Ordinal))
            .Should().BeEmpty("neither the Kafka engine nor the Confluent driver references Hosting: its row is the adapter's");

        // DataStudio.Kafka.Wolverine and its tests: their own property, 10.0.15, and Hosting at WolverineFx's own minimum.
        foreach (string id in abstractionIds)
        {
            ((string?) KafkaRow(id, "DataStudioKafkaWolverinePinsExtensions").Attribute("Version")).Should().Be("$(DataStudioKafkaWolverineExtensionsVersion)");
        }

        ((string?) KafkaRow("Microsoft.Extensions.Hosting", "DataStudioKafkaWolverinePinsExtensions").Attribute("Version")).Should().Be("$(DataStudioExtensionsFloor)");

        SingleProperty("DataStudioKafkaWolverineExtensionsVersion").Should().Be("10.0.15", "Dekaf 1.31 and 1.32.1, which WolverineFx.Kafka 7.0.0-rc.5 to rc.9 bring, ask for Logging.Abstractions and Options 10.0.15 (rc.4 brought Dekaf 1.25, which asked for 10.0.14), a central pin below it is NU1109, and the rule for floors makes it the adapter's floor");

        // The Dekaf driver has rows of its own (DataStudioKafkaDekafDriver): Dekaf 1.31.0 asks for 10.0.15 (as 1.30.0 did).
        foreach (string id in abstractionIds)
        {
            ((string?) KafkaRow(id, "DataStudioKafkaDekafDriver").Attribute("Version")).Should().Be("$(DataStudioDekafExtensionsVersion)");
        }

        // Like DataStudioExtensionsFloor and DataStudioExtensionsVersion, three properties (770-L): the Floor is what Dekaf 1.31.0 asks for and what Pack packs the driver with, the Latest is what Dekaf 1.33.0 asks for, and the
        // Version is what is restored: the Latest at the latest-tested pass and the Floor otherwise. Each of the first two is defined once, and the Version by exactly the two lines below.
        SingleProperty("DataStudioDekafExtensionsFloor").Should().Be("10.0.15", "Dekaf 1.31.0's net10.0 asset asks for Logging.Abstractions and Options 10.0.15");
        SingleProperty("DataStudioDekafExtensionsLatest").Should().Be("10.0.16", "Dekaf 1.33.0's net10.0 asset asks for Logging.Abstractions and Options 10.0.16");
        PackagesProps.Value.Descendants().Where(static x => x.Name.LocalName == "DataStudioDekafExtensionsVersion")
            .Select(static x => ((string?) x.Attribute("Condition"), x.Value.Trim())).Should().Equal(
                ("'$(DataStudioDekafVersion)' == '$(DataStudioDekafLatest)'", "$(DataStudioDekafExtensionsLatest)"),
                ("'$(DataStudioDekafExtensionsVersion)' == ''", "$(DataStudioDekafExtensionsFloor)"));

        SingleProperty("DataStudioExtensionsFloor").Should().Be("10.0.0");
    }

    [Fact]
    public void The_floor_never_raises_the_Npgsql_a_Marten_host_already_resolves()
    {
        Assert.SkipUnless(File.Exists(MartenAssetsFile), "src/DataStudio.Marten has not been restored, so there is no project.assets.json to read");

        IReadOnlyDictionary<string, Version> declared = NpgsqlMinimumsDeclaredByPackages(File.ReadAllText(MartenAssetsFile));

        // Not vacuous: Marten's own graph does depend on Npgsql (through Weasel.Postgresql).
        declared.Should().NotBeEmpty("the Marten module reaches Npgsql through Marten's packages");

        Version.Parse(Floor).Should().BeLessThanOrEqualTo(declared.Values.Max()!,
            "DataStudioNpgsqlFloor reaches every Marten module host through its exact DataStudio.Postgres dependency, and " +
            $"Marten's packages ask for no more than {declared.Values.Max()} ({string.Join(", ", declared.Select(static x => $"{x.Key} >= {x.Value}"))})");
    }

    [Fact]
    public void The_Npgsql_Marten_resolved_is_not_newer_than_the_Connection_pages_catalogue()
    {
        // This project restores the Npgsql that Marten and Weasel bring (it pins none), so this is what a Marten-module host runs on.
        DataStudio.Postgres.Services.Connection.NpgsqlSettingsReader.LoadedMajor.Should().BeLessThanOrEqualTo(
            DataStudio.Postgres.Services.Connection.NpgsqlSettingsReader.KnownMajor,
            "this is the Npgsql Marten resolved, and a Marten 10.x that brings a newer one would make the Connection page say " +
            "\"newer than the studio knows\" to every Marten host with the catalogue-tie test in DataStudio.Postgres.Tests still green (#208)");
    }

    [Theory]
    [InlineData("""{ "targets": { "net10.0": { "Weasel.Postgresql/9.33.0": { "type": "package", "dependencies": { "Npgsql": "9.0.4" } } } } }""", "Weasel.Postgresql/9.33.0=9.0.4")]
    [InlineData("""{ "targets": { "net10.0": { "A/1.0.0": { "type": "package", "dependencies": { "Npgsql": "[8.0.3, )" } }, "B/1.0.0": { "type": "package", "dependencies": { "Other": "1.0.0" } } } } }""", "A/1.0.0=8.0.3")]
    [InlineData("""{ "targets": { "net10.0": { "DataStudio.Postgres/0.5.0": { "type": "project", "dependencies": { "Npgsql": "10.0.3" } } } } }""", "")]
    public void The_declared_minimums_are_read_from_packages_and_never_from_the_Postgres_project(string assets, string expected)
    {
        string.Join(";", NpgsqlMinimumsDeclaredByPackages(assets).Select(static x => $"{x.Key}={x.Value}")).Should().Be(expected);
    }

    /// <summary>
    /// Every <em>package</em> in a restore's graph that depends on Npgsql, with the lowest version its range admits.
    /// The Postgres module project is left out: it is the thing whose floor is being judged.
    /// </summary>
    private static Dictionary<string, Version> NpgsqlMinimumsDeclaredByPackages(string assetsJson)
    {
        using JsonDocument assets = JsonDocument.Parse(assetsJson);
        Dictionary<string, Version> found = new(StringComparer.Ordinal);

        foreach (JsonProperty framework in assets.RootElement.GetProperty("targets").EnumerateObject())
        {
            foreach (JsonProperty library in framework.Value.EnumerateObject())
            {
                if (library.Value.TryGetProperty("type", out JsonElement type) && type.GetString() == "package"
                    && library.Value.TryGetProperty("dependencies", out JsonElement dependencies)
                    && dependencies.TryGetProperty("Npgsql", out JsonElement range))
                {
                    found[library.Name] = Version.Parse(FirstVersion.Match(range.GetString()!).Value);
                }
            }
        }

        return found;
    }

    private static string SingleProperty(string name) =>
        PackagesProps.Value.Descendants()
            .Where(x => x.Name.LocalName == name)
            .Select(static x => x.Value.Trim())
            .Should().ContainSingle($"Directory.Packages.props defines {name} exactly once").Subject;
}
