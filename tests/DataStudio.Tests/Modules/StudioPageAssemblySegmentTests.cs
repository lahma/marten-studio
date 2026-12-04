using DataStudio.Services.Settings;

namespace DataStudio.Tests.Modules;

/// <summary>A page assembly's served segment: its compile-time root's unless it says otherwise, and the address a template has below the mount.</summary>
public class StudioPageAssemblySegmentTests
{
    private static readonly System.Reflection.Assembly Assembly = typeof(StudioPageAssemblySegmentTests).Assembly;

    [Theory]
    [InlineData("/marten", null, "marten")]
    [InlineData("/marten/", null, "marten")]
    [InlineData("/", null, "")]
    [InlineData("/database", "postgres", "postgres")]
    [InlineData("/database", "sqlite", "sqlite")]
    public void The_segment_is_where_it_is_served_when_it_says_so_and_the_roots_otherwise(string root, string? servedAt, string expected)
    {
        new StudioPageAssembly(Assembly, root, servedAt).Segment.Should().Be(expected);
    }

    [Theory]
    [InlineData("/database", "postgres", "/database", "/postgres")]
    [InlineData("/database", "postgres", "/database/objects/{Alias}", "/postgres/objects/{Alias}")]
    [InlineData("/database", "sqlite", "/database/relationships", "/sqlite/relationships")]
    [InlineData("/marten", null, "/marten/documents", "/marten/documents")]
    [InlineData("/", null, "/activity", "/activity")]
    [InlineData("/", null, "/", "/")]
    public void A_pages_address_has_the_compile_time_root_replaced_by_the_served_segment(string root, string? servedAt, string template, string expected)
    {
        new StudioPageAssembly(Assembly, root, servedAt).AddressOf(template).Should().Be(expected);
    }
}
