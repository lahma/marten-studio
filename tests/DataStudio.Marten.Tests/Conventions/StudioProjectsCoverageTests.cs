namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// Every project of <c>src/</c> is read by a scan: the ones this suite's conventions walk (<see cref="StudioProjects.Names" />) or the ones a suite of their own reads
/// (<see cref="StudioProjects.ReadBySuitesOfTheirOwn" />). A project in neither is code no rule looks at - the store kit's 35,000 lines would have been one - and a new project fails here
/// until it is placed.
/// </summary>
public class StudioProjectsCoverageTests
{
    [Fact]
    public void Every_project_under_src_is_covered_by_a_scan()
    {
        string[] projects =
        [
            .. Directory.EnumerateDirectories(RepositoryRoot.Combine("src"), "DataStudio*", SearchOption.TopDirectoryOnly)
                .Where(static x => Directory.EnumerateFiles(x, "*.csproj", SearchOption.TopDirectoryOnly).Any())
                .Select(static x => Path.GetFileName(x))
                .Order(StringComparer.Ordinal),
        ];

        // Not vacuous: the scan finds the projects of the family, the kits and the core among them.
        projects.Should().Contain(["DataStudio", "DataStudio.Database", "DataStudio.Database.Core", "DataStudio.JasperFx", "DataStudio.Marten", "DataStudio.Postgres", "DataStudio.Kafka"]);

        string[] uncovered = [.. projects.Except(StudioProjects.Names).Except(StudioProjects.ReadBySuitesOfTheirOwn)];

        uncovered.Should().BeEmpty("every project under src/ is scanned by this suite or by one of its own: " + string.Join(", ", uncovered));
    }

    [Fact]
    public void The_projects_this_suite_scans_exist_and_have_an_assembly_each()
    {
        foreach (string name in StudioProjects.Names)
        {
            Directory.Exists(RepositoryRoot.Combine("src", name)).Should().BeTrue(name + " is a project of src/");
        }

        StudioProjects.Names.Should().OnlyHaveUniqueItems();
        StudioProjects.Names.Should().NotIntersectWith(StudioProjects.ReadBySuitesOfTheirOwn, "a project is read by one place");
        StudioProjects.Assemblies.Select(static x => x.GetName().Name).Should().OnlyHaveUniqueItems().And.HaveCount(StudioProjects.Names.Count)
            .And.BeEquivalentTo(StudioProjects.Names, "every project this suite scans has its assembly named in Assemblies");
    }
}
