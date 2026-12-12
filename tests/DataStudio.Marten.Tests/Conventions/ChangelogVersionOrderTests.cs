namespace DataStudio.Marten.Tests.Conventions;

/// <summary>
/// The build's version is the highest version among CHANGELOG.md's sections: <c>ReleaseNotesParser</c> orders them by
/// <c>build/SemVersion.cs</c> and <c>Build.OnBuildInitialized</c> takes the first. That is the file's top section only while the
/// order agrees with the order the file is written in. It did not for the tenth preview: the pre-release labels were compared
/// as whole strings, <c>preview.9</c> sorted above <c>preview.10</c>, and a build of a CHANGELOG whose top section was
/// <c>3.0.0-preview.10</c> said "Version from CHANGELOG.md: 3.0.0-preview.9": the packages would have been packed as the ninth
/// preview again, and a <c>v3.0.0-preview.10</c> tag refused.
/// </summary>
public class ChangelogVersionOrderTests
{
    [Fact]
    public void The_changelogs_top_section_is_the_highest_version_so_it_is_the_one_the_build_takes()
    {
        List<SemVersion> sections = [];

        foreach (string line in File.ReadLines(RepositoryRoot.Combine("CHANGELOG.md")))
        {
            if (line.StartsWith("# ", StringComparison.Ordinal) && SemVersion.TryParse(line[2..].Trim(), out SemVersion version))
            {
                sections.Add(version);
            }
        }

        sections.Should().NotBeEmpty();
        sections.Max()!.ToString().Should().Be(
            sections[0].ToString(),
            "the build takes the highest version of the file, and CHANGELOG.md's top section is the version authority (build/AGENTS.md, Build)");
    }

    [Theory]
    [InlineData("3.0.0-preview.10", "3.0.0-preview.9")]
    [InlineData("3.0.0-preview.100", "3.0.0-preview.99")]
    [InlineData("3.0.0-rc.1", "3.0.0-preview.10")]
    [InlineData("3.0.0", "3.0.0-preview.10")]
    [InlineData("3.0.0-preview.1.1", "3.0.0-preview.1")]
    [InlineData("3.0.0-preview.x", "3.0.0-preview.10")]
    [InlineData("3.0.0-preview.2", "3.0.0-PREVIEW.1")]
    [InlineData("3.0.1-preview.1", "3.0.0")]
    public void A_version_is_higher_as_semantic_versioning_orders_it(string higher, string lower)
    {
        SemVersion.TryParse(higher, out SemVersion left).Should().BeTrue();
        SemVersion.TryParse(lower, out SemVersion right).Should().BeTrue();

        left.CompareTo(right).Should().Be(1);
        right.CompareTo(left).Should().Be(-1);
        (left > right).Should().BeTrue();
    }

    [Theory]
    [InlineData("3.0.0-preview.10", "3.0.0-preview.10")]
    [InlineData("3.0.0-preview.10", "3.0.0-PREVIEW.10")]
    [InlineData("3.0.0", "3.0.0")]
    public void Equal_versions_compare_as_equal(string one, string other)
    {
        SemVersion.TryParse(one, out SemVersion left).Should().BeTrue();
        SemVersion.TryParse(other, out SemVersion right).Should().BeTrue();

        left.CompareTo(right).Should().Be(0);
    }
}
